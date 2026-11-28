using FocusGuard.Services;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;

namespace FocusGuard;

public partial class App : Application
{
    private AppServices? _services;
    private TrayIconService? _tray;
    private DispatcherQueueTimer? _backgroundTimer;
    private MainWindow? _window;
    private bool _isExiting;
    private int _tickCount;

    public static App CurrentApp => (App)Current;
    public AppServices Services => _services ?? throw new InvalidOperationException("Services not initialized.");
    public MainWindow? MainWindowInstance => _window;
    public bool IsExiting => _isExiting;

    public App()
    {
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        var isStartupTask = activatedArgs.Kind == ExtendedActivationKind.StartupTask;

        // Auto-elevate on interactive launch so hosts-file website blocking works immediately.
        if (!isStartupTask && ElevationService.TryRelaunchElevated())
        {
            Exit();
            return;
        }

        try { AppNotificationManager.Default.Register(); } catch { }

        _services = new AppServices();
        try { await _services.Focus.ResumeAsync(); } catch { }

        _tray = new TrayIconService(
            _services.Tracker,
            _services.Focus,
            ShowMainWindow,
            ExitApplication);

        _backgroundTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _backgroundTimer.Interval = TimeSpan.FromSeconds(1);
        _backgroundTimer.Tick += (_, _) => OnBackgroundTick();
        _backgroundTimer.Start();

        // When Windows launches FocusGuard via uap5:StartupTask, stay in the tray silently.
        if (!isStartupTask)
            ShowMainWindow();
    }

    public void ShowMainWindow()
    {
        if (_window is null)
        {
            _window = new MainWindow(Services);
            _window.AppWindow.Closing += (_, closingArgs) =>
            {
                if (!_isExiting && Services.Settings.MinimizeToTrayOnClose)
                {
                    closingArgs.Cancel = true;
                    Services.Tracker.Flush();
                    _window.Hide(enableEfficiencyMode: false);
                }
            };
        }

        _window.Show(disableEfficiencyMode: true);
        _window.Activate();
    }

    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        _backgroundTimer?.Stop();
        _services?.Tracker.Flush();
        _tray?.Dispose();
        _services?.Dispose();
        _window?.Close();
        Exit();
    }

    private void OnBackgroundTick()
    {
        if (_services is null) return;
        _services.Tracker.Tick();
        _services.Focus.Tick();

        if (++_tickCount % 5 == 0)
            _tray?.UpdateStatus();
    }
}
