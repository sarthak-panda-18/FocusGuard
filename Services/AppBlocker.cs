using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FocusGuard.Services;

/// <summary>
/// Ends distracting desktop apps AND Microsoft Store / UWP / PWA social apps while a focus session is running.
/// </summary>
public sealed class AppBlocker : IDisposable
{
    private const uint WM_CLOSE = 0x0010;

    private static readonly string[] SocialProcesses =
    {
        "Discord", "DiscordPTB", "DiscordCanary",
        "Telegram", "Unigram",
        "WhatsApp", "WhatsApp.Root", "WhatsAppNative",
        "Instagram", "Facebook", "Messenger", "TikTok", "Snapchat",
        "Threads", "Twitter", "Reddit", "Signal", "Viber", "LINE", "WeChat", "Slack", "Guilded"
    };

    private static readonly string[] BettingProcesses =
    {
        "Dream11", "My11Circle", "MPL", "WinZO", "Zupee",
        "RummyCircle", "JungleeRummy", "PokerBaazi", "Adda52", "A23",
        "1xBet", "Parimatch", "Bet365", "Dafabet", "Lotus365", "Stake", "PokerStars"
    };

    private static readonly string[] DistractingProcesses =
    {
        "Steam", "steamwebhelper", "EpicGamesLauncher",
        "Battle.net", "RiotClientServices", "Spotify", "AppleMusic",
        "RobloxPlayerBeta", "Netflix", "PrimeVideo"
    };

    // Host processes used by Microsoft Store UWP and WebView2 / Edge / Chrome PWAs (Instagram, WhatsApp, TikTok, etc.).
    private static readonly HashSet<string> StoreAppHostProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "ApplicationFrameHost", "WWAHost", "msedge_proxy", "chrome_proxy", "pwahelper", "msedgewebview2"
    };

    private static readonly string[] SocialAppTitleKeywords =
    {
        "Instagram", "WhatsApp", "Facebook", "Messenger", "TikTok", "Snapchat",
        "Threads", "Reddit", "Discord", "Telegram", "Twitter", "Pinterest", "Bluesky"
    };

    private static readonly string[] YouTubeAppTitleKeywords =
    {
        "YouTube"
    };

    private static readonly string[] BettingAppTitleKeywords =
    {
        "Dream11", "My11Circle", "MPL", "WinZO", "Zupee", "RummyCircle", "JungleeRummy",
        "PokerBaazi", "Adda52", "1xBet", "Parimatch", "Bet365", "Dafabet", "Lotus365",
        "Stake", "Fairplay", "4rabet", "10CRIC", "Casino"
    };

    private static readonly HashSet<string> ProtectedSystemProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "FocusGuard", "explorer", "dwm", "winlogon", "csrss", "services", "svchost",
        "lsass", "smss", "wininit", "ShellExperienceHost", "StartMenuExperienceHost",
        "SearchHost", "TextInputHost", "LockApp", "SystemSettings", "Taskmgr"
    };

    private readonly object _gate = new();
    private Timer? _timer;
    private bool _blockDistracting;
    private bool _blockBetting;
    private bool _blockFullYouTube;
    private string[] _customProcesses = [];
    private int _sweeping;

    public void Start(bool blockDistractingApps, bool blockBettingApps, IEnumerable<string>? customApps = null, bool blockFullYouTube = false)
    {
        lock (_gate)
        {
            _blockDistracting = blockDistractingApps;
            _blockBetting = blockBettingApps;
            _blockFullYouTube = blockFullYouTube;
            _customProcesses = (customApps ?? [])
                .Where(p => !string.IsNullOrWhiteSpace(p) && !ProtectedSystemProcesses.Contains(p))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            _timer?.Dispose();

            if (_blockDistracting || _blockBetting || _blockFullYouTube || _customProcesses.Length > 0)
                _timer = new Timer(_ => Sweep(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
            else
                _timer = null;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _blockDistracting = false;
            _blockBetting = false;
            _blockFullYouTube = false;
            _customProcesses = [];
        }
    }

    private void Sweep()
    {
        if (Interlocked.Exchange(ref _sweeping, 1) == 1)
            return;

        try
        {
            bool blockDistracting;
            bool blockBetting;
            bool blockFullYouTube;
            string[] customProcesses;
            lock (_gate)
            {
                blockDistracting = _blockDistracting;
                blockBetting = _blockBetting;
                blockFullYouTube = _blockFullYouTube;
                customProcesses = _customProcesses;
            }

            var targetSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (blockDistracting)
            {
                foreach (var n in SocialProcesses) targetSet.Add(n);
                foreach (var n in DistractingProcesses) targetSet.Add(n);
            }

            if (blockBetting || blockDistracting)
            {
                foreach (var n in BettingProcesses) targetSet.Add(n);
            }

            foreach (var n in customProcesses)
                targetSet.Add(n);

            if (targetSet.Count > 0)
                KillMatchingProcesses(targetSet);

            if (blockDistracting || blockBetting || blockFullYouTube)
                CloseHostedStoreWindows(blockDistracting, blockBetting, blockFullYouTube);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("AppBlocker sweep encountered a transient error.", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _sweeping, 0);
        }
    }

    private static void KillMatchingProcesses(HashSet<string> targetSet)
    {
        var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
            return;

        var matchingPids = new List<uint>();
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            if (Process32FirstW(snapshot, ref entry))
            {
                do
                {
                    var exe = entry.szExeFile ?? string.Empty;
                    if (exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        exe = exe[..^4];
                    if (targetSet.Contains(exe))
                        matchingPids.Add(entry.th32ProcessID);
                }
                while (Process32NextW(snapshot, ref entry));
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        foreach (var pid in matchingPids)
        {
            try
            {
                using var p = Process.GetProcessById((int)pid);
                p.Kill(entireProcessTree: true);
            }
            catch
            {
                // Protected, elevated, or already exited.
            }
        }
    }

    private static void CloseHostedStoreWindows(bool blockDistracting, bool blockBetting, bool blockFullYouTube)
    {
        var pidNameCache = new Dictionary<uint, string>();

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
                return true;

            if (!pidNameCache.TryGetValue(pid, out var procName))
            {
                try
                {
                    using var proc = Process.GetProcessById((int)pid);
                    procName = proc.ProcessName;
                }
                catch
                {
                    procName = string.Empty;
                }
                pidNameCache[pid] = procName;
            }

            if (string.IsNullOrEmpty(procName) || !StoreAppHostProcesses.Contains(procName))
                return true;

            var title = ReadWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title))
                return true;

            var match = (blockDistracting && MatchesAnyKeyword(title, SocialAppTitleKeywords)) ||
                        ((blockBetting || blockDistracting) && MatchesAnyKeyword(title, BettingAppTitleKeywords)) ||
                        (blockFullYouTube && MatchesAnyKeyword(title, YouTubeAppTitleKeywords));
            if (!match)
                return true;

            // For UWP apps inside ApplicationFrameHost, terminate the hosted CoreWindow child process too.
            if (procName.Equals("ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
            {
                var childPid = FindHostedChildPid(hwnd, pid);
                if (childPid != 0 && childPid != pid)
                {
                    try
                    {
                        using var childProc = Process.GetProcessById((int)childPid);
                        if (!childProc.ProcessName.Equals("FocusGuard", StringComparison.OrdinalIgnoreCase))
                            childProc.Kill(entireProcessTree: true);
                    }
                    catch { }
                }
            }

            PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
    }

    private static bool MatchesAnyKeyword(string title, string[] keywords)
    {
        foreach (var kw in keywords)
        {
            if (title.Contains(kw, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static uint FindHostedChildPid(IntPtr frameHwnd, uint framePid)
    {
        uint found = 0;
        EnumChildWindows(frameHwnd, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var childPid);
            if (childPid != 0 && childPid != framePid)
            {
                found = childPid;
                return false;
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var len = GetWindowTextLengthW(hwnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        _ = GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    private const uint TH32CS_SNAPPROCESS = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExeFile;
    }

    public void Dispose() => Stop();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint dwFlags, uint th32ProcessID);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr hSnapshot, ref PROCESSENTRY32W lppe);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
}
