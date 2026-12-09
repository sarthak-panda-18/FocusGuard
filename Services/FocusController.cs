using System.Security;
using System.Text.Json;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage;

namespace FocusGuard.Services;

public sealed record Session(
    DateTimeOffset StartedAt,
    DateTimeOffset EndsAt,
    int PlannedMinutes,
    Category[] Categories,
    bool BlockApps,
    bool Strict,
    bool IsBreakPhase = false,
    bool IsPomodoro = false,
    int PomodoroBreakMinutes = 5,
    int PomodoroWorkMinutes = 25,
    bool StartedBySchedule = false,
    bool StudyYouTubeOnly = false,
    bool IsPaused = false,
    int PausedRemainingSeconds = 0,
    bool IsEmergencyBreak = false,
    int EmergencyReturnRemainingSeconds = 0);

/// <summary>Owns focus sessions, custom/category blocks, Pomodoro cycles, daily schedules, and Focus Streaks.</summary>
public sealed class FocusController
{
    private const string SettingKey = "ActiveSession";

    private readonly ScreenTimeDatabase? _db;
    private readonly AppSettings? _settings;
    private readonly HostsBlocker _hosts = new();
    private readonly AppBlocker _apps = new();
    private readonly BrowserGuardService _browserGuard = new();
    private readonly BrowserGuardService _customSiteGuard = new();

    private string? _suppressedScheduleWindow;
    private bool _scheduleStartInFlight;

    public BlocklistService Lists { get; } = new();
    public Session? Current { get; private set; }
    public bool HostsBlockingActive { get; private set; }

    public bool IsActive => Current is { } s && (s.IsPaused || s.EndsAt > DateTimeOffset.Now);

    /// <summary>Raised when a focus work session finishes cleanly without being stopped early; carries updated streak days.</summary>
    public event Action<int>? SessionCompleted;
    public event Action? SessionStateChanged;

    public FocusController(ScreenTimeDatabase? db = null, AppSettings? settings = null)
    {
        _db = db;
        _settings = settings;
    }

    public async Task StartAsync(
        int minutes,
        Category[] categories,
        bool blockApps,
        bool strict,
        bool isPomodoro = false,
        int breakMinutes = 5,
        bool startedBySchedule = false,
        bool studyYouTubeOnly = false)
    {
        var now = DateTimeOffset.Now;
        var session = new Session(
            now,
            now.AddMinutes(minutes),
            minutes,
            categories,
            blockApps,
            strict,
            IsBreakPhase: false,
            IsPomodoro: isPomodoro,
            PomodoroBreakMinutes: breakMinutes,
            PomodoroWorkMinutes: minutes,
            StartedBySchedule: startedBySchedule,
            StudyYouTubeOnly: studyYouTubeOnly);
        await ApplyAsync(session);
        ApplicationData.Current.LocalSettings.Values[SettingKey] =
            JsonSerializer.Serialize(session, FocusGuardJsonContext.Default.Session);
        SessionStateChanged?.Invoke();
    }

    /// <summary>Call on launch: resumes a running session, awards streak if a saved work session completed while closed, or cleans up.</summary>
    public async Task ResumeAsync()
    {
        if (ApplicationData.Current.LocalSettings.Values[SettingKey] is string json)
        {
            Session? saved = null;
            try { saved = JsonSerializer.Deserialize(json, FocusGuardJsonContext.Default.Session); } catch { }

            if (saved is not null)
            {
                if (saved.IsPaused || saved.EndsAt > DateTimeOffset.Now)
                {
                    await ApplyAsync(saved);
                    return;
                }

                if (saved.IsEmergencyBreak)
                {
                    Current = saved;
                    await ResumeFromEmergencyAsync();
                    return;
                }

                if (!saved.IsBreakPhase)
                {
                    ClearBlocksOnly();
                    RecordWorkCompletion(saved, notify: true);
                    return;
                }
            }
        }
        ClearBlocksOnly();
    }

    public void RefreshCustomSiteGuard()
    {
        if (IsActive && Current is { IsBreakPhase: false } activeSession)
        {
            _customSiteGuard.Stop();
            _ = ApplyAsync(activeSession);
            return;
        }

        var customDomains = _settings?.GetCustomDomainList() ?? [];
        if (customDomains.Length == 0)
        {
            _customSiteGuard.Stop();
            return;
        }

        var domainSet = new HashSet<string>(customDomains, StringComparer.OrdinalIgnoreCase);
        var keywords = BuildDomainKeywords(customDomains);
        _customSiteGuard.Start([], domainSet, strict: false, keywords);
    }

    public void Tick()
    {
        if (Current is { } s)
        {
            if (s.IsPaused)
                return;

            if (s.EndsAt <= DateTimeOffset.Now)
            {
                if (s.IsEmergencyBreak)
                {
                    _ = ResumeFromEmergencyAsync();
                    return;
                }
                CompleteOrAdvancePhase(s);
            }
            return;
        }

        if (!IsActive)
            CheckDailySchedule();
    }

    public void Pause()
    {
        if (Current is not { IsPaused: false, Strict: false, IsBreakPhase: false } s)
            return;

        var remainSec = Math.Max(1, (int)Math.Ceiling((s.EndsAt - DateTimeOffset.Now).TotalSeconds));
        _apps.Stop();
        _browserGuard.Stop();
        HostsBlockingActive = false;
        try { _hosts.Clear(); } catch { }

        var paused = s with { IsPaused = true, PausedRemainingSeconds = remainSec };
        Current = paused;
        ApplicationData.Current.LocalSettings.Values[SettingKey] =
            JsonSerializer.Serialize(paused, FocusGuardJsonContext.Default.Session);
        SessionStateChanged?.Invoke();
    }

    public async Task ResumePausedAsync()
    {
        if (Current is not { IsPaused: true } s)
            return;

        var now = DateTimeOffset.Now;
        var resumed = s with
        {
            IsPaused = false,
            PausedRemainingSeconds = 0,
            EndsAt = now.AddSeconds(Math.Max(1, s.PausedRemainingSeconds))
        };
        await ApplyAsync(resumed);
        ApplicationData.Current.LocalSettings.Values[SettingKey] =
            JsonSerializer.Serialize(resumed, FocusGuardJsonContext.Default.Session);
        SessionStateChanged?.Invoke();
    }

    public void StartEmergencyBreak()
    {
        if (Current is not { Strict: true, IsBreakPhase: false, IsEmergencyBreak: false } s)
            return;

        var remainSec = Math.Max(1, (int)Math.Ceiling((s.EndsAt - DateTimeOffset.Now).TotalSeconds));
        _apps.Stop();
        _browserGuard.Stop();
        HostsBlockingActive = false;
        try { _hosts.Clear(); } catch { }

        var emergency = s with
        {
            IsEmergencyBreak = true,
            EmergencyReturnRemainingSeconds = remainSec,
            EndsAt = DateTimeOffset.Now.AddMinutes(5),
            PlannedMinutes = 5
        };
        Current = emergency;
        ApplicationData.Current.LocalSettings.Values[SettingKey] =
            JsonSerializer.Serialize(emergency, FocusGuardJsonContext.Default.Session);
        ShowToast("Emergency 5m break started", "Blocks paused for 5 minutes — Strict Mode will resume automatically.");
        SessionStateChanged?.Invoke();
    }

    public async Task ResumeFromEmergencyAsync()
    {
        if (Current is not { IsEmergencyBreak: true } s)
            return;

        var now = DateTimeOffset.Now;
        var remainSec = Math.Max(1, s.EmergencyReturnRemainingSeconds);
        var resumed = s with
        {
            IsEmergencyBreak = false,
            EmergencyReturnRemainingSeconds = 0,
            PlannedMinutes = s.PomodoroWorkMinutes,
            EndsAt = now.AddSeconds(remainSec)
        };
        await ApplyAsync(resumed);
        ApplicationData.Current.LocalSettings.Values[SettingKey] =
            JsonSerializer.Serialize(resumed, FocusGuardJsonContext.Default.Session);
        ShowToast("Strict Mode resumed", "Emergency break ended — distracting apps and websites are locked again.");
        SessionStateChanged?.Invoke();
    }

    /// <summary>Stops an active session early without awarding streak credit.</summary>
    public void Stop()
    {
        if (Current is { StartedBySchedule: true } || (_settings?.ScheduleEnabled ?? false))
        {
            if (TryGetActiveScheduleWindow(DateTime.Now, out var endLocal))
                _suppressedScheduleWindow = endLocal.ToString("yyyy-MM-dd-HH");
        }

        ClearBlocksOnly();
        SessionStateChanged?.Invoke();
    }

    private void ClearBlocksOnly()
    {
        _apps.Stop();
        _browserGuard.Stop();
        HostsBlockingActive = false;
        try { _hosts.Clear(); } catch { }
        Current = null;
        ApplicationData.Current.LocalSettings.Values.Remove(SettingKey);
        RefreshCustomSiteGuard();
    }

    private void CompleteOrAdvancePhase(Session s)
    {
        ClearBlocksOnly();

        if (!s.IsBreakPhase)
        {
            var streak = RecordWorkCompletion(s, notify: !s.IsPomodoro);
            PlayBellChime();

            if (s.IsPomodoro)
            {
                var breakMins = Math.Clamp(s.PomodoroBreakMinutes, 1, 1440);
                var now = DateTimeOffset.Now;
                var breakSession = s with
                {
                    StartedAt = now,
                    EndsAt = now.AddMinutes(breakMins),
                    PlannedMinutes = breakMins,
                    IsBreakPhase = true
                };
                Current = breakSession;
                ApplicationData.Current.LocalSettings.Values[SettingKey] =
                    JsonSerializer.Serialize(breakSession, FocusGuardJsonContext.Default.Session);
                ShowToast($"Focus complete! {streak}-day streak", $"Break started for {breakMins}m — next focus session starts automatically.");
                SessionStateChanged?.Invoke();
                return;
            }

            SessionStateChanged?.Invoke();
            return;
        }

        // Break ended -> advance to next Pomodoro focus cycle automatically
        PlayBellChime();
        var workMins = Math.Clamp(s.PomodoroWorkMinutes, 1, 100_000);
        _ = StartNextPomodoroWorkAsync(workMins, s);
    }

    private async Task StartNextPomodoroWorkAsync(int workMins, Session prev)
    {
        try
        {
            await StartAsync(
                workMins,
                prev.Categories,
                prev.BlockApps,
                prev.Strict,
                isPomodoro: true,
                breakMinutes: prev.PomodoroBreakMinutes,
                startedBySchedule: prev.StartedBySchedule,
                studyYouTubeOnly: prev.StudyYouTubeOnly);
            ShowToast("Break over — focus started", $"Next {workMins}m focus session is now active.");
        }
        catch { ClearBlocksOnly(); }
    }

    private int RecordWorkCompletion(Session s, bool notify)
    {
        var plannedMins = s.PlannedMinutes > 0
            ? s.PlannedMinutes
            : Math.Max(1, (int)Math.Round((s.EndsAt - s.StartedAt).TotalMinutes));

        var completedDate = DateOnly.FromDateTime(s.EndsAt.LocalDateTime);
        var categoriesText = string.Join(",", s.Categories);
        _db?.RecordCompletedFocusSession(completedDate, s.EndsAt, plannedMins, categoriesText);

        var streak = _db?.GetFocusStreakStats(DateOnly.FromDateTime(DateTime.Now)).CurrentStreak ?? 1;
        if (notify)
        {
            ShowToast(
                $"Focus session complete! {streak}-day streak",
                $"You finished {plannedMins}m without stopping. Keep your streak going tomorrow!");
        }
        SessionCompleted?.Invoke(streak);
        return streak;
    }

    private void CheckDailySchedule()
    {
        if (_scheduleStartInFlight || _settings is null || !_settings.ScheduleEnabled)
            return;

        if (!TryGetActiveScheduleWindow(DateTime.Now, out var endLocal))
            return;

        var windowKey = endLocal.ToString("yyyy-MM-dd-HH");
        if (string.Equals(_suppressedScheduleWindow, windowKey, StringComparison.Ordinal))
            return;

        var minsRemaining = (int)Math.Floor((endLocal - DateTimeOffset.Now).TotalMinutes);
        if (minsRemaining < 1)
            return;

        _scheduleStartInFlight = true;
        _ = StartScheduledWindowAsync(minsRemaining, endLocal, windowKey);
    }

    private async Task StartScheduledWindowAsync(int minutes, DateTimeOffset endLocal, string windowKey)
    {
        try
        {
            await StartAsync(
                Math.Clamp(minutes, 1, 720),
                [Category.Social, Category.Adult, Category.Gambling],
                blockApps: true,
                strict: false,
                isPomodoro: false,
                startedBySchedule: true);
            ShowToast("Scheduled Focus started", $"Focus Mode is active until {endLocal.LocalDateTime:t}.");
        }
        catch
        {
            _suppressedScheduleWindow = windowKey;
        }
        finally
        {
            _scheduleStartInFlight = false;
        }
    }

    private bool TryGetActiveScheduleWindow(DateTime nowLocal, out DateTimeOffset endLocal)
    {
        endLocal = default;
        if (_settings is null || !_settings.ScheduleEnabled)
            return false;

        if (_settings.ScheduleWeekdaysOnly && nowLocal.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            return false;

        var start = _settings.ScheduleStartHour;
        var end = _settings.ScheduleEndHour;
        if (start == end)
            return false;

        var today = nowLocal.Date;
        if (start < end)
        {
            if (nowLocal.Hour < start || nowLocal.Hour >= end)
                return false;
            endLocal = new DateTimeOffset(today.AddHours(end));
            return true;
        }

        // Overnight schedule (e.g. 22:00 -> 07:00)
        if (nowLocal.Hour >= start)
        {
            endLocal = new DateTimeOffset(today.AddDays(1).AddHours(end));
            return true;
        }
        if (nowLocal.Hour < end)
        {
            endLocal = new DateTimeOffset(today.AddHours(end));
            return true;
        }
        return false;
    }

    private async Task ApplyAsync(Session s)
    {
        if (s.IsBreakPhase || s.IsPaused || s.IsEmergencyBreak)
        {
            _apps.Stop();
            _browserGuard.Stop();
            HostsBlockingActive = false;
            try { _hosts.Clear(); } catch { }
            Current = s;
            return;
        }

        var customDomains = _settings?.GetCustomDomainList() ?? [];
        var customApps = _settings?.GetCustomAppList() ?? [];
        var blockFullYouTube = s.BlockApps && !s.StudyYouTubeOnly;

        if (s.Categories.Length > 0 || s.BlockApps || customDomains.Length > 0 || s.StudyYouTubeOnly)
        {
            _customSiteGuard.Stop();
            var isAdmin = HostsBlocker.IsAdministrator();
            var domains = s.Categories.Length > 0
                ? await Lists.GetDomainsAsync(s.Categories, includeCachedLists: isAdmin)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var distractingDomains = s.BlockApps
                ? BlocklistService.GetDistractingAppDomains(includeYouTube: blockFullYouTube)
                : Array.Empty<string>();
            foreach (var d in distractingDomains)
                domains.Add(d);

            var seedDomainList = s.Categories.SelectMany(BlocklistService.GetSeedDomains);
            var customKeywords = BuildDomainKeywords(customDomains.Concat(seedDomainList).Concat(distractingDomains));
            foreach (var d in customDomains)
                domains.Add(d);

            if (isAdmin)
            {
                _hosts.Apply(domains);
                HostsBlockingActive = true;
            }
            else
            {
                HostsBlockingActive = false;
            }

            _browserGuard.Start(
                s.Categories,
                domains,
                s.Strict,
                customKeywords,
                s.StudyYouTubeOnly,
                _settings?.GetStudyTopicList());
        }
        else
        {
            _browserGuard.Stop();
            _customSiteGuard.Stop();
        }

        var blockBetting = s.Categories.Contains(Category.Gambling);
        if (s.BlockApps || blockBetting || customApps.Length > 0)
            _apps.Start(s.BlockApps, blockBetting, customApps, blockFullYouTube);
        else
            _apps.Stop();

        Current = s;
    }

    private static List<string> BuildDomainKeywords(IEnumerable<string> customDomains)
    {
        var keywords = new List<string>();
        foreach (var raw in customDomains)
        {
            var d = raw.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(d)) continue;
            keywords.Add(d);

            if (d == "x.com")
            {
                keywords.Add(" / x");
                keywords.Add("twitter");
                continue;
            }
            if (d == "mail.google.com")
            {
                keywords.Add("gmail");
                keywords.Add("mail.google");
                continue;
            }

            var parts = d.Split('.', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                var first = parts[0];
                var sld = parts[^2];
                if (first.Length >= 3 && first is not ("www" or "web" or "open" or "app"))
                    keywords.Add(parts.Length > 2 ? $"{first}.{sld}" : first);
                if (sld.Length >= 3 && sld is not ("google" or "microsoft" or "yahoo" or "amazon"))
                    keywords.Add(sld);
                if (first.Length >= 3 && parts.Length == 2)
                    keywords.Add(first);
            }
        }
        return keywords.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private void PlayBellChime()
    {
        if (_settings?.MuteIntroSound == true)
            return;

        try
        {
            var player = new MediaPlayer { Volume = 0.65 };
            player.MediaEnded += (p, _) => { try { p.Dispose(); } catch { } };
            player.Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/SessionComplete.wav"));
            player.Play();
        }
        catch { }
    }

    private static void ShowToast(string title, string body)
    {
        try
        {
            var notification = new AppNotificationBuilder()
                .AddText(SecurityElement.Escape(title) ?? title)
                .AddText(SecurityElement.Escape(body) ?? body)
                .BuildNotification();
            AppNotificationManager.Default.Show(notification);
        }
        catch { }
    }
}
