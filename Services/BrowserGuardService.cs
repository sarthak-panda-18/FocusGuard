using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace FocusGuard.Services;

/// <summary>
/// Active browser tab/window guard while Focus Mode is on. Detects blocked site names/keywords
/// in browser window titles (catching VPN, proxy, or browser DNS-over-HTTPS bypasses) and
/// closes the offending tab (Ctrl+W) or browser window (WM_CLOSE).
/// </summary>
public sealed class BrowserGuardService : IDisposable
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "brave", "chrome", "msedge", "msedge_proxy", "chrome_proxy", "firefox", "opera", "vivaldi", "arc", "waterfox", "zen", "librewolf"
    };

    private static readonly Dictionary<Category, string[]> TitleKeywords = new()
    {
        [Category.Adult] =
        [
            "pornhub", "xvideos", "xnxx", "xhamster", "redtube", "youporn", "onlyfans", "fansly",
            "chaturbate", "stripchat", "spankbang", "eporner", "hqporner", "tnaflix", "tube8",
            "youjizz", "brazzers", "bangbros", "naughtyamerica", "realitykings", "motherless",
            "beeg", "txxx", "drtuber", "thumbzilla", "cam4", "bongacams", "livejasmin",
            "myfreecams", "camsoda", "rule34", "rule 34", "nhentai", "hanime", "hentai",
            "e-hentai", "literotica", "fapello", "simpcity", "porn", "xxx"
        ],
        [Category.Social] =
        [
            "facebook", "instagram", "tiktok", "reddit", "twitter", "snapchat", "threads",
            "pinterest", "9gag", "twitch", "bluesky", "whatsapp", "messenger", "telegram", "discord",
            "instagram.com", "whatsapp.com"
        ],
        [Category.Gambling] =
        [
            "bet365", "stake.com", "draftkings", "fanduel", "1xbet", "betway", "888casino",
            "pokerstars", "william hill", "betfair", "bovada", "betmgm", "unibet", "roobet", "rollbit"
        ],
    };

    private readonly object _gate = new();
    private Timer? _timer;
    private string[] _activeKeywords = [];
    private HashSet<string> _blockedDomains = new(StringComparer.OrdinalIgnoreCase);
    private bool _strict;
    private int _sweeping;
    private nint _lastSentHwnd;
    private long _lastSentTickMs;

    public void Start(IEnumerable<Category> categories, IEnumerable<string> domains, bool strict, IEnumerable<string>? extraKeywords = null)
    {
        lock (_gate)
        {
            _activeKeywords = categories
                .Where(TitleKeywords.ContainsKey)
                .SelectMany(c => TitleKeywords[c])
                .Concat((extraKeywords ?? []).Where(k => !string.IsNullOrWhiteSpace(k)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            _blockedDomains = new HashSet<string>(domains, StringComparer.OrdinalIgnoreCase);
            _strict = strict;

            _timer?.Dispose();
            if (_activeKeywords.Length > 0 || _blockedDomains.Count > 0)
                _timer = new Timer(_ => Sweep(), null, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(500));
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _activeKeywords = [];
            _blockedDomains.Clear();
        }
    }

    private void Sweep()
    {
        if (Interlocked.Exchange(ref _sweeping, 1) == 1)
            return;

        try
        {
            string[] keywords;
            bool strict;
            lock (_gate)
            {
                if (_activeKeywords.Length == 0 && _blockedDomains.Count == 0)
                    return;
                keywords = _activeKeywords;
                strict = _strict;
            }

            var fg = GetForegroundWindow();
            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;

                GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == 0) return true;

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

                if (!BrowserProcesses.Contains(procName))
                    return true;

                var title = ReadWindowTitle(hwnd);
                if (string.IsNullOrWhiteSpace(title))
                    return true;

                if (MatchesBlockedContent(title, keywords))
                {
                    if (hwnd == fg)
                    {
                        var nowMs = Environment.TickCount64;
                        if (hwnd == _lastSentHwnd && (nowMs - _lastSentTickMs) < 750)
                            return true;

                        _lastSentHwnd = hwnd;
                        _lastSentTickMs = nowMs;
                        SendCtrlW();
                        if (strict)
                        {
                            Thread.Sleep(150);
                            if (MatchesBlockedContent(ReadWindowTitle(hwnd), keywords))
                                PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        }
                    }
                    else if (strict)
                    {
                        PostMessageW(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                }

                return true;
            }, IntPtr.Zero);
        }
        catch { /* ignore transient window enumeration errors */ }
        finally
        {
            Interlocked.Exchange(ref _sweeping, 0);
        }
    }

    private bool MatchesBlockedContent(string title, string[] keywords)
    {
        foreach (var kw in keywords)
        {
            if (ContainsWholeTokenOrDomain(title, kw))
                return true;
        }

        // Also match explicit domain names if present in browser title (e.g. "site.com - Brave").
        foreach (var token in title.Split([' ', '-', '|', '/', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Contains('.') && _blockedDomains.Contains(token.Trim('.')))
                return true;
        }

        return false;
    }

    private static bool ContainsWholeTokenOrDomain(string title, string keyword)
    {
        var idx = title.IndexOf(keyword, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return false;

        // Avoid false positives on short words like "xxx" inside unrelated words.
        if (keyword.Length <= 4)
        {
            var leftOk = idx == 0 || !char.IsLetterOrDigit(title[idx - 1]);
            var rightIdx = idx + keyword.Length;
            var rightOk = rightIdx >= title.Length || !char.IsLetterOrDigit(title[rightIdx]);
            return leftOk && rightOk;
        }

        return true;
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var sb = new StringBuilder(512);
        var len = GetWindowTextW(hwnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    private static void SendCtrlW()
    {
        var inputs = new INPUT[4];
        inputs[0] = KeyInput(VK_CONTROL, 0);
        inputs[1] = KeyInput(VK_W, 0);
        inputs[2] = KeyInput(VK_W, KEYEVENTF_KEYUP);
        inputs[3] = KeyInput(VK_CONTROL, KEYEVENTF_KEYUP);
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<INPUT>());
    }

    private static INPUT KeyInput(ushort vk, uint flags) => new()
    {
        type = INPUT_KEYBOARD,
        U = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = flags } }
    };

    public void Dispose() => Stop();

    private const uint WM_CLOSE = 0x0010;
    private const uint INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const ushort VK_CONTROL = 0x11;
    private const ushort VK_W = 0x57;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public InputUnion U;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public KEYBDINPUT ki;
        [FieldOffset(0)] public MOUSEINPUT mi;
        [FieldOffset(0)] public HARDWAREINPUT hi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct HARDWAREINPUT
    {
        public uint uMsg;
        public ushort wParamL;
        public ushort wParamH;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);
}
