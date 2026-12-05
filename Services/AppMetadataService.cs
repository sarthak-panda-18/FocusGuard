using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using System.Text;
using FocusGuard.Models;
using Windows.Graphics.Imaging;
using Windows.Storage;

namespace FocusGuard.Services;

/// <summary>
/// Resolves foreground app metadata (process name, FileDescription friendly name, exe path)
/// including unwrapping ApplicationFrameHost UWP apps, and caches app icons as PNGs in LocalFolder.
/// </summary>
public sealed class AppMetadataService
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint DIB_RGB_COLORS = 0;

    private readonly string _iconsFolder;
    private readonly ConcurrentDictionary<string, AppMetadataUpdate> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _iconExtractionInFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _fgGate = new();
    private nint _lastHwnd;
    private uint _lastPid;
    private long _lastResolvedTicks;
    private AppMetadataUpdate? _lastResolvedApp;

    public AppMetadataService(string? iconsFolder = null)
    {
        _iconsFolder = iconsFolder ?? Path.Combine(ApplicationData.Current.LocalFolder.Path, "icons");
        Directory.CreateDirectory(_iconsFolder);
    }

    public AppMetadataUpdate? ResolveForegroundApp(Action<string, string>? onIconReady = null)
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;

        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0) return null;

        var nowTicks = Environment.TickCount64;
        lock (_fgGate)
        {
            // Avoid Win32/Process object churn every second when focus hasn't changed window or PID.
            if (hwnd == _lastHwnd && pid == _lastPid && _lastResolvedApp is not null && (nowTicks - _lastResolvedTicks) < 8_000)
                return _lastResolvedApp;
        }

        var resolvedPid = pid;
        string processName;
        try
        {
            using var p = Process.GetProcessById((int)pid);
            processName = p.ProcessName;
        }
        catch
        {
            return null;
        }

        // Unwrap UWP / Store apps hosted inside ApplicationFrameHost by inspecting child CoreWindow.
        if (processName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            var realPid = FindHostedCoreWindowPid(hwnd, pid);
            if (realPid != 0 && realPid != pid)
            {
                try
                {
                    using var realProc = Process.GetProcessById((int)realPid);
                    processName = realProc.ProcessName;
                    resolvedPid = realPid;
                }
                catch { /* keep ApplicationFrameHost if child exited */ }
            }
        }

        AppMetadataUpdate? result;
        if (_cache.TryGetValue(processName, out var cached))
        {
            result = cached;
        }
        else
        {
            var exePath = GetExePath(resolvedPid) ?? string.Empty;
            result = BuildAndCacheMetadata(processName, exePath, null, onIconReady);
        }

        lock (_fgGate)
        {
            _lastHwnd = hwnd;
            _lastPid = pid;
            _lastResolvedTicks = nowTicks;
            _lastResolvedApp = result;
        }

        return result;
    }

    /// <summary>Resolves metadata and queues icon extraction for an installed executable path.</summary>
    public AppMetadataUpdate? ResolveExeMetadata(
        string exePath,
        string? preferredFriendlyName = null,
        Action<string, string>? onIconReady = null)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return null;

        var processName = Path.GetFileNameWithoutExtension(exePath);
        if (string.IsNullOrWhiteSpace(processName))
            return null;

        if (_cache.TryGetValue(processName, out var cached))
            return cached;

        return BuildAndCacheMetadata(processName, exePath, preferredFriendlyName, onIconReady);
    }

    private AppMetadataUpdate BuildAndCacheMetadata(
        string processName,
        string exePath,
        string? preferredFriendlyName,
        Action<string, string>? onIconReady)
    {
        var resolvedName = ResolveFriendlyName(exePath, processName);
        var friendlyName = !string.IsNullOrWhiteSpace(preferredFriendlyName) &&
                           resolvedName.Equals(processName, StringComparison.OrdinalIgnoreCase)
            ? preferredFriendlyName.Trim()
            : resolvedName;

        var iconPath = GetExpectedIconPath(processName);
        var existingIcon = File.Exists(iconPath) ? iconPath : string.Empty;

        var info = new AppMetadataUpdate(
            processName,
            friendlyName,
            exePath,
            existingIcon,
            BuiltInCategoryMapper.InferCategory(processName));

        _cache[processName] = info;

        if (string.IsNullOrEmpty(existingIcon) && !string.IsNullOrEmpty(exePath))
            QueueIconExtraction(processName, exePath, iconPath, onIconReady);

        return info;
    }

    private void QueueIconExtraction(string processName, string exePath, string iconPath, Action<string, string>? onIconReady)
    {
        if (!_iconExtractionInFlight.TryAdd(processName, 0))
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                if (await ExtractIconPngAsync(exePath, iconPath))
                {
                    if (_cache.TryGetValue(processName, out var prev))
                        _cache[processName] = prev with { IconPath = iconPath };
                    onIconReady?.Invoke(processName, iconPath);
                }
            }
            catch { /* best effort icon extraction */ }
            finally
            {
                _iconExtractionInFlight.TryRemove(processName, out _);
            }
        });
    }

    private string GetExpectedIconPath(string processName)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(processName.ToLowerInvariant())))[..12];
        return Path.Combine(_iconsFolder, $"{hash}.png");
    }

    private static string ResolveFriendlyName(string exePath, string fallback)
    {
        if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                if (!string.IsNullOrWhiteSpace(info.FileDescription))
                    return info.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(info.ProductName))
                    return info.ProductName.Trim();
            }
            catch { }
        }
        return fallback;
    }

    private static string? GetExePath(uint pid)
    {
        var handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (handle == IntPtr.Zero) return null;

        try
        {
            var sb = new StringBuilder(1024);
            var size = (uint)sb.Capacity;
            return QueryFullProcessImageNameW(handle, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    private static uint FindHostedCoreWindowPid(IntPtr frameHwnd, uint framePid)
    {
        uint foundPid = 0;
        EnumChildWindows(frameHwnd, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var childPid);
            if (childPid != 0 && childPid != framePid)
            {
                foundPid = childPid;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return foundPid;
    }

    private static async Task<bool> ExtractIconPngAsync(string exePath, string outputPngPath)
    {
        var shfi = new SHFILEINFOW();
        var res = SHGetFileInfoW(exePath, 0, ref shfi, (uint)Marshal.SizeOf<SHFILEINFOW>(), SHGFI_ICON | SHGFI_LARGEICON);
        if (res == IntPtr.Zero || shfi.hIcon == IntPtr.Zero)
            return false;

        try
        {
            if (!GetIconInfo(shfi.hIcon, out var iconInfo))
                return false;

            try
            {
                var bmpHandle = iconInfo.hbmColor != IntPtr.Zero ? iconInfo.hbmColor : iconInfo.hbmMask;
                if (bmpHandle == IntPtr.Zero) return false;

                if (GetObjectW(bmpHandle, Marshal.SizeOf<BITMAP>(), out var bm) == 0 || bm.bmWidth <= 0 || bm.bmHeight <= 0)
                    return false;

                var width = bm.bmWidth;
                var height = iconInfo.hbmColor != IntPtr.Zero ? bm.bmHeight : bm.bmHeight / 2;
                if (height <= 0) return false;

                var pixels = ReadBgraPixels(bmpHandle, width, height);
                if (pixels is null) return false;

                // Legacy icons sometimes store 0 alpha in hbmColor and rely on hbmMask for transparency.
                if (AllAlphaZero(pixels) && iconInfo.hbmMask != IntPtr.Zero)
                    ApplyMaskAlpha(iconInfo.hbmMask, width, height, pixels);

                var tempPath = outputPngPath + ".tmp";
                using (var fs = File.Create(tempPath))
                using (var ras = fs.AsRandomAccessStream())
                {
                    var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, ras);
                    encoder.SetPixelData(
                        BitmapPixelFormat.Bgra8,
                        BitmapAlphaMode.Straight,
                        (uint)width,
                        (uint)height,
                        96,
                        96,
                        pixels);
                    await encoder.FlushAsync();
                }

                File.Move(tempPath, outputPngPath, overwrite: true);
                return true;
            }
            finally
            {
                if (iconInfo.hbmColor != IntPtr.Zero) DeleteObject(iconInfo.hbmColor);
                if (iconInfo.hbmMask != IntPtr.Zero) DeleteObject(iconInfo.hbmMask);
            }
        }
        finally
        {
            DestroyIcon(shfi.hIcon);
        }
    }

    private static byte[]? ReadBgraPixels(IntPtr hBitmap, int width, int height)
    {
        var hdc = GetDC(IntPtr.Zero);
        if (hdc == IntPtr.Zero) return null;

        try
        {
            var bmi = new BITMAPINFO
            {
                bmiHeader = new BITMAPINFOHEADER
                {
                    biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                    biWidth = width,
                    biHeight = -height, // top-down DIB
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                }
            };

            var pixels = new byte[width * height * 4];
            var lines = GetDIBits(hdc, hBitmap, 0, (uint)height, pixels, ref bmi, DIB_RGB_COLORS);
            return lines > 0 ? pixels : null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }
    }

    private static bool AllAlphaZero(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
        {
            if (bgra[i] != 0) return false;
        }
        return true;
    }

    private static void ApplyMaskAlpha(IntPtr hbmMask, int width, int height, byte[] bgra)
    {
        var mask = ReadBgraPixels(hbmMask, width, height);
        if (mask is null || mask.Length != bgra.Length)
        {
            for (var i = 3; i < bgra.Length; i += 4) bgra[i] = 255;
            return;
        }

        for (var i = 0; i < bgra.Length; i += 4)
        {
            // Mask pixel is white (255) where transparent, black (0) where opaque.
            bgra[i + 3] = mask[i] == 0 ? (byte)255 : (byte)0;
        }
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFOW
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFO
    {
        public BITMAPINFOHEADER bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool QueryFullProcessImageNameW(IntPtr hProcess, uint dwFlags, StringBuilder lpExeName, ref uint lpdwSize);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoW(string pszPath, uint dwFileAttributes, ref SHFILEINFOW psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll")]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

    [DllImport("gdi32.dll")]
    private static extern int GetObjectW(IntPtr hgdiobj, int cbBuffer, out BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbm, uint start, uint cLines, [Out] byte[] lpvBits, ref BITMAPINFO lpbmi, uint usage);
}
