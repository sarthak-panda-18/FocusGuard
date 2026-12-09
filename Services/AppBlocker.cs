using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FocusGuard.Services;

/// <summary>
/// Ends distracting desktop apps AND Microsoft Store / UWP / PWA social apps while a focus session is running.
/// </summary>
public sealed class AppBlocker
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

            if (blockDistracting)
            {
                KillMatchingProcesses(SocialProcesses);
                KillMatchingProcesses(DistractingProcesses);
            }

            if (blockBetting || blockDistracting)
                KillMatchingProcesses(BettingProcesses);

            if (customProcesses.Length > 0)
                KillMatchingProcesses(customProcesses);

            if (blockDistracting || blockBetting || blockFullYouTube)
                CloseHostedStoreWindows(blockDistracting, blockBetting, blockFullYouTube);
        }
        catch { /* ignore transient process/window errors */ }
        finally
        {
            Interlocked.Exchange(ref _sweeping, 0);
        }
    }

    private static void KillMatchingProcesses(string[] names)
    {
        foreach (var name in names)
        {
            Process[] procs;
            try { procs = Process.GetProcessesByName(name); }
            catch { continue; }

            foreach (var p in procs)
            {
                try { p.Kill(entireProcessTree: true); }
                catch { /* protected or already exited */ }
                finally { p.Dispose(); }
            }
        }
    }

    private static void CloseHostedStoreWindows(bool blockDistracting, bool blockBetting, bool blockFullYouTube)
    {
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd))
                return true;

            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0)
                return true;

            string procName;
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
            }
            catch
            {
                return true;
            }

            if (!StoreAppHostProcesses.Contains(procName))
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
