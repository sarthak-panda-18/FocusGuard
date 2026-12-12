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
            "e-hentai", "literotica", "fapello", "simpcity", "porn", "xxx",
            "fsiblog", "desipapa", "kamababa", "desisexy", "masahub", "malluporn", "antarvasna", "bhabhi",
            "indianpornvideos", "hindiporn", "bhabhiporn", "sexvid"
        ],
        [Category.Social] =
        [
            "facebook", "instagram", "tiktok", "reddit", "twitter", "snapchat", "threads",
            "pinterest", "9gag", "twitch", "bluesky", "whatsapp", "messenger", "telegram",
            "instagram.com", "whatsapp.com"
        ],
        [Category.Gambling] =
        [
            "bet365", "stake", "draftkings", "fanduel", "1xbet", "betway", "888casino",
            "pokerstars", "william hill", "williamhill", "betfair", "bovada", "betmgm", "unibet",
            "roobet", "rollbit", "bc.game", "duelbits", "parimatch", "dafabet", "mostbet",
            "melbet", "10cric", "lotus365", "fairplay", "4rabet", "rajbet", "pin-up",
            "betwinner", "satbet", "kheloyar", "dream11", "my11circle", "mpl", "jungleerummy",
            "rummycircle", "pokerbaazi", "adda52", "winzo", "zupee", "indiabet", "mahadev",
            "reddy anna", "casinodays", "leovegas", "22bet", "linebet", "megapari", "fun88",
            "daman game", "tiranga game", "91 club", "bdg game", "online betting", "sportsbook",
            "live casino", "teen patti", "ladbrokes", "paddypower",
            "sports betting", "casino", "roulette", "blackjack", "satta", "matka", "fantasy cricket"
        ],
    };

    private static readonly string[] YouTubeStudyKeywords =
    [
        "lecture", "class", "course", "tutorial", "lesson", "chapter", "module", "unit ",
        "syllabus", "exam", "revision", "notes", "question paper", "solution", "solved",
        "explained", "concept", "fundamentals", "introduction to", "roadmap", "bootcamp",
        "workshop", "seminar", "nptel", "mit ", "stanford", "harvard", "cs50",
        "khan academy", "freecodecamp", "gate", "upsc", "jee", "neet", "ncert", "cbse",
        "icse", "engineering", "mathematics", "math", "calculus", "algebra", "geometry",
        "physics", "chemistry", "biology", "economics", "accounting", "finance", "history",
        "geography", "programming", "coding", "python", "java", "c++", "c#", "javascript",
        "typescript", "react", "sql", "dbms", "dsa", "algorithm", "data structure",
        "operating system", "computer network", "machine learning", "deep learning",
        "study", "learn", "one shot", "marathon", "part 1", "part 2", "part 3", "day 1", "day 2"
    ];

    private static readonly string[] YouTubeEntertainmentKeywords =
    [
        "#shorts", "shorts - youtube", "youtube music", "prank", "roast", "comedy",
        "funny", "meme", "trailer", "teaser", "vlog", "reaction", "gossip",
        "full movie", "movie", "web series", "music video", "lyrical", "official video",
        "song", "full song", "music", "lofi", "gameplay", "walkthrough", "gaming",
        "unboxing", "highlights", "ipl ", "bigg boss", "podcast", "celebrity",
        "reels", "standup", "stand-up",
        "cartoon", "cartoon network", "cartoonnetwork", "anime", "manga", "ben 10",
        "tom and jerry", "shinchan", "doraemon", "oggy", "motu patlu", "pogo",
        "hungama", "disney channel", "nickelodeon",
        "bgmi", "pubg", "valorant", "free fire", "minecraft", "fortnite", "gta v", "gta 5"
    ];

    private readonly object _gate = new();
    private Timer? _timer;
    private string[] _activeKeywords = [];
    private HashSet<string> _blockedDomains = new(StringComparer.OrdinalIgnoreCase);
    private bool _strict;
    private bool _studyYouTubeOnly;
    private string[] _studyTopics = [];
    private int _sweeping;
    private long _guardGeneration;
    private nint _lastSentHwnd;
    private long _lastSentTickMs;

    public void Start(
        IEnumerable<Category> categories,
        IEnumerable<string> domains,
        bool strict,
        IEnumerable<string>? extraKeywords = null,
        bool studyYouTubeOnly = false,
        IEnumerable<string>? extraStudyKeywords = null)
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _guardGeneration);
            _activeKeywords = categories
                .Where(TitleKeywords.ContainsKey)
                .SelectMany(c => TitleKeywords[c])
                .Concat((extraKeywords ?? []).Where(k => !string.IsNullOrWhiteSpace(k)))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            _blockedDomains = new HashSet<string>(domains, StringComparer.OrdinalIgnoreCase);
            _strict = strict;
            _studyYouTubeOnly = studyYouTubeOnly;
            _studyTopics = (extraStudyKeywords ?? [])
                .Where(k => !string.IsNullOrWhiteSpace(k))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            _timer?.Dispose();
            if (_activeKeywords.Length > 0 || _blockedDomains.Count > 0 || _studyYouTubeOnly)
                _timer = new Timer(_ => Sweep(), null, TimeSpan.FromMilliseconds(200), TimeSpan.FromMilliseconds(500));
            else
                _timer = null;
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            Interlocked.Increment(ref _guardGeneration);
            _timer?.Dispose();
            _timer = null;
            _activeKeywords = [];
            _blockedDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _strict = false;
            _studyYouTubeOnly = false;
            _studyTopics = [];
        }
    }

    private void Sweep()
    {
        if (Interlocked.Exchange(ref _sweeping, 1) == 1)
            return;

        try
        {
            string[] keywords;
            HashSet<string> blockedDomains;
            bool strict;
            bool studyYouTubeOnly;
            string[] studyTopics;
            long gen;
            lock (_gate)
            {
                if (_activeKeywords.Length == 0 && _blockedDomains.Count == 0 && !_studyYouTubeOnly)
                    return;
                keywords = _activeKeywords;
                blockedDomains = _blockedDomains;
                strict = _strict;
                studyYouTubeOnly = _studyYouTubeOnly;
                studyTopics = _studyTopics;
                gen = Interlocked.Read(ref _guardGeneration);
            }

            var fg = GetForegroundWindow();
            nint strictVerifyHwnd = IntPtr.Zero;
            var backgroundCloses = new List<nint>();
            var pidNameCache = new Dictionary<uint, string>();

            EnumWindows((hwnd, _) =>
            {
                if (!IsWindowVisible(hwnd)) return true;

                GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == 0) return true;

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

                if (string.IsNullOrEmpty(procName) || !BrowserProcesses.Contains(procName))
                    return true;

                var title = ReadWindowTitle(hwnd);
                if (string.IsNullOrWhiteSpace(title))
                    return true;

                if (MatchesBlockedContent(title, keywords, blockedDomains, studyYouTubeOnly, studyTopics))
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
                            strictVerifyHwnd = hwnd;
                    }
                    else if (strict)
                    {
                        backgroundCloses.Add(hwnd);
                    }
                }

                return true;
            }, IntPtr.Zero);

            foreach (var bgHwnd in backgroundCloses)
                PostMessageW(bgHwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

            if (strictVerifyHwnd != IntPtr.Zero)
            {
                _ = Task.Delay(150).ContinueWith(_ =>
                {
                    try
                    {
                        if (Interlocked.Read(ref _guardGeneration) != gen || !IsWindow(strictVerifyHwnd))
                            return;

                        if (MatchesBlockedContent(ReadWindowTitle(strictVerifyHwnd), keywords, blockedDomains, studyYouTubeOnly, studyTopics))
                            PostMessageW(strictVerifyHwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    }
                    catch { }
                });
            }
        }
        catch { /* ignore transient window enumeration errors */ }
        finally
        {
            Interlocked.Exchange(ref _sweeping, 0);
        }
    }

    private static readonly string[] StudySafeSiteIndicators =
    [
        "linkedin", "github", "leetcode", "stackoverflow", "stack overflow", "coursera",
        "udemy", "edx.org", "khan academy", "khanacademy", "geeksforgeeks", "w3schools",
        "google scholar", "scholar.google", "wikipedia", "notion.so", "docs.google", "nptel"
    ];

    private static bool MatchesBlockedContent(
        string title,
        string[] keywords,
        HashSet<string> blockedDomains,
        bool studyYouTubeOnly,
        string[] studyTopics)
    {
        // Keep study-safe professional/coding/learning platforms accessible unless explicit Adult/Gambling terms appear.
        var isAdultOrGambling = TitleKeywords[Category.Adult].Any(k => ContainsWholeTokenOrDomain(title, k)) ||
                                TitleKeywords[Category.Gambling].Any(k => ContainsWholeTokenOrDomain(title, k));
        if (!isAdultOrGambling && StudySafeSiteIndicators.Any(s => title.Contains(s, StringComparison.OrdinalIgnoreCase)))
            return false;

        foreach (var kw in keywords)
        {
            if (ContainsWholeTokenOrDomain(title, kw))
                return true;
        }

        // Also match explicit domain names if present in browser title (e.g. "site.com - Brave").
        foreach (var token in title.Split([' ', '-', '|', '/', ':', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Contains('.') && blockedDomains.Contains(token.Trim('.')))
                return true;
        }

        if (studyYouTubeOnly && IsBlockedNonStudyYouTube(title, studyTopics))
            return true;

        return false;
    }

    private static bool IsBlockedNonStudyYouTube(string title, string[] customStudyTopics)
    {
        if (!title.Contains("YouTube", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var bad in YouTubeEntertainmentKeywords)
        {
            if (title.Contains(bad, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        // Allow bare YouTube landing/subscriptions page briefly so the user can type a search query.
        var trimmed = title.Trim();
        if (trimmed.StartsWith("YouTube -", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("YouTube —", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("YouTube", StringComparison.OrdinalIgnoreCase))
            return false;

        foreach (var custom in customStudyTopics)
        {
            if (ContainsWholeWord(title, custom))
                return false;
        }

        foreach (var good in YouTubeStudyKeywords)
        {
            if (ContainsWholeWord(title, good))
                return false;
        }

        return true;
    }

    private static bool ContainsWholeWord(string title, string phrase)
    {
        if (string.IsNullOrWhiteSpace(phrase)) return false;
        var start = 0;
        while (start < title.Length)
        {
            var idx = title.IndexOf(phrase, start, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return false;

            var leftOk = idx == 0 || !char.IsLetterOrDigit(title[idx - 1]);
            var rightIdx = idx + phrase.Length;
            var rightOk = rightIdx >= title.Length || !char.IsLetterOrDigit(title[rightIdx]);
            if (leftOk && rightOk)
                return true;

            start = idx + phrase.Length;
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
    private static extern bool IsWindow(IntPtr hWnd);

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
