using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using FocusGuard.Models;

namespace FocusGuard.Services;

public sealed record ResolvedBrowserSite(string Domain, AppCategory Category);

/// <summary>
/// Lightweight, zero-extension browser website tracker. Inspects the active browser window
/// title only when the foreground HWND or window title changes, mapping domains and major web
/// apps into canonical sites + categories with near-zero CPU overhead.
/// </summary>
public sealed partial class BrowserSiteTracker
{
    private static readonly HashSet<string> BrowserProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "brave", "chrome", "msedge", "msedge_proxy", "chrome_proxy",
        "firefox", "opera", "opera_gx", "vivaldi", "arc", "waterfox", "zen", "librewolf",
        "chromium", "thorium", "floorp", "comet", "yandex", "browser", "whale", "duckduckgo",
        "tor", "midori", "slimjet", "centbrowser", "maxthon"
    };

    private static readonly string[] BrowserSuffixes =
    [
        " - Brave", " - Google Chrome", " - Microsoft Edge", " - Microsoft\u200B Edge",
        " — Mozilla Firefox", " - Mozilla Firefox", " - Opera GX", " - Opera",
        " - Vivaldi", " - Arc", " - Waterfox", " - Zen Browser", " - LibreWolf",
        " - Chromium", " - Floorp", " - Thorium", " - Comet"
    ];

    private static readonly (string Keyword, string Domain, AppCategory Category)[] BrandRules =
    [
        ("playauctiongame", "playauctiongame.com", AppCategory.Games),
        ("play auction game", "playauctiongame.com", AppCategory.Games),
        ("codeshare", "codeshare.io", AppCategory.Development),
        ("codepen", "codepen.io", AppCategory.Development),
        ("replit", "replit.com", AppCategory.Development),
        ("hackerrank", "hackerrank.com", AppCategory.Development),
        ("codechef", "codechef.com", AppCategory.Development),
        ("codeforces", "codeforces.com", AppCategory.Development),
        ("geeksforgeeks", "geeksforgeeks.org", AppCategory.Development),
        ("w3schools", "w3schools.com", AppCategory.Development),
        ("coursera", "coursera.org", AppCategory.Productivity),
        ("udemy", "udemy.com", AppCategory.Productivity),
        ("cricbuzz", "cricbuzz.com", AppCategory.Entertainment),
        ("jiocinema", "jiocinema.com", AppCategory.Entertainment),
        ("flipkart", "flipkart.com", AppCategory.Browsers),
        ("zerodha", "kite.zerodha.com", AppCategory.Productivity),
        ("youtube", "youtube.com", AppCategory.Entertainment),
        ("netflix", "netflix.com", AppCategory.Entertainment),
        ("twitch", "twitch.tv", AppCategory.Entertainment),
        ("prime video", "primevideo.com", AppCategory.Entertainment),
        ("hotstar", "hotstar.com", AppCategory.Entertainment),
        ("spotify", "open.spotify.com", AppCategory.Entertainment),
        ("instagram", "instagram.com", AppCategory.Social),
        ("whatsapp", "web.whatsapp.com", AppCategory.Social),
        ("discord", "discord.com", AppCategory.Social),
        ("reddit", "reddit.com", AppCategory.Social),
        ("linkedin", "linkedin.com", AppCategory.Social),
        ("tiktok", "tiktok.com", AppCategory.Social),
        ("facebook", "facebook.com", AppCategory.Social),
        ("threads", "threads.net", AppCategory.Social),
        ("pinterest", "pinterest.com", AppCategory.Social),
        (" / x", "x.com", AppCategory.Social),
        ("twitter", "x.com", AppCategory.Social),
        ("github", "github.com", AppCategory.Development),
        ("gitlab", "gitlab.com", AppCategory.Development),
        ("stack overflow", "stackoverflow.com", AppCategory.Development),
        ("leetcode", "leetcode.com", AppCategory.Development),
        ("hacker news", "news.ycombinator.com", AppCategory.Development),
        ("microsoft learn", "learn.microsoft.com", AppCategory.Development),
        ("partner center", "partner.microsoft.com", AppCategory.Development),
        ("azure portal", "portal.azure.com", AppCategory.Development),
        ("google cloud", "console.cloud.google.com", AppCategory.Development),
        ("vercel", "vercel.com", AppCategory.Development),
        ("netlify", "netlify.com", AppCategory.Development),
        ("supabase", "supabase.com", AppCategory.Development),
        ("cloudflare", "dash.cloudflare.com", AppCategory.Development),
        ("chatgpt", "chatgpt.com", AppCategory.Productivity),
        ("claude", "claude.ai", AppCategory.Productivity),
        ("gemini", "gemini.google.com", AppCategory.Productivity),
        ("perplexity", "perplexity.ai", AppCategory.Productivity),
        ("notion", "notion.so", AppCategory.Productivity),
        ("figma", "figma.com", AppCategory.Productivity),
        ("canva", "canva.com", AppCategory.Productivity),
        ("gmail", "mail.google.com", AppCategory.Productivity),
        ("google docs", "docs.google.com", AppCategory.Productivity),
        ("google sheets", "sheets.google.com", AppCategory.Productivity),
        ("google slides", "slides.google.com", AppCategory.Productivity),
        ("google drive", "drive.google.com", AppCategory.Productivity),
        ("google meet", "meet.google.com", AppCategory.Productivity),
        ("google calendar", "calendar.google.com", AppCategory.Productivity),
        ("outlook", "outlook.live.com", AppCategory.Productivity),
        ("microsoft teams", "teams.microsoft.com", AppCategory.Productivity),
        ("wikipedia", "wikipedia.org", AppCategory.Productivity),
        ("amazon", "amazon.com", AppCategory.Browsers),
        ("google search", "google.com", AppCategory.Browsers),
        (" - google", "google.com", AppCategory.Browsers),
    ];

    private static readonly Dictionary<string, AppCategory> DomainCategoryOverrides = new(StringComparer.OrdinalIgnoreCase)
    {
        ["github.com"] = AppCategory.Development,
        ["gitlab.com"] = AppCategory.Development,
        ["stackoverflow.com"] = AppCategory.Development,
        ["leetcode.com"] = AppCategory.Development,
        ["localhost"] = AppCategory.Development,
        ["127.0.0.1"] = AppCategory.Development,
        ["learn.microsoft.com"] = AppCategory.Development,
        ["partner.microsoft.com"] = AppCategory.Development,
        ["vercel.com"] = AppCategory.Development,
        ["youtube.com"] = AppCategory.Entertainment,
        ["netflix.com"] = AppCategory.Entertainment,
        ["twitch.tv"] = AppCategory.Entertainment,
        ["playauctiongame.com"] = AppCategory.Games,
        ["instagram.com"] = AppCategory.Social,
        ["web.whatsapp.com"] = AppCategory.Social,
        ["whatsapp.com"] = AppCategory.Social,
        ["reddit.com"] = AppCategory.Social,
        ["x.com"] = AppCategory.Social,
        ["discord.com"] = AppCategory.Social,
        ["chatgpt.com"] = AppCategory.Productivity,
        ["claude.ai"] = AppCategory.Productivity,
        ["gemini.google.com"] = AppCategory.Productivity,
        ["notion.so"] = AppCategory.Productivity,
        ["figma.com"] = AppCategory.Productivity,
        ["docs.google.com"] = AppCategory.Productivity,
        ["mail.google.com"] = AppCategory.Productivity,
    };

    private static readonly HashSet<string> FileExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "png", "jpg", "jpeg", "gif", "svg", "webp", "ico", "bmp", "pdf", "txt",
        "html", "htm", "js", "mjs", "css", "json", "xml", "csv", "exe", "msi",
        "dll", "zip", "rar", "7z", "tar", "gz", "cs", "md", "wav", "mp3", "mp4"
    };

    private static readonly string[] IgnoredUrlPrefixes =
    [
        "about:", "chrome:", "edge:", "brave:", "opera:", "vivaldi:",
        "moz-extension:", "chrome-extension:", "devtools:", "file:", "view-source:", "data:", "javascript:"
    ];

    private nint _lastHwnd;
    private string _lastTitle = string.Empty;
    private ResolvedBrowserSite? _lastResolved;
    private long _lastUiaProbeMs;
    private long _lastNullRetryMs;
    private long _lastPeriodicVerifyMs;

    public const string InternalBrowserLabel = "Browser Tab";
    public const string LegacyInternalBrowserLabel = "new-tab & internal";
    public const string LocalFileBrowserLabel = "Local Document";
    public const string LegacyLocalFileBrowserLabel = "local-file";
    public const string OtherWebsitesPrefix = "other websites";

    private static readonly HashSet<string> DefaultBrowserTabHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "search.brave.com",
        "ntp.msn.com",
    };

    public static bool IsBrowserProcess(string processName) =>
        !string.IsNullOrWhiteSpace(processName) && BrowserProcesses.Contains(processName);

    public static bool IsSyntheticSiteBucket(string domain) =>
        string.IsNullOrWhiteSpace(domain) ||
        domain.Equals(InternalBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
        domain.Equals(LegacyInternalBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
        domain.Equals(LocalFileBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
        domain.Equals(LegacyLocalFileBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
        DefaultBrowserTabHosts.Contains(domain.Trim()) ||
        domain.StartsWith(OtherWebsitesPrefix, StringComparison.OrdinalIgnoreCase);

    public static string FormatDisplayName(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain))
            return InternalBrowserLabel;
        var trimmed = domain.Trim();
        if (trimmed.Equals(LegacyInternalBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(InternalBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
            DefaultBrowserTabHosts.Contains(trimmed))
            return InternalBrowserLabel;
        if (trimmed.Equals(LegacyLocalFileBrowserLabel, StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals(LocalFileBrowserLabel, StringComparison.OrdinalIgnoreCase))
            return LocalFileBrowserLabel;
        return domain;
    }

    public ResolvedBrowserSite ResolveBrowserFallbackSite(string? rawTitle = null)
    {
        if (!string.IsNullOrWhiteSpace(rawTitle) &&
            (rawTitle.Contains(".pdf", StringComparison.OrdinalIgnoreCase) ||
             rawTitle.Contains(".html", StringComparison.OrdinalIgnoreCase)))
        {
            return new ResolvedBrowserSite(LocalFileBrowserLabel, AppCategory.Productivity);
        }

        return new ResolvedBrowserSite(InternalBrowserLabel, AppCategory.Browsers);
    }

    public ResolvedBrowserSite? ResolveForegroundSite(string foregroundProcessName)
    {
        if (!IsBrowserProcess(foregroundProcessName))
            return null;

        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return null;

        var title = ReadWindowTitle(hwnd);
        if (string.IsNullOrWhiteSpace(title))
            return null;

        var nowMs = Environment.TickCount64;
        var cleanTitle = StripBrowserSuffixes(title);
        var hasExplicitDomain = DomainTokenRegex().IsMatch(cleanTitle);
        var sameWindowAndTitle = hwnd == _lastHwnd && title.Equals(_lastTitle, StringComparison.Ordinal);

        if (sameWindowAndTitle)
        {
            if (_lastResolved is not null)
            {
                // Re-verify URL every 5s when title lacks an explicit domain to catch SPA/same-title navigations.
                if (hasExplicitDomain || (nowMs - _lastPeriodicVerifyMs) < 5000)
                    return _lastResolved;
            }
            else if ((nowMs - _lastNullRetryMs) < 800)
            {
                return null;
            }
        }

        string? addressBarText = null;
        if (!string.IsNullOrWhiteSpace(cleanTitle) && !hasExplicitDomain)
        {
            if (sameWindowAndTitle || (nowMs - _lastUiaProbeMs) >= 120)
            {
                _lastUiaProbeMs = nowMs;
                _lastNullRetryMs = nowMs;
                _lastPeriodicVerifyMs = nowMs;
                addressBarText = BrowserAddressBarReader.TryReadAddressBarText(hwnd, timeoutMs: 220);
            }
        }
        else
        {
            _lastNullRetryMs = nowMs;
            _lastPeriodicVerifyMs = nowMs;
        }

        var resolved = ResolveFromTitleAndUrl(title, addressBarText);
        // Keep previous valid resolution if a periodic re-check timed out temporarily on same window+title.
        if (resolved is null && sameWindowAndTitle && _lastResolved is not null)
            return _lastResolved;

        _lastHwnd = hwnd;
        _lastTitle = title;
        _lastResolved = resolved;
        return resolved;
    }

    public static AppCategory CategorizeDomain(string domain)
    {
        if (DomainCategoryOverrides.TryGetValue(domain, out var cat))
            return cat;

        var lower = domain.ToLowerInvariant();
        if (lower.Contains("docs.") || lower.Contains("dev") || lower.Contains("api.") || lower.StartsWith("localhost"))
            return AppCategory.Development;
        return AppCategory.Browsers;
    }

    public static ResolvedBrowserSite? ResolveFromTitleAndUrl(string rawTitle, string? addressBarText = null)
    {
        if (TryExtractHostFromUrl(addressBarText, out var urlHost))
            return new ResolvedBrowserSite(urlHost, CategorizeDomain(urlHost));

        return ParseTitleToSite(rawTitle);
    }

    public static bool TryExtractHostFromUrl(string? rawUrl, out string host)
    {
        host = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUrl))
            return false;

        var trimmed = rawUrl.Trim();
        if (trimmed.Length > 2048 || trimmed.IndexOfAny(['\t', '\r', '\n']) >= 0)
            return false;

        foreach (var ignored in IgnoredUrlPrefixes)
        {
            if (trimmed.StartsWith(ignored, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        var hasScheme = trimmed.Contains("://", StringComparison.Ordinal);
        if (hasScheme &&
            !trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
            !trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Allow decoded spaces inside query/path (e.g. "https://example.com/search?q=hello world"
        // or "example.com/my page"), while rejecting spaces inside authority or search phrases.
        var afterSchemeIdx = hasScheme ? trimmed.IndexOf("://", StringComparison.Ordinal) + 3 : 0;
        var pathSplitIdx = trimmed.IndexOfAny(['/', '?', '#'], afterSchemeIdx);
        var authoritySpan = pathSplitIdx >= 0 ? trimmed[afterSchemeIdx..pathSplitIdx] : trimmed[afterSchemeIdx..];
        if (authoritySpan.Contains(' ') || string.IsNullOrWhiteSpace(authoritySpan))
            return false;

        // Reject bare email addresses (e.g. user@gmail.com) in web inputs.
        if (!hasScheme && authoritySpan.Contains('@'))
            return false;

        var cleanInput = pathSplitIdx >= 0 ? trimmed[..pathSplitIdx] : trimmed;
        var candidate = hasScheme ? cleanInput : "https://" + cleanInput;
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri))
            return false;

        if (!string.IsNullOrEmpty(uri.UserInfo))
            return false;

        var rawHost = uri.Host;
        if (string.IsNullOrWhiteSpace(rawHost))
            return false;

        var normalized = rawHost.Equals("localhost", StringComparison.OrdinalIgnoreCase) && !uri.IsDefaultPort && candidate.Contains($"localhost:{uri.Port}", StringComparison.OrdinalIgnoreCase)
            ? $"localhost:{uri.Port}"
            : NormalizeHost(rawHost);

        if (normalized.StartsWith("localhost", StringComparison.Ordinal))
        {
            host = normalized;
            return true;
        }

        var dot = normalized.LastIndexOf('.');
        if (dot <= 0 || dot >= normalized.Length - 2)
            return false;

        var tld = normalized[(dot + 1)..];
        if (FileExtensions.Contains(tld) || !tld.All(char.IsLetter))
            return false;

        if (DefaultBrowserTabHosts.Contains(normalized))
            return false;

        host = normalized;
        return true;
    }

    private static string StripBrowserSuffixes(string rawTitle)
    {
        var clean = rawTitle.Trim();
        foreach (var suffix in BrowserSuffixes)
        {
            if (clean.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                clean = clean[..^suffix.Length].Trim();
                break;
            }
        }

        return clean.Replace(" - Audio playing", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Replace(" - Muted", string.Empty, StringComparison.OrdinalIgnoreCase)
                    .Trim();
    }

    private static ResolvedBrowserSite? ParseTitleToSite(string rawTitle)
    {
        var clean = StripBrowserSuffixes(rawTitle);

        if (string.IsNullOrWhiteSpace(clean) || clean.Equals("New Tab", StringComparison.OrdinalIgnoreCase))
            return null;

        // 1. Check explicit domain / localhost token in title first.
        var match = DomainTokenRegex().Match(clean);
        if (match.Success)
        {
            var domain = NormalizeHost(match.Value);
            if (!string.IsNullOrEmpty(domain))
                return new ResolvedBrowserSite(domain, CategorizeDomain(domain));
        }

        // 2. Match known web platform titles accurately.
        var lower = clean.ToLowerInvariant();
        foreach (var (keyword, domain, cat) in BrandRules)
        {
            if (lower.Contains(keyword, StringComparison.Ordinal))
                return new ResolvedBrowserSite(domain, cat);
        }

        return null;
    }

    private static string NormalizeHost(string raw)
    {
        var host = raw.Trim().ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
            host = host[4..];
        var colon = host.IndexOf(':');
        if (colon > 0 && !host.StartsWith("localhost", StringComparison.Ordinal))
            host = host[..colon];
        return host;
    }

    private static string ReadWindowTitle(IntPtr hwnd)
    {
        var len = GetWindowTextLengthW(hwnd);
        if (len <= 0) return string.Empty;
        var sb = new StringBuilder(len + 1);
        _ = GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    [GeneratedRegex(@"\b(?:localhost(?::\d+)?|(?:[a-z0-9-]+\.)+(?:com|org|net|io|dev|ai|app|in|co|edu|gov|tv|so|gg|me|xyz|live|game|games|tech|site|online|store|shop|cloud|uk|de|fr|jp|au|ca|br))\b", RegexOptions.IgnoreCase)]
    private static partial Regex DomainTokenRegex();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLengthW(IntPtr hWnd);
}
