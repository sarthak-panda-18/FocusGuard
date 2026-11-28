using FocusGuard.Services;
using Windows.ApplicationModel;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace FocusGuard.ViewModels;

public sealed class SettingsViewModel : ObservableObject
{
    private static readonly int[] IdleOptionsSeconds = [60, 180, 300, 600, 900];
    private static readonly int[] RetentionOptionsDays = [30, 60, 90, 180, 365];

    private readonly AppServices _services;
    private int _selectedThemeIndex;
    private bool _startWithWindows;
    private bool _canToggleStartup = true;
    private bool _minimizeToTray;
    private bool _muteIntroSound;
    private int _idleIndex;
    private int _retentionIndex;
    private string _startupStatusHint = string.Empty;
    private string _exportMessage = string.Empty;
    private string _historyStatusMessage = string.Empty;
    private bool _suppressStartupSync;

    public IReadOnlyList<string> ThemeOptions { get; } = ["System default", "Light", "Dark"];
    public IReadOnlyList<string> IdleOptions { get; } = ["1 minute", "3 minutes", "5 minutes", "10 minutes", "15 minutes"];
    public IReadOnlyList<string> RetentionOptions { get; } = ["30 days", "60 days", "90 days", "180 days", "365 days"];

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        SyncFromSettings();
        _services.Theme.ThemeChanged += _ => SyncThemeIndex();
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

    private void SyncFromSettings()
    {
        SyncThemeIndex();
        _minimizeToTray = _services.Settings.MinimizeToTrayOnClose;
        _muteIntroSound = _services.Settings.MuteIntroSound;

        var idle = _services.Settings.IdleTimeoutSeconds;
        _idleIndex = Array.IndexOf(IdleOptionsSeconds, idle);
        if (_idleIndex < 0) _idleIndex = 2; // 5m default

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
}
