using FocusGuard.Services;

namespace FocusGuard.ViewModels;

public sealed class FocusViewModel : ObservableObject
{
    private readonly AppServices _services;

    private int _selectedMinutes = 45;
    private int _sessionTotalSeconds = 45 * 60;
    private bool _blockSocial = true;
    private bool _blockAdult = true;
    private bool _blockGambling = true;
    private bool _blockApps = true;
    private bool _strictMode;
    private bool _pomodoroEnabled;
    private string _pomodoroBreakText = "5";
    private string _customDomainsText = string.Empty;
    private string _customAppsText = string.Empty;
    private bool _scheduleEnabled;
    private int _scheduleStartIndex = 9;
    private int _scheduleEndIndex = 17;
    private bool _scheduleWeekdaysOnly = true;
    private bool _isActive;
    private bool _isBusy;
    private string _statusTitle = "Ready to focus";
    private string _countdownText = "45:00";
    private string _countdownSubtext = "Session duration";
    private double _progressPercent = 100;
    private string _primaryButtonText = "Start focus";
    private string _messageText = string.Empty;
    private string _streakCountText = "0 days streak";
    private string _streakMetaText = "Best: 0d • 0 completed";
    private string _streakHintText = "Finish without stopping to earn today's streak";

    public static IReadOnlyList<string> HourOptions { get; } =
        Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToArray();

    public FocusViewModel(AppServices services)
    {
        _services = services;
        _pomodoroEnabled = services.Settings.PomodoroEnabled;
        _pomodoroBreakText = services.Settings.PomodoroBreakMinutes.ToString();
        _selectedMinutes = _pomodoroEnabled ? services.Settings.PomodoroWorkMinutes : 45;
        _sessionTotalSeconds = _selectedMinutes * 60;
        _countdownText = FormatTime(TimeSpan.FromMinutes(_selectedMinutes));
        _customDomainsText = services.Settings.CustomBlockedDomains;
        _customAppsText = services.Settings.CustomBlockedApps;
        _scheduleEnabled = services.Settings.ScheduleEnabled;
        _scheduleStartIndex = services.Settings.ScheduleStartHour;
        _scheduleEndIndex = services.Settings.ScheduleEndHour;
        _scheduleWeekdaysOnly = services.Settings.ScheduleWeekdaysOnly;

        RefreshState();
        RefreshStreak();
    }

    public string CustomMinutesText
    {
        get => _selectedMinutes.ToString();
        set
        {
            if (int.TryParse(value?.Trim(), out var mins) && mins >= 1)
                SelectedMinutes = mins;
            else
                OnPropertyChanged(nameof(CustomMinutesText));
        }
    }

    public int SliderMinutes
    {
        get => Math.Min(180, _selectedMinutes);
        set
        {
            // Ignore WinUI Slider clamping back to 180 when a custom duration > 180m is active.
            if (value == 180 && _selectedMinutes > 180)
                return;
            SelectedMinutes = value;
        }
    }

    public int SelectedMinutes
    {
        get => _selectedMinutes;
        set
        {
            var clamped = Math.Clamp(value, 1, 100_000);
            if (SetProperty(ref _selectedMinutes, clamped) && !_isActive)
            {
                _sessionTotalSeconds = clamped * 60;
                CountdownText = FormatTime(TimeSpan.FromMinutes(clamped));
                if (_pomodoroEnabled)
                    _services.Settings.PomodoroWorkMinutes = clamped;
                OnPropertyChanged(nameof(CustomMinutesText));
                OnPropertyChanged(nameof(SliderMinutes));
                OnPropertyChanged(nameof(IsPreset25));
                OnPropertyChanged(nameof(IsPreset45));
                OnPropertyChanged(nameof(IsPreset60));
                OnPropertyChanged(nameof(IsPreset90));
            }
        }
    }

    public bool IsPreset25 => _selectedMinutes == 25;
    public bool IsPreset45 => _selectedMinutes == 45;
    public bool IsPreset60 => _selectedMinutes == 60;
    public bool IsPreset90 => _selectedMinutes == 90;

    public bool BlockSocial { get => _blockSocial; set => SetProperty(ref _blockSocial, value); }
    public bool BlockAdult { get => _blockAdult; set => SetProperty(ref _blockAdult, value); }
    public bool BlockGambling { get => _blockGambling; set => SetProperty(ref _blockGambling, value); }
    public bool BlockApps { get => _blockApps; set => SetProperty(ref _blockApps, value); }
    public bool StrictMode { get => _strictMode; set => SetProperty(ref _strictMode, value); }

    public bool PomodoroEnabled
    {
        get => _pomodoroEnabled;
        set
        {
            if (SetProperty(ref _pomodoroEnabled, value))
            {
                _services.Settings.PomodoroEnabled = value;
                if (value && !_isActive)
                    SelectedMinutes = _services.Settings.PomodoroWorkMinutes;
            }
        }
    }

    public string PomodoroBreakText
    {
        get => _pomodoroBreakText;
        set
        {
            if (int.TryParse(value?.Trim(), out var mins) && mins >= 1)
            {
                var clamped = Math.Clamp(mins, 1, 1440);
                _services.Settings.PomodoroBreakMinutes = clamped;
                SetProperty(ref _pomodoroBreakText, clamped.ToString());
            }
            else
            {
                OnPropertyChanged(nameof(PomodoroBreakText));
            }
        }
    }

    public string CustomDomainsText
    {
        get => _customDomainsText;
        set
        {
            if (SetProperty(ref _customDomainsText, value ?? string.Empty))
            {
                _services.Settings.CustomBlockedDomains = _customDomainsText;
                _services.Focus.RefreshCustomSiteGuard();
            }
        }
    }

    public string CustomAppsText
    {
        get => _customAppsText;
        set
        {
            if (SetProperty(ref _customAppsText, value ?? string.Empty))
                _services.Settings.CustomBlockedApps = _customAppsText;
        }
    }

    public bool ScheduleEnabled
    {
        get => _scheduleEnabled;
        set
        {
            if (SetProperty(ref _scheduleEnabled, value))
                _services.Settings.ScheduleEnabled = value;
        }
    }

    public int ScheduleStartIndex
    {
        get => _scheduleStartIndex;
        set
        {
            if (value is >= 0 and <= 23 && SetProperty(ref _scheduleStartIndex, value))
                _services.Settings.ScheduleStartHour = value;
        }
    }

    public int ScheduleEndIndex
    {
        get => _scheduleEndIndex;
        set
        {
            if (value is >= 0 and <= 23 && SetProperty(ref _scheduleEndIndex, value))
                _services.Settings.ScheduleEndHour = value;
        }
    }

    public bool ScheduleWeekdaysOnly
    {
        get => _scheduleWeekdaysOnly;
        set
        {
            if (SetProperty(ref _scheduleWeekdaysOnly, value))
                _services.Settings.ScheduleWeekdaysOnly = value;
        }
    }

    public bool IsActive
    {
        get => _isActive;
        private set
        {
            if (SetProperty(ref _isActive, value))
                OnPropertyChanged(nameof(CanEditSettings));
        }
    }

    public bool CanEditSettings => !_isActive && !_isBusy;
    public bool CanClickPrimary => !_isBusy && (!_isActive || !(_services.Focus.Current?.Strict ?? false));

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(CanEditSettings));
                OnPropertyChanged(nameof(CanClickPrimary));
            }
        }
    }

    public string StatusTitle { get => _statusTitle; private set => SetProperty(ref _statusTitle, value); }
    public string CountdownText { get => _countdownText; private set => SetProperty(ref _countdownText, value); }
    public string CountdownSubtext { get => _countdownSubtext; private set => SetProperty(ref _countdownSubtext, value); }
    public double ProgressPercent { get => _progressPercent; private set => SetProperty(ref _progressPercent, value); }
    public string PrimaryButtonText { get => _primaryButtonText; private set => SetProperty(ref _primaryButtonText, value); }
    public string MessageText { get => _messageText; private set => SetProperty(ref _messageText, value); }
    public string StreakCountText { get => _streakCountText; private set => SetProperty(ref _streakCountText, value); }
    public string StreakMetaText { get => _streakMetaText; private set => SetProperty(ref _streakMetaText, value); }
    public string StreakHintText { get => _streakHintText; private set => SetProperty(ref _streakHintText, value); }

    public void RefreshStreak()
    {
        var stats = _services.Database.GetFocusStreakStats(DateOnly.FromDateTime(DateTime.Now));
        StreakCountText = $"{stats.CurrentStreak} day{(stats.CurrentStreak == 1 ? "" : "s")} streak";
        var freezeNote = stats.AvailableFreezes > 0 ? $" • {stats.AvailableFreezes} freeze" : string.Empty;
        StreakMetaText = $"Best: {stats.LongestStreak}d • {stats.TotalSessions} completed{freezeNote}";
        StreakHintText = stats.CompletedToday
            ? "Today's streak is locked in! Extra sessions add to total count."
            : stats.FreezeUsedYesterday
                ? "Streak Freeze protected yesterday — finish a session today!"
                : "Finish without stopping to earn today's streak (1 freeze / 7d).";
    }

    public void SelectPreset(int minutes) => SelectedMinutes = minutes;
    public void AdjustMinutes(int delta) => SelectedMinutes += delta;

    public void RefreshState()
    {
        var active = _services.Focus.IsActive;
        IsActive = active;

        if (active && _services.Focus.Current is { } session)
        {
            var left = session.EndsAt - DateTimeOffset.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;

            StatusTitle = session.IsBreakPhase
                ? "Pomodoro break"
                : session.Strict ? "Focus mode ON (Strict)" : "Focus mode ON";
            CountdownText = FormatTime(left);
            CountdownSubtext = session.IsBreakPhase
                ? $"Focus resumes at {session.EndsAt.LocalDateTime:t}"
                : session.IsPomodoro
                    ? $"Break at {session.EndsAt.LocalDateTime:t}"
                    : $"Ends at {session.EndsAt.LocalDateTime:t}";

            if (_sessionTotalSeconds < left.TotalSeconds)
                _sessionTotalSeconds = Math.Max(60, (int)Math.Ceiling(left.TotalSeconds));

            ProgressPercent = Math.Clamp(left.TotalSeconds * 100.0 / Math.Max(1, _sessionTotalSeconds), 0, 100);
            PrimaryButtonText = session.Strict ? "Strict mode active" : "Stop focus";
        }
        else
        {
            StatusTitle = "Ready to focus";
            _sessionTotalSeconds = _selectedMinutes * 60;
            CountdownText = FormatTime(TimeSpan.FromMinutes(_selectedMinutes));
            CountdownSubtext = _pomodoroEnabled ? $"Work phase ({_pomodoroBreakText}m break next)" : "Session duration";
            ProgressPercent = 100;
            PrimaryButtonText = "Start focus";
        }

        OnPropertyChanged(nameof(CanClickPrimary));
    }

    public async Task ToggleFocusAsync()
    {
        MessageText = string.Empty;

        if (_services.Focus.IsActive)
        {
            if (_services.Focus.Current!.Strict) return;
            _services.Focus.Stop();
            RefreshState();
            return;
        }

        var cats = new List<Category>();
        if (BlockSocial) cats.Add(Category.Social);
        if (BlockAdult) cats.Add(Category.Adult);
        if (BlockGambling) cats.Add(Category.Gambling);

        var hasCustom = _services.Settings.GetCustomDomainList().Length > 0 ||
                        _services.Settings.GetCustomAppList().Length > 0;

        if (cats.Count == 0 && !BlockApps && !hasCustom)
        {
            MessageText = "Select a block category, distracting apps, or custom website/app to start.";
            return;
        }

        IsBusy = true;
        try
        {
            _sessionTotalSeconds = _selectedMinutes * 60;
            await _services.Focus.StartAsync(
                _selectedMinutes,
                cats.ToArray(),
                BlockApps,
                StrictMode,
                isPomodoro: _pomodoroEnabled,
                breakMinutes: _services.Settings.PomodoroBreakMinutes);

            if ((cats.Count > 0 || _services.Settings.GetCustomDomainList().Length > 0) && !_services.Focus.HostsBlockingActive)
            {
                MessageText = "Focus session active — distracting websites and apps are blocked.";
            }
        }
        catch (Exception ex)
        {
            MessageText = "Could not start focus mode: " + ex.Message;
            _services.Focus.Stop();
        }
        finally
        {
            IsBusy = false;
            RefreshState();
        }
    }

    public async Task RefreshBlocklistsAsync()
    {
        IsBusy = true;
        MessageText = "Updating blocklists...";
        try
        {
            MessageText = await _services.Focus.Lists.RefreshAsync()
                ? "Blocklists updated from StevenBlack hosts."
                : "Could not download lists; using the built-in and previously saved lists.";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string FormatTime(TimeSpan span)
    {
        if (span.TotalHours >= 1)
            return $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
        return $"{(int)span.TotalMinutes:00}:{span.Seconds:00}";
    }
}
