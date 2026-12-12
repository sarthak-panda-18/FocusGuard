using System.Collections.ObjectModel;
using FocusGuard.Services;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace FocusGuard.ViewModels;

public sealed class StudyFieldChipItem : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isSelected;
    private bool _isEnabled = true;

    public StudyFieldChipItem(string fieldName, bool isSelected, Action onChanged)
    {
        FieldName = fieldName;
        _isSelected = isSelected;
        _onChanged = onChanged;
    }

    public string FieldName { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
                _onChanged();
        }
    }

    public bool IsEnabled
    {
        get => _isEnabled;
        set => SetProperty(ref _isEnabled, value);
    }
}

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
    private bool _studyYouTubeOnly;
    private string _studyTopicsText = string.Empty;
    private int _selectedStudySubjectIndex = -1;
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
    private string _secondaryButtonText = "Pause";
    private Microsoft.UI.Xaml.Visibility _secondaryButtonVisibility = Microsoft.UI.Xaml.Visibility.Collapsed;
    private string _messageText = string.Empty;
    private string _streakCountText = "0 days streak";
    private string _streakMetaText = "Best: 0d • 0 completed";
    private string _streakHintText = "Finish without stopping to earn today's streak";

    public ObservableCollection<StudyFieldChipItem> StudyFieldChips { get; } = [];

    public static IReadOnlyList<string> HourOptions { get; } =
        Enumerable.Range(0, 24).Select(h => $"{h:00}:00").ToArray();

    public static IReadOnlyList<string> StudyFieldOptions => StudyCatalog.AllFields;

    public FocusViewModel(AppServices services)
    {
        _services = services;
        _blockSocial = services.Settings.BlockSocialEnabled;
        _blockAdult = services.Settings.BlockAdultEnabled;
        _blockGambling = services.Settings.BlockGamblingEnabled;
        _blockApps = services.Settings.BlockAppsEnabled;
        _strictMode = services.Settings.StrictModeEnabled;
        _studyYouTubeOnly = services.Settings.StudyYouTubeEnabled;
        _studyTopicsText = services.Settings.StudyYouTubeTopics;

        var savedFields = services.Settings.GetStudyFieldList().ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var field in StudyCatalog.AllFields)
            StudyFieldChips.Add(new StudyFieldChipItem(field, savedFields.Contains(field), OnStudyFieldsSelectionChanged));
        _pomodoroEnabled = services.Settings.PomodoroEnabled;
        _pomodoroBreakText = services.Settings.PomodoroBreakMinutes.ToString();
        _selectedMinutes = _pomodoroEnabled
            ? services.Settings.PomodoroWorkMinutes
            : services.Settings.SelectedFocusMinutes;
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
        if (_services.Focus.IsActive && _services.Focus.Current is { } current)
            MessageText = BuildActiveSessionMessage(current);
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
                _services.Settings.SelectedFocusMinutes = clamped;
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

    public bool BlockSocial
    {
        get => _blockSocial;
        set
        {
            if (SetProperty(ref _blockSocial, value))
            {
                _services.Settings.BlockSocialEnabled = value;
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public bool BlockAdult
    {
        get => _blockAdult;
        set
        {
            if (SetProperty(ref _blockAdult, value))
            {
                _services.Settings.BlockAdultEnabled = value;
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public bool BlockGambling
    {
        get => _blockGambling;
        set
        {
            if (SetProperty(ref _blockGambling, value))
            {
                _services.Settings.BlockGamblingEnabled = value;
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public bool BlockApps
    {
        get => _blockApps;
        set
        {
            if (SetProperty(ref _blockApps, value))
            {
                _services.Settings.BlockAppsEnabled = value;
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public bool StrictMode
    {
        get => _strictMode;
        set
        {
            if (SetProperty(ref _strictMode, value))
            {
                _services.Settings.StrictModeEnabled = value;
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public bool StudyYouTubeOnly
    {
        get => _studyYouTubeOnly;
        set
        {
            if (SetProperty(ref _studyYouTubeOnly, value))
            {
                _services.Settings.StudyYouTubeEnabled = value;
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public string StudyTopicsText
    {
        get => _studyTopicsText;
        set
        {
            if (SetProperty(ref _studyTopicsText, value ?? string.Empty))
                _services.Settings.StudyYouTubeTopics = _studyTopicsText;
        }
    }

    public IReadOnlyList<string> CurrentFieldSubjects
    {
        get
        {
            var selected = StudyFieldChips.Where(c => c.IsSelected).Select(c => c.FieldName);
            return StudyCatalog.GetSubjectsForFields(selected);
        }
    }

    public string SelectedStudyFieldsHint
    {
        get
        {
            var count = StudyFieldChips.Count(c => c.IsSelected);
            var subjectCount = CurrentFieldSubjects.Count;
            return count == 0
                ? $"No field filter selected — showing all {subjectCount} subjects"
                : $"{count} field{(count == 1 ? "" : "s")} active • {subjectCount} subjects auto-allowed on YouTube";
        }
    }

    private void OnStudyFieldsSelectionChanged()
    {
        _services.Settings.StudyYouTubeFields = string.Join(", ",
            StudyFieldChips.Where(c => c.IsSelected).Select(c => c.FieldName));
        _selectedStudySubjectIndex = -1;
        OnPropertyChanged(nameof(CurrentFieldSubjects));
        OnPropertyChanged(nameof(SelectedStudySubjectIndex));
        OnPropertyChanged(nameof(SelectedStudyFieldsHint));
    }

    public void AddAllSelectedFieldSubjects()
    {
        var subjects = CurrentFieldSubjects;
        if (subjects.Count == 0) return;

        var existing = StudyTopicsText
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        foreach (var s in subjects)
        {
            if (!existing.Any(x => x.Equals(s, StringComparison.OrdinalIgnoreCase)))
                existing.Add(s);
        }
        StudyTopicsText = string.Join(", ", existing);
    }

    public int SelectedStudySubjectIndex
    {
        get => _selectedStudySubjectIndex;
        set
        {
            if (SetProperty(ref _selectedStudySubjectIndex, value) &&
                value >= 0 &&
                value < CurrentFieldSubjects.Count)
            {
                AddStudySubject(CurrentFieldSubjects[value]);
            }
        }
    }

    public void AddStudySubject(string subject)
    {
        if (string.IsNullOrWhiteSpace(subject)) return;
        var clean = subject.Trim();
        var existing = StudyTopicsText
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        if (!existing.Any(x => x.Equals(clean, StringComparison.OrdinalIgnoreCase)))
        {
            existing.Add(clean);
            StudyTopicsText = string.Join(", ", existing);
        }
    }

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
                if (!_isActive) MessageText = string.Empty;
            }
        }
    }

    public string CustomAppsText
    {
        get => _customAppsText;
        set
        {
            if (SetProperty(ref _customAppsText, value ?? string.Empty))
            {
                _services.Settings.CustomBlockedApps = _customAppsText;
                if (!_isActive) MessageText = string.Empty;
            }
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
    public bool CanClickPrimary => !_isBusy &&
        (!_isActive ||
         !(_services.Focus.Current?.Strict ?? false) ||
         (_services.Focus.Current?.IsEmergencyBreak ?? false));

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

    public Brush RingForegroundBrush
    {
        get
        {
            var dictKey = _services.Theme.IsDark ? "Dark" : "Light";
            var brushKey = !_isActive
                ? "AccentSolidBrush"
                : (_services.Focus.Current?.IsPaused == true || _services.Focus.Current?.IsEmergencyBreak == true)
                    ? "WarningBrush"
                    : "SuccessBrush";
            if (Application.Current.Resources.ThemeDictionaries.TryGetValue(dictKey, out var obj) &&
                obj is ResourceDictionary dict &&
                dict.TryGetValue(brushKey, out var val) &&
                val is Brush b)
            {
                return b;
            }
            return new SolidColorBrush(Colors.Transparent);
        }
    }

    public string StatusTitle { get => _statusTitle; private set => SetProperty(ref _statusTitle, value); }
    public string CountdownText { get => _countdownText; private set => SetProperty(ref _countdownText, value); }
    public string CountdownSubtext { get => _countdownSubtext; private set => SetProperty(ref _countdownSubtext, value); }
    public double ProgressPercent { get => _progressPercent; private set => SetProperty(ref _progressPercent, value); }
    public string PrimaryButtonText { get => _primaryButtonText; private set => SetProperty(ref _primaryButtonText, value); }
    public string SecondaryButtonText { get => _secondaryButtonText; private set => SetProperty(ref _secondaryButtonText, value); }
    public Microsoft.UI.Xaml.Visibility SecondaryButtonVisibility { get => _secondaryButtonVisibility; private set => SetProperty(ref _secondaryButtonVisibility, value); }
    public string MessageText { get => _messageText; private set => SetProperty(ref _messageText, value); }
    public string StreakCountText { get => _streakCountText; private set => SetProperty(ref _streakCountText, value); }
    public string StreakMetaText { get => _streakMetaText; private set => SetProperty(ref _streakMetaText, value); }
    public string StreakHintText { get => _streakHintText; private set => SetProperty(ref _streakHintText, value); }

    public void RefreshStreak()
    {
        try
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
        catch (Exception ex)
        {
            AppLogger.Warn("RefreshStreak failed.", ex);
        }
    }

    public void SelectPreset(int minutes) => SelectedMinutes = minutes;
    public void AdjustMinutes(int delta) => SelectedMinutes += delta;

    public void RefreshState()
    {
        var active = _services.Focus.IsActive;
        IsActive = active;

        if (active && _services.Focus.Current is { } session)
        {
            var left = session.IsPaused
                ? TimeSpan.FromSeconds(Math.Max(0, session.PausedRemainingSeconds))
                : session.EndsAt - DateTimeOffset.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;

            if (session.IsPaused)
            {
                StatusTitle = "Focus paused";
                CountdownSubtext = "Paused — blocks lifted";
                PrimaryButtonText = "Stop focus";
                SecondaryButtonText = "Resume";
                SecondaryButtonVisibility = Microsoft.UI.Xaml.Visibility.Visible;
            }
            else if (session.IsEmergencyBreak)
            {
                StatusTitle = "Emergency break (5m)";
                CountdownSubtext = $"Strict resumes at {session.EndsAt.LocalDateTime:t}";
                PrimaryButtonText = "Resume strict now";
                SecondaryButtonVisibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            }
            else if (session.IsBreakPhase)
            {
                StatusTitle = "Pomodoro break";
                CountdownSubtext = $"Focus resumes at {session.EndsAt.LocalDateTime:t}";
                PrimaryButtonText = session.Strict ? "Strict mode active" : "Stop focus";
                SecondaryButtonVisibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            }
            else
            {
                StatusTitle = session.Strict ? "Focus mode ON (Strict)" : "Focus mode ON";
                CountdownSubtext = session.IsPomodoro
                    ? $"Break at {session.EndsAt.LocalDateTime:t}"
                    : $"Ends at {session.EndsAt.LocalDateTime:t}";
                PrimaryButtonText = session.Strict ? "Strict mode active" : "Stop focus";
                SecondaryButtonText = session.Strict ? "Emergency break (5m)" : "Pause";
                SecondaryButtonVisibility = Microsoft.UI.Xaml.Visibility.Visible;
            }

            CountdownText = FormatTime(left);

            if (_sessionTotalSeconds < left.TotalSeconds)
                _sessionTotalSeconds = Math.Max(60, (int)Math.Ceiling(left.TotalSeconds));

            ProgressPercent = Math.Clamp(left.TotalSeconds * 100.0 / Math.Max(1, _sessionTotalSeconds), 0, 100);
        }
        else
        {
            StatusTitle = "Ready to focus";
            _sessionTotalSeconds = _selectedMinutes * 60;
            CountdownText = FormatTime(TimeSpan.FromMinutes(_selectedMinutes));
            CountdownSubtext = _pomodoroEnabled ? $"Work phase ({_pomodoroBreakText}m break next)" : "Session duration";
            ProgressPercent = 100;
            PrimaryButtonText = "Start focus";
            SecondaryButtonVisibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        }

        foreach (var chip in StudyFieldChips)
            chip.IsEnabled = CanEditSettings;
        OnPropertyChanged(nameof(CanClickPrimary));
        OnPropertyChanged(nameof(RingForegroundBrush));
    }

    public async Task ToggleFocusAsync()
    {
        MessageText = string.Empty;

        if (_services.Focus.IsActive && _services.Focus.Current is { } current)
        {
            if (current.IsEmergencyBreak)
            {
                IsBusy = true;
                try
                {
                    await _services.Focus.ResumeFromEmergencyAsync();
                    if (_services.Focus.Current is { } resumed)
                        MessageText = BuildActiveSessionMessage(resumed);
                }
                catch (Exception ex)
                {
                    MessageText = "Could not resume strict focus: " + ex.Message;
                    AppLogger.Warn("ResumeFromEmergencyAsync failed.", ex);
                }
                finally
                {
                    IsBusy = false;
                    RefreshState();
                }
                return;
            }

            if (current.Strict) return;
            _services.Focus.Stop();
            RefreshState();
            return;
        }

        var cats = new List<Category>();
        if (BlockSocial) cats.Add(Category.Social);
        if (BlockAdult) cats.Add(Category.Adult);
        if (BlockGambling) cats.Add(Category.Gambling);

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
                breakMinutes: _services.Settings.PomodoroBreakMinutes,
                studyYouTubeOnly: StudyYouTubeOnly);

            if (_services.Focus.Current is { } active)
                MessageText = BuildActiveSessionMessage(active);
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

    private string BuildActiveSessionMessage(Session session)
    {
        if (session.IsBreakPhase)
            return $"Pomodoro break active ({session.PlannedMinutes}m) — blockers paused until focus resumes.";

        var activeItems = new List<string>();
        if (session.Categories.Contains(Category.Social)) activeItems.Add("Social media");
        if (session.Categories.Contains(Category.Adult)) activeItems.Add("Safe & 18+ filter");
        if (session.Categories.Contains(Category.Gambling)) activeItems.Add("Gambling sites");
        if (session.BlockApps) activeItems.Add("Distracting apps");
        if (session.StudyYouTubeOnly) activeItems.Add("Study-only YouTube");
        if (_services.Settings.GetCustomDomainList().Length > 0) activeItems.Add("Custom websites");
        if (_services.Settings.GetCustomAppList().Length > 0) activeItems.Add("Custom apps");

        return activeItems.Count == 0
            ? "Focus timer running — no site or app blockers selected."
            : "Blocking active: " + string.Join(", ", activeItems) + ".";
    }

    public async Task SecondaryActionAsync()
    {
        if (!_services.Focus.IsActive || _services.Focus.Current is not { } current || current.IsBreakPhase)
            return;

        if (current.Strict)
        {
            if (!current.IsEmergencyBreak)
            {
                _services.Focus.StartEmergencyBreak();
                MessageText = "Emergency 5m break active — Strict Mode auto-resumes in 5 minutes.";
                RefreshState();
            }
            return;
        }

        if (current.IsPaused)
        {
            IsBusy = true;
            try
            {
                await _services.Focus.ResumePausedAsync();
                if (_services.Focus.Current is { } active)
                    MessageText = BuildActiveSessionMessage(active);
            }
            catch (Exception ex)
            {
                MessageText = "Could not resume session: " + ex.Message;
                AppLogger.Warn("ResumePausedAsync failed.", ex);
            }
            finally
            {
                IsBusy = false;
                RefreshState();
            }
        }
        else
        {
            _services.Focus.Pause();
            MessageText = "Session paused — blocks lifted until you click Resume.";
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
                ? "Updated Blocklists"
                : "Could not reach remote host lists; using built-in and cached lists.";
        }
        catch (Exception ex)
        {
            MessageText = "Could not update blocklists: " + ex.Message;
            AppLogger.Warn("RefreshBlocklistsAsync failed.", ex);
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
