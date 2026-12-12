using FocusGuard.Services;
using System.Reflection;
using System.Runtime.InteropServices;
using Windows.ApplicationModel;
using Windows.Services.Store;
using Windows.Storage.Pickers;
using Windows.System;
using WinRT.Interop;

namespace FocusGuard.ViewModels;

public sealed record ReleaseNoteItem(string Version, string Headline, IReadOnlyList<string> Highlights);

public sealed class SettingsViewModel : ObservableObject, IDisposable
{
    private const string StoreProductId = "9NT95FD2SQLJ";
    private static readonly int[] IdleOptionsSeconds = [0, 60, 180, 300, 600, 900];
    private static readonly int[] RetentionOptionsDays = [30, 60, 90, 180, 365];
    private static readonly int[] EyeBreakOptionsMinutes = [15, 20, 30, 45];
    private static readonly int[] HydrationOptionsMinutes = [30, 45, 60, 90];
    private static readonly int[] DailyGoalOptionsMinutes = [120, 180, 240, 360, 480];

    private readonly AppServices _services;
    private int _selectedThemeIndex;
    private string _userDisplayName = string.Empty;
    private bool _startWithWindows;
    private bool _canToggleStartup = true;
    private bool _minimizeToTray;
    private bool _muteIntroSound;
    private int _idleIndex;
    private int _retentionIndex;
    private bool _eyeBreakEnabled;
    private int _eyeBreakIntervalIndex;
    private bool _hydrationBreakEnabled;
    private int _hydrationBreakIntervalIndex;
    private int _dailyGoalIndex;
    private bool _showFloatingWidget;
    private string _startupStatusHint = string.Empty;
    private string _exportMessage = string.Empty;
    private string _historyStatusMessage = string.Empty;
    private string _updateStatusMessage = "Checks Microsoft Store for newer Focus-Guard releases.";
    private bool _isCheckingUpdates;
    private bool _suppressStartupSync;
    private bool _disposed;
    private readonly Action<bool> _themeChangedHandler;

    public IReadOnlyList<string> ThemeOptions { get; } = ["System default", "Light", "Dark"];
    public IReadOnlyList<string> IdleOptions { get; } = ["Never (always count)", "1 minute", "3 minutes", "5 minutes", "10 minutes", "15 minutes"];
    public IReadOnlyList<string> RetentionOptions { get; } = ["30 days", "60 days", "90 days", "180 days", "365 days"];
    public IReadOnlyList<string> EyeBreakOptions { get; } = ["15 minutes", "20 minutes", "30 minutes", "45 minutes"];
    public IReadOnlyList<string> HydrationOptions { get; } = ["30 minutes", "45 minutes", "60 minutes", "90 minutes"];
    public IReadOnlyList<string> DailyGoalOptions { get; } = ["2 hours", "3 hours", "4 hours", "6 hours", "8 hours"];
    public string CurrentVersionDisplay { get; }

    public static IReadOnlyList<ReleaseNoteItem> LatestReleaseNotes { get; } =
    [
        new ReleaseNoteItem(
            "v1.1.6",
            "Classic Ember UI, Top Navigation Dock, Custom Date Picker & Brand Crest",
            [
                "• Kept the warm Ember v1.1.5 Bento layout and top segmented pill navigation bar across Dashboard, Focus Mode, and Settings.",
                "• Added the custom Dashboard CalendarDatePicker, one-click Refresh and Restart app buttons, and per-app / per-site open counts.",
                "• Renamed browser new-tab fallback (and launch hosts like search.brave.com) to 'Browser Tab' with high-DPI PNG icons.",
                "• Finalized permanent FocusGuard shield crest across desktop taskbar, Store tiles, and splash screens."
            ]),
        new ReleaseNoteItem(
            "v1.1.5",
            "Multi-Field Study YouTube, Exact Website Totals, Low Background RAM & Stability Fix",
            [
                "• Multi-field Study-Only YouTube: select multiple academic fields together and add subjects across streams cleanly.",
                "• 1:1 Website vs Browser totals: strict committed-URL extraction across browsers plus fallback accounting ensures Top websites sums directly to Total browser usage.",
                "• Reduced background memory footprint (~80%+ RAM reduction when minimized to tray or launched silently) and hardened Windows boot lock-state recovery so startup tracking never stalls.",
                "• Eliminated silent background ReadyToRun/ILLink crashes, fixed cold-start & tray reopen freezes, and added automatic release & What's New update popups.",
                "• Added per-app and per-site open counts, full scrollable Top websites list (no cap), and Dashboard Refresh & Restart app controls."
            ]),
        new ReleaseNoteItem(
            "v1.1.3",
            "Instant Focus Start, Centered Preloader, Study YouTube & Background Sync",
            [
                "• Moved navigation to a clean top tab bar with instant launch and zero distracting startup/card animations.",
                "• Fixed background screen-time tracking to run continuously on a dedicated timer even when minimized to the tray.",
                "• Added Study-only YouTube filtering (allows lectures & courses, closes Shorts/entertainment tabs) and expanded local betting & safe-web filters.",
                "• Floating Mini Widget now displays active Focus countdown during Focus sessions, Hourly Activity shows AM/PM labels, and unchecked Distracting Apps no longer blocks Discord."
            ])
    ];

    public IReadOnlyList<ReleaseNoteItem> ReleaseNotes => LatestReleaseNotes;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        CurrentVersionDisplay = ResolveInstalledVersionDisplay();
        SyncFromSettings();
        _themeChangedHandler = _ => SyncThemeIndex();
        _services.Theme.ThemeChanged += _themeChangedHandler;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _services.Theme.ThemeChanged -= _themeChangedHandler;
    }

    public string UserDisplayName
    {
        get => _userDisplayName;
        set
        {
            var next = value ?? string.Empty;
            if (SetProperty(ref _userDisplayName, next))
            {
                _services.Settings.UserName = next;
                App.CurrentApp.MainWindowInstance?.RefreshGreeting();
            }
        }
    }

    public int SelectedThemeIndex
    {
        get => _selectedThemeIndex;
        set
        {
            if (SetProperty(ref _selectedThemeIndex, value))
            {
                var mode = value switch
                {
                    1 => AppThemeMode.Light,
                    2 => AppThemeMode.Dark,
                    _ => AppThemeMode.System
                };
                _services.Theme.SetTheme(mode);
            }
        }
    }

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set
        {
            if (SetProperty(ref _startWithWindows, value) && !_suppressStartupSync)
                _ = ApplyStartupAsync(value);
        }
    }

    public bool CanToggleStartup
    {
        get => _canToggleStartup;
        private set => SetProperty(ref _canToggleStartup, value);
    }

    public string StartupStatusHint
    {
        get => _startupStatusHint;
        private set => SetProperty(ref _startupStatusHint, value);
    }

    public bool MinimizeToTray
    {
        get => _minimizeToTray;
        set
        {
            if (SetProperty(ref _minimizeToTray, value))
                _services.Settings.MinimizeToTrayOnClose = value;
        }
    }

    public bool MuteIntroSound
    {
        get => _muteIntroSound;
        set
        {
            if (SetProperty(ref _muteIntroSound, value))
                _services.Settings.MuteIntroSound = value;
        }
    }

    public string HistoryStatusMessage
    {
        get => _historyStatusMessage;
        private set => SetProperty(ref _historyStatusMessage, value);
    }

    public void ClearAllHistory()
    {
        _services.Tracker.Flush();
        _services.Database.ClearAllHistory();
        HistoryStatusMessage = "Cleared all screen-time and Focus Streak history.";
    }

    public int IdleIndex
    {
        get => _idleIndex;
        set
        {
            if (value >= 0 && value < IdleOptionsSeconds.Length && SetProperty(ref _idleIndex, value))
                _services.Settings.IdleTimeoutSeconds = IdleOptionsSeconds[value];
        }
    }

    public int RetentionIndex
    {
        get => _retentionIndex;
        set
        {
            if (value >= 0 && value < RetentionOptionsDays.Length && SetProperty(ref _retentionIndex, value))
            {
                var days = RetentionOptionsDays[value];
                _services.Settings.RetentionDays = days;
                _services.Database.PruneOlderThan(days);
            }
        }
    }

    public string ExportMessage
    {
        get => _exportMessage;
        private set => SetProperty(ref _exportMessage, value);
    }

    public string DatabaseLocation => _services.Database.DatabasePath;

    public async Task LoadStartupAsync()
    {
        try
        {
            var state = await _services.Startup.GetStateAsync();
            SetStartupStateUi(state);
        }
        catch
        {
            CanToggleStartup = false;
            StartupStatusHint = "Startup task is only available when running as an MSIX package.";
        }
    }

    public async Task ExportCsvAsync(nint windowHandle)
    {
        try
        {
            _services.Tracker.Flush();
            var picker = new FileSavePicker
            {
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SuggestedFileName = $"FocusGuard-ScreenTime-{DateTime.Now:yyyy-MM-dd}"
            };
            picker.FileTypeChoices.Add("CSV file", [".csv"]);
            InitializeWithWindow.Initialize(picker, windowHandle);

            var file = await picker.PickSaveFileAsync();
            if (file is null) return;

            var today = DateOnly.FromDateTime(DateTime.Now);
            await _services.Database.ExportCsvAsync(today.AddDays(-_services.Settings.RetentionDays), today, file.Path);
            ExportMessage = $"Exported screen-time history to {file.Name}.";
        }
        catch (Exception ex)
        {
            ExportMessage = $"Could not export CSV: {ex.Message}";
            AppLogger.Warn("ExportCsvAsync failed.", ex);
        }
    }

    public bool ShowFloatingWidget
    {
        get => _showFloatingWidget;
        set
        {
            if (SetProperty(ref _showFloatingWidget, value))
                App.CurrentApp.SetFloatingWidgetVisible(value);
        }
    }

    public bool EyeBreakEnabled
    {
        get => _eyeBreakEnabled;
        set
        {
            if (SetProperty(ref _eyeBreakEnabled, value))
                _services.Settings.EyeBreakEnabled = value;
        }
    }

    public int EyeBreakIntervalIndex
    {
        get => _eyeBreakIntervalIndex;
        set
        {
            if (value >= 0 && value < EyeBreakOptionsMinutes.Length && SetProperty(ref _eyeBreakIntervalIndex, value))
                _services.Settings.EyeBreakIntervalMinutes = EyeBreakOptionsMinutes[value];
        }
    }

    public bool HydrationBreakEnabled
    {
        get => _hydrationBreakEnabled;
        set
        {
            if (SetProperty(ref _hydrationBreakEnabled, value))
                _services.Settings.HydrationBreakEnabled = value;
        }
    }

    public int HydrationBreakIntervalIndex
    {
        get => _hydrationBreakIntervalIndex;
        set
        {
            if (value >= 0 && value < HydrationOptionsMinutes.Length && SetProperty(ref _hydrationBreakIntervalIndex, value))
                _services.Settings.HydrationBreakIntervalMinutes = HydrationOptionsMinutes[value];
        }
    }

    public int DailyGoalIndex
    {
        get => _dailyGoalIndex;
        set
        {
            if (value >= 0 && value < DailyGoalOptionsMinutes.Length && SetProperty(ref _dailyGoalIndex, value))
                _services.Settings.DailyFocusGoalMinutes = DailyGoalOptionsMinutes[value];
        }
    }

    private void SyncFromSettings()
    {
        SyncThemeIndex();
        _userDisplayName = _services.Settings.UserName;
        _minimizeToTray = _services.Settings.MinimizeToTrayOnClose;
        _muteIntroSound = _services.Settings.MuteIntroSound;
        _showFloatingWidget = _services.Settings.ShowFloatingWidget;
        _eyeBreakEnabled = _services.Settings.EyeBreakEnabled;
        _hydrationBreakEnabled = _services.Settings.HydrationBreakEnabled;

        _eyeBreakIntervalIndex = Array.IndexOf(EyeBreakOptionsMinutes, _services.Settings.EyeBreakIntervalMinutes);
        if (_eyeBreakIntervalIndex < 0) _eyeBreakIntervalIndex = 1; // 20m

        _hydrationBreakIntervalIndex = Array.IndexOf(HydrationOptionsMinutes, _services.Settings.HydrationBreakIntervalMinutes);
        if (_hydrationBreakIntervalIndex < 0) _hydrationBreakIntervalIndex = 1; // 45m

        _dailyGoalIndex = Array.IndexOf(DailyGoalOptionsMinutes, _services.Settings.DailyFocusGoalMinutes);
        if (_dailyGoalIndex < 0) _dailyGoalIndex = 2; // 4h

        var idle = _services.Settings.IdleTimeoutSeconds;
        _idleIndex = Array.IndexOf(IdleOptionsSeconds, idle);
        if (_idleIndex < 0) _idleIndex = 0; // Always count default

        var ret = _services.Settings.RetentionDays;
        _retentionIndex = Array.IndexOf(RetentionOptionsDays, ret);
        if (_retentionIndex < 0) _retentionIndex = 2; // 90d default
    }

    private void SyncThemeIndex()
    {
        var idx = _services.Theme.CurrentMode switch
        {
            AppThemeMode.Light => 1,
            AppThemeMode.Dark => 2,
            _ => 0
        };
        SetProperty(ref _selectedThemeIndex, idx, nameof(SelectedThemeIndex));
    }

    private async Task ApplyStartupAsync(bool enable)
    {
        try
        {
            var state = await _services.Startup.SetEnabledAsync(enable);
            SetStartupStateUi(state);
        }
        catch (Exception ex)
        {
            StartupStatusHint = ex.Message;
        }
    }

    private void SetStartupStateUi(StartupTaskState state)
    {
        _suppressStartupSync = true;
        try
        {
            StartWithWindows = state is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;
            CanToggleStartup = state is not StartupTaskState.DisabledByPolicy and not StartupTaskState.EnabledByPolicy;
            StartupStatusHint = state switch
            {
                StartupTaskState.DisabledByUser => "Disabled in Windows Startup Apps settings; enable it there to allow sign-in launch.",
                StartupTaskState.DisabledByPolicy => "Disabled by organization policy.",
                StartupTaskState.EnabledByPolicy => "Enabled by organization policy.",
                StartupTaskState.Enabled => "FocusGuard will start silently in the system tray when you sign in.",
                _ => "Launch automatically in the tray when Windows starts."
            };
        }
        finally
        {
            _suppressStartupSync = false;
        }
    }

    public bool IsCheckingUpdates
    {
        get => _isCheckingUpdates;
        private set
        {
            if (SetProperty(ref _isCheckingUpdates, value))
                OnPropertyChanged(nameof(CanCheckUpdates));
        }
    }

    public bool CanCheckUpdates => !IsCheckingUpdates;

    public string UpdateStatusMessage
    {
        get => _updateStatusMessage;
        private set => SetProperty(ref _updateStatusMessage, value);
    }

    public async Task CheckForUpdatesAsync(nint windowHandle)
    {
        if (IsCheckingUpdates) return;

        IsCheckingUpdates = true;
        UpdateStatusMessage = "Checking Microsoft Store for updates...";
        try
        {
            var context = StoreContext.GetDefault();
            InitializeWithWindow.Initialize(context, windowHandle);

            var updates = await context.GetAppAndOptionalStorePackageUpdatesAsync();
            if (updates.Count == 0)
            {
                UpdateStatusMessage = $"You're up to date ({CurrentVersionDisplay}).";
                return;
            }

            UpdateStatusMessage = $"Downloading update ({updates.Count} package{(updates.Count == 1 ? string.Empty : "s")})...";
            var result = await context.RequestDownloadAndInstallStorePackageUpdatesAsync(updates);
            UpdateStatusMessage = result.OverallState switch
            {
                StorePackageUpdateState.Completed => "Update installed. Restart Focus-Guard to finish updating.",
                StorePackageUpdateState.Canceled => "Update download canceled.",
                _ => $"Update stopped ({result.OverallState}). Try updating directly from Microsoft Store."
            };
        }
        catch (COMException)
        {
            var fallbackRelease = await UpdateCheckService.CheckForNewReleaseAsync();
            if (fallbackRelease is not null)
                UpdateStatusMessage = $"Update v{fallbackRelease.Version} has been released! Click Open Store to update.";
            else
                UpdateStatusMessage = $"You're on the latest known version ({CurrentVersionDisplay}).";
        }
        catch (Exception ex)
        {
            UpdateStatusMessage = $"Could not check for updates: {ex.Message}";
        }
        finally
        {
            IsCheckingUpdates = false;
        }
    }

    public async Task OpenStoreListingAsync()
    {
        try
        {
            await Launcher.LaunchUriAsync(new Uri($"ms-windows-store://pdp/?ProductId={StoreProductId}"));
        }
        catch
        {
            UpdateStatusMessage = "Could not launch Microsoft Store on this device.";
        }
    }

    private static string ResolveInstalledVersionDisplay()
    {
        try
        {
            var v = Package.Current.Id.Version;
            return $"Focus-Guard v{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }
        catch
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "Focus-Guard v1.1.0.0" : $"Focus-Guard v{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }
    }
}
