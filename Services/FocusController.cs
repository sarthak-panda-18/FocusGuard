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
public sealed class FocusController : IDisposable
{
    private const string SettingKey = "ActiveSession";

    private readonly ScreenTimeDatabase? _db;
    private readonly AppSettings? _settings;
    private readonly HostsBlocker _hosts = new();
    private readonly AppBlocker _apps = new();
    private readonly BrowserGuardService _browserGuard = new();
    private readonly BrowserGuardService _customSiteGuard = new();
    private readonly object _stateGate = new();
    private readonly object _hostsGate = new();

    private string? _suppressedScheduleWindow;
    private int _scheduleStartInFlight;
    private int _emergencyResumeInFlight;
    private int _pomodoroTransitionInFlight;
    private int _tickBusy;
    private long _sessionGeneration;
    private bool _disposed;

    public BlocklistService Lists { get; } = new();
    public Session? Current { get; private set; }
    public bool HostsBlockingActive { get; private set; }

    public bool IsActive => !_disposed && Current is { } s && (s.IsPaused || s.EndsAt > DateTimeOffset.Now);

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
        if (_disposed) return;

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

        long gen;
        lock (_stateGate)
        {
            if (_disposed) return;
            gen = Interlocked.Increment(ref _sessionGeneration);
        }

        var applied = await ApplyAsync(session, gen).ConfigureAwait(false);
        if (!applied) return;

        TrySaveSession(session);
        SessionStateChanged?.Invoke();
    }

    /// <summary>Call on launch: resumes a running session, awards streak if a saved work session completed while closed, or cleans up.</summary>
    public async Task ResumeAsync()
    {
        if (_disposed) return;

        var saved = TryLoadSavedSession();
        if (saved is not null)
        {
            if (saved.IsPaused || saved.EndsAt > DateTimeOffset.Now)
            {
                var gen = Interlocked.Increment(ref _sessionGeneration);
                await ApplyAsync(saved, gen).ConfigureAwait(false);
                return;
            }

            if (saved.IsEmergencyBreak)
            {
                lock (_stateGate)
                    Current = saved;
                await ResumeFromEmergencyAsync().ConfigureAwait(false);
                return;
            }

            if (!saved.IsBreakPhase)
            {
                ClearBlocksOnly();
                RecordWorkCompletion(saved, notify: true);
                return;
            }
        }
        ClearBlocksOnly();
    }

    public void RefreshCustomSiteGuard()
    {
        if (_disposed) return;

        Session? activeCopy = null;
        long gen = 0;
        lock (_stateGate)
        {
            if (Current is { IsBreakPhase: false, IsPaused: false, IsEmergencyBreak: false } activeSession &&
                activeSession.EndsAt > DateTimeOffset.Now)
            {
                activeCopy = activeSession;
                gen = Interlocked.Increment(ref _sessionGeneration);
            }
        }

        if (activeCopy is not null)
        {
            _customSiteGuard.Stop();
            _ = ApplyAsync(activeCopy, gen);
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
        if (_disposed) return;
        if (Interlocked.CompareExchange(ref _tickBusy, 1, 0) == 1)
            return;

        try
        {
            Session? s;
            lock (_stateGate)
                s = Current;

            if (s is not null)
            {
                if (s.IsPaused)
                    return;

                if (s.EndsAt <= DateTimeOffset.Now)
                {
                    if (s.IsEmergencyBreak)
                    {
                        if (Interlocked.CompareExchange(ref _emergencyResumeInFlight, 1, 0) == 0)
                            _ = ResumeFromEmergencyCoreAsync();
                        return;
                    }
                    CompleteOrAdvancePhase(s);
                }
                return;
            }

            if (!IsActive && Volatile.Read(ref _pomodoroTransitionInFlight) == 0)
                CheckDailySchedule();
        }
        finally
        {
            Interlocked.Exchange(ref _tickBusy, 0);
        }
    }

    public void Pause()
    {
        Session? paused = null;
        lock (_stateGate)
        {
            if (_disposed || Current is not { IsPaused: false, Strict: false, IsBreakPhase: false } s)
                return;

            Interlocked.Increment(ref _sessionGeneration);
            var remainSec = Math.Max(1, (int)Math.Ceiling((s.EndsAt - DateTimeOffset.Now).TotalSeconds));
            _apps.Stop();
            _browserGuard.Stop();
            HostsBlockingActive = false;

            paused = s with { IsPaused = true, PausedRemainingSeconds = remainSec };
            Current = paused;
        }

        ClearHostsSafe();
        TrySaveSession(paused);
        SessionStateChanged?.Invoke();
    }

    public async Task ResumePausedAsync()
    {
        Session resumed;
        long gen;
        lock (_stateGate)
        {
            if (_disposed || Current is not { IsPaused: true } s)
                return;

            gen = Interlocked.Increment(ref _sessionGeneration);
            var now = DateTimeOffset.Now;
            resumed = s with
            {
                IsPaused = false,
                PausedRemainingSeconds = 0,
                EndsAt = now.AddSeconds(Math.Max(1, s.PausedRemainingSeconds))
            };
        }

        if (!await ApplyAsync(resumed, gen).ConfigureAwait(false))
            return;

        TrySaveSession(resumed);
        SessionStateChanged?.Invoke();
    }

    public void StartEmergencyBreak()
    {
        Session? emergency = null;
        lock (_stateGate)
        {
            if (_disposed || Current is not { Strict: true, IsBreakPhase: false, IsEmergencyBreak: false } s)
                return;

            Interlocked.Increment(ref _sessionGeneration);
            var remainSec = Math.Max(1, (int)Math.Ceiling((s.EndsAt - DateTimeOffset.Now).TotalSeconds));
            _apps.Stop();
            _browserGuard.Stop();
            HostsBlockingActive = false;

            emergency = s with
            {
                IsEmergencyBreak = true,
                EmergencyReturnRemainingSeconds = remainSec,
                EndsAt = DateTimeOffset.Now.AddMinutes(5),
                PlannedMinutes = 5
            };
            Current = emergency;
        }

        ClearHostsSafe();
        TrySaveSession(emergency);
        ShowToast("Emergency 5m break started", "Blocks paused for 5 minutes — Strict Mode will resume automatically.");
        SessionStateChanged?.Invoke();
    }

    public Task ResumeFromEmergencyAsync()
    {
        if (Interlocked.CompareExchange(ref _emergencyResumeInFlight, 1, 0) != 0)
            return Task.CompletedTask;

        return ResumeFromEmergencyCoreAsync();
    }

    private async Task ResumeFromEmergencyCoreAsync()
    {
        try
        {
            Session resumed;
            long gen;
            lock (_stateGate)
            {
                if (_disposed || Current is not { IsEmergencyBreak: true } s)
                    return;

                gen = Interlocked.Increment(ref _sessionGeneration);
                var now = DateTimeOffset.Now;
                var remainSec = Math.Max(1, s.EmergencyReturnRemainingSeconds);
                resumed = s with
                {
                    IsEmergencyBreak = false,
                    EmergencyReturnRemainingSeconds = 0,
                    PlannedMinutes = s.PomodoroWorkMinutes,
                    EndsAt = now.AddSeconds(remainSec)
                };
            }

            if (!await ApplyAsync(resumed, gen).ConfigureAwait(false))
                return;

            TrySaveSession(resumed);
            ShowToast("Strict Mode resumed", "Emergency break ended — distracting apps and websites are locked again.");
            SessionStateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Failed to resume from emergency break.", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _emergencyResumeInFlight, 0);
        }
    }

    /// <summary>Stops an active session early without awarding streak credit.</summary>
    public void Stop()
    {
        lock (_stateGate)
        {
            if (Current is { StartedBySchedule: true } || (_settings?.ScheduleEnabled ?? false))
            {
                if (TryGetActiveScheduleWindow(DateTime.Now, out var endLocal))
                    _suppressedScheduleWindow = endLocal.ToString("yyyy-MM-dd-HH");
            }
        }

        ClearBlocksOnly();
        SessionStateChanged?.Invoke();
    }

    private void ClearBlocksOnly()
    {
        lock (_stateGate)
        {
            Interlocked.Increment(ref _sessionGeneration);
            _apps.Stop();
            _browserGuard.Stop();
            HostsBlockingActive = false;
            Current = null;
        }

        ClearHostsSafe();
        TryClearSavedSession();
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
                lock (_stateGate)
                {
                    if (_disposed) return;
                    Current = breakSession;
                }
                TrySaveSession(breakSession);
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
        if (Interlocked.CompareExchange(ref _pomodoroTransitionInFlight, 1, 0) == 0)
            _ = StartNextPomodoroWorkAsync(workMins, s);
    }

    private async Task StartNextPomodoroWorkAsync(int workMins, Session prev)
    {
        try
        {
            if (_disposed) return;
            await StartAsync(
                workMins,
                prev.Categories,
                prev.BlockApps,
                prev.Strict,
                isPomodoro: true,
                breakMinutes: prev.PomodoroBreakMinutes,
                startedBySchedule: prev.StartedBySchedule,
                studyYouTubeOnly: prev.StudyYouTubeOnly).ConfigureAwait(false);
            ShowToast("Break over — focus started", $"Next {workMins}m focus session is now active.");
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Failed to start next Pomodoro work cycle.", ex);
            ClearBlocksOnly();
        }
        finally
        {
            Interlocked.Exchange(ref _pomodoroTransitionInFlight, 0);
        }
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
        if (Volatile.Read(ref _scheduleStartInFlight) == 1 || _settings is null || !_settings.ScheduleEnabled || _disposed)
            return;

        if (!TryGetActiveScheduleWindow(DateTime.Now, out var endLocal))
            return;

        var windowKey = endLocal.ToString("yyyy-MM-dd-HH");
        if (string.Equals(_suppressedScheduleWindow, windowKey, StringComparison.Ordinal))
            return;

        var minsRemaining = (int)Math.Floor((endLocal - DateTimeOffset.Now).TotalMinutes);
        if (minsRemaining < 1)
            return;

        if (Interlocked.CompareExchange(ref _scheduleStartInFlight, 1, 0) == 0)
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
                startedBySchedule: true).ConfigureAwait(false);
            ShowToast("Scheduled Focus started", $"Focus Mode is active until {endLocal.LocalDateTime:t}.");
        }
        catch
        {
            _suppressedScheduleWindow = windowKey;
        }
        finally
        {
            Interlocked.Exchange(ref _scheduleStartInFlight, 0);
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

    private async Task<bool> ApplyAsync(Session s, long expectedGeneration)
    {
        if (s.IsBreakPhase || s.IsPaused || s.IsEmergencyBreak)
        {
            lock (_stateGate)
            {
                if (_disposed || Interlocked.Read(ref _sessionGeneration) != expectedGeneration)
                    return false;
                _apps.Stop();
                _browserGuard.Stop();
                HostsBlockingActive = false;
                Current = s;
            }
            ClearHostsSafe();
            return true;
        }

        var customDomains = _settings?.GetCustomDomainList() ?? [];
        var customApps = _settings?.GetCustomAppList() ?? [];
        var blockFullYouTube = s.BlockApps && !s.StudyYouTubeOnly;

        if (s.Categories.Length > 0 || s.BlockApps || customDomains.Length > 0 || s.StudyYouTubeOnly)
        {
            _customSiteGuard.Stop();
            var isAdmin = HostsBlocker.IsAdministrator();
            var domains = s.Categories.Length > 0
                ? await Lists.GetDomainsAsync(s.Categories, includeCachedLists: isAdmin).ConfigureAwait(false)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (_disposed || Interlocked.Read(ref _sessionGeneration) != expectedGeneration)
                return false;

            var distractingDomains = s.BlockApps
                ? BlocklistService.GetDistractingAppDomains(includeYouTube: blockFullYouTube)
                : Array.Empty<string>();
            foreach (var d in distractingDomains)
                domains.Add(d);

            var seedDomainList = s.Categories.SelectMany(BlocklistService.GetSeedDomains);
            var customKeywords = BuildDomainKeywords(customDomains.Concat(seedDomainList).Concat(distractingDomains));
            foreach (var d in customDomains)
                domains.Add(d);

            var hostsApplied = false;
            if (isAdmin)
            {
                lock (_hostsGate)
                {
                    if (_disposed || Interlocked.Read(ref _sessionGeneration) != expectedGeneration)
                        return false;
                    _hosts.Apply(domains);
                    hostsApplied = true;
                }
            }

            lock (_stateGate)
            {
                if (_disposed || Interlocked.Read(ref _sessionGeneration) != expectedGeneration)
                {
                    if (hostsApplied) ClearHostsSafe();
                    return false;
                }

                HostsBlockingActive = hostsApplied;
                _browserGuard.Start(
                    s.Categories,
                    domains,
                    s.Strict,
                    customKeywords,
                    s.StudyYouTubeOnly,
                    _settings?.GetStudyTopicList());
            }
        }
        else
        {
            lock (_stateGate)
            {
                if (_disposed || Interlocked.Read(ref _sessionGeneration) != expectedGeneration)
                    return false;
                _browserGuard.Stop();
                _customSiteGuard.Stop();
            }
        }

        var blockBetting = s.Categories.Contains(Category.Gambling);
        lock (_stateGate)
        {
            if (_disposed || Interlocked.Read(ref _sessionGeneration) != expectedGeneration)
                return false;

            if (s.BlockApps || blockBetting || customApps.Length > 0)
                _apps.Start(s.BlockApps, blockBetting, customApps, blockFullYouTube);
            else
                _apps.Stop();

            Current = s;
            return true;
        }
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
        if (_disposed || _settings?.MuteIntroSound == true)
            return;

        try
        {
            var player = new MediaPlayer { Volume = 0.65 };
            var disposed = 0;
            void Cleanup()
            {
                if (Interlocked.Exchange(ref disposed, 1) == 0)
                    try { player.Dispose(); } catch { }
            }

            player.MediaEnded += (_, _) => Cleanup();
            player.MediaFailed += (_, _) => Cleanup();
            player.Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/SessionComplete.wav"));
            player.Play();
        }
        catch { }
    }

    private void ClearHostsSafe()
    {
        try
        {
            lock (_hostsGate)
                _hosts.Clear();
        }
        catch { }
    }

    private static void TrySaveSession(Session session)
    {
        try
        {
            ApplicationData.Current.LocalSettings.Values[SettingKey] =
                JsonSerializer.Serialize(session, FocusGuardJsonContext.Default.Session);
        }
        catch { }
    }

    private static void TryClearSavedSession()
    {
        try
        {
            ApplicationData.Current.LocalSettings.Values.Remove(SettingKey);
        }
        catch { }
    }

    private static Session? TryLoadSavedSession()
    {
        try
        {
            if (ApplicationData.Current.LocalSettings.Values[SettingKey] is string json)
                return JsonSerializer.Deserialize(json, FocusGuardJsonContext.Default.Session);
        }
        catch { }
        return null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Interlocked.Increment(ref _sessionGeneration);
        _apps.Dispose();
        _browserGuard.Dispose();
        _customSiteGuard.Dispose();
        ClearHostsSafe();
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
