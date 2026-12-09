using System.Runtime.InteropServices;

namespace FocusGuard.Services;

/// <summary>
/// Tracks Windows session lock/unlock (WM_WTSSESSION_CHANGE) and sleep/resume (WM_POWERBROADCAST)
/// using a hidden top-level Win32 message window. Store-compliant (uses documented Win32 APIs).
/// </summary>
public sealed class SystemActivityMonitor : IDisposable
{
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int WM_POWERBROADCAST = 0x0218;
    private const int WM_QUERYENDSESSION = 0x0011;
    private const int WM_ENDSESSION = 0x0016;
    private const int WTS_SESSION_LOCK = 0x7;
    private const int WTS_SESSION_UNLOCK = 0x8;
    private const int PBT_APMSUSPEND = 0x0004;
    private const int PBT_APMRESUMESUSPEND = 0x0007;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int NOTIFY_FOR_THIS_SESSION = 0;

    private readonly string _className = "FocusGuardActivityWindow_" + Guid.NewGuid().ToString("N");
    private readonly WndProcDelegate _wndProc; // prevent GC collection of callback
    private IntPtr _hwnd;
    private bool _wtsRegistered;
    private bool _disposed;

    public volatile bool IsSessionLocked;
    public volatile bool IsSystemSuspended;

    public event Action? StateChanged;
    public event Action? SessionUnlocked;
    public event Action? SessionEnding;

    public SystemActivityMonitor()
    {
        _wndProc = WindowProc;
        var hInstance = GetModuleHandleW(null);

        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            hInstance = hInstance,
            lpszClassName = _className,
        };

        if (RegisterClassExW(ref wc) != 0)
        {
            // Top-level hidden window (not HWND_MESSAGE) so it receives WTS and power broadcasts.
            _hwnd = CreateWindowExW(0, _className, string.Empty, 0, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);
            if (_hwnd != IntPtr.Zero)
                _wtsRegistered = WTSRegisterSessionNotification(_hwnd, NOTIFY_FOR_THIS_SESSION);
        }
    }

    private IntPtr WindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_WTSSESSION_CHANGE)
        {
            var code = wParam.ToInt32();
            if (code == WTS_SESSION_LOCK)
            {
                IsSessionLocked = true;
                StateChanged?.Invoke();
            }
            else if (code == WTS_SESSION_UNLOCK)
            {
                IsSessionLocked = false;
                StateChanged?.Invoke();
                SessionUnlocked?.Invoke();
            }
        }
        else if (msg == WM_POWERBROADCAST)
        {
            var code = wParam.ToInt32();
            if (code == PBT_APMSUSPEND)
            {
                IsSystemSuspended = true;
                StateChanged?.Invoke();
            }
            else if (code is PBT_APMRESUMESUSPEND or PBT_APMRESUMEAUTOMATIC)
            {
                IsSystemSuspended = false;
                StateChanged?.Invoke();
            }
        }
        else if (msg == WM_QUERYENDSESSION || (msg == WM_ENDSESSION && wParam != IntPtr.Zero))
        {
            SessionEnding?.Invoke();
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_hwnd != IntPtr.Zero)
        {
            if (_wtsRegistered)
                WTSUnRegisterSessionNotification(_hwnd);
            DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        UnregisterClassW(_className, GetModuleHandleW(null));
    }

    private delegate IntPtr WndProcDelegate(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW lpWndClass);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClassW(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);

    [DllImport("wtsapi32.dll")]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);
}
