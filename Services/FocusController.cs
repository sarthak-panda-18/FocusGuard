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
    bool StartedBySchedule = false);

/// <summary>Owns focus sessions, custom/category blocks, Pomodoro cycles, daily schedules, and Focus Streaks.</summary>
public sealed class FocusController
{
    private const string SettingKey = "ActiveSession";

    private readonly ScreenTimeDatabase? _db;
    private readonly AppSettings? _settings;
    private readonly HostsBlocker _hosts = new();
    private readonly AppBlocker _apps = new();
    private readonly BrowserGuardService _browserGuard = new();

    private string? _suppressedScheduleWindow;
    private bool _scheduleStartInFlight;

    public BlocklistService Lists { get; } = new();
    public Session? Current { get; private set; }
    public bool HostsBlockingActive { get; private set; }

    public bool IsActive => Current is { } s && s.EndsAt > DateTimeOffset.Now;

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
        bool startedBySchedule = false)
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
            StartedBySchedule: startedBySchedule);
        await ApplyAsync(session);
        ApplicationData.Current.LocalSettings.Values[SettingKey] = JsonSerializer.Serialize(session);
        SessionStateChanged?.Invoke();
    }

    /// <summary>Call on launch: resumes a running session, awards streak if a saved work session completed while closed, or cleans up.</summary>
    public async Task ResumeAsync()
    {
        if (ApplicationData.Current.LocalSettings.Values[SettingKey] is string json)
        {
            Session? saved = null;
            try { saved = JsonSerializer.Deserialize<Session>(json); } catch { }

            if (saved is not null)
            {
                if (saved.EndsAt > DateTimeOffset.Now)
                {
                    await ApplyAsync(saved);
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

    public void Tick()
    {
        if (Current is { } s && s.EndsAt <= DateTimeOffset.Now)
        {
            CompleteOrAdvancePhase(s);
            return;
        }

        if (!IsActive)
            CheckDailySchedule();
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
                var breakMins = Math.Clamp(s.PomodoroBreakMinutes, 1, 60);
                var now = DateTimeOffset.Now;
                var breakSession = s with
                {
                    StartedAt = now,
                    EndsAt = now.AddMinutes(breakMins),
                    PlannedMinutes = breakMins,
                    IsBreakPhase = true
                };
                Current = breakSession;
                ApplicationData.Current.LocalSettings.Values[SettingKey] = JsonSerializer.Serialize(breakSession);
                ShowToast($"Focus complete! {streak}-day streak", $"Break started for {breakMins}m — next focus session starts automatically.");
                SessionStateChanged?.Invoke();
                return;
            }

            SessionStateChanged?.Invoke();
            return;
        }

        // Break ended -> advance to next Pomodoro focus cycle automatically
        PlayBellChime();
        var workMins = Math.Clamp(s.PomodoroWorkMinutes, 1, 180);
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
                startedBySchedule: prev.StartedBySchedule);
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
        if (s.IsBreakPhase)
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

        if (s.Categories.Length > 0 || customDomains.Length > 0)
        {
            var domains = s.Categories.Length > 0
                ? await Lists.GetDomainsAsync(s.Categories)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            var customKeywords = new List<string>(customDomains.Length * 2);
            foreach (var d in customDomains)
            {
                domains.Add(d);
                customKeywords.Add(d);
                var dot = d.IndexOf('.');
                if (dot >= 3)
                    customKeywords.Add(d[..dot]);
            }

            if (HostsBlocker.IsAdministrator())
            {
                _hosts.Apply(domains);
                HostsBlockingActive = true;
            }
            else
            {
                HostsBlockingActive = false;
            }

            _browserGuard.Start(s.Categories, domains, s.Strict, customKeywords);
        }

        var blockSocial = s.Categories.Contains(Category.Social);
        if (blockSocial || s.BlockApps || customApps.Length > 0)
            _apps.Start(blockSocial, s.BlockApps, customApps);

        Current = s;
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
