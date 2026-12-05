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
    private DispatcherQueue? _uiDispatcher;
    private MainWindow? _window;
    private Views.FloatingWidgetWindow? _floatingWidget;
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
        _uiDispatcher = DispatcherQueue.GetForCurrentThread();
        var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
        var isStartupTask = activatedArgs.Kind == ExtendedActivationKind.StartupTask;

        // Enforce single instance so StartupTask and user launches share one tray/DB owner.
        var mainInstance = await AcquireOrRedirectSingleInstanceAsync(activatedArgs);
        if (mainInstance is null)
        {
            Exit();
            return;
        }
        mainInstance.Activated += OnAppActivated;

        try { AppNotificationManager.Default.Register(); } catch { }

        _services = new AppServices();
        try { await _services.Focus.ResumeAsync(); } catch { }

        _tray = new TrayIconService(
            _services.Tracker,
            _services.Focus,
            ShowMainWindow,
            () => SetFloatingWidgetVisible(!IsFloatingWidgetOpen),
            ExitApplication);

        if (_services.Settings.ShowFloatingWidget)
            SetFloatingWidgetVisible(true);

        _backgroundTimer = _uiDispatcher.CreateTimer();
        _backgroundTimer.Interval = TimeSpan.FromSeconds(1);
        _backgroundTimer.Tick += (_, _) => OnBackgroundTick();
        _backgroundTimer.Start();

        // When Windows launches FocusGuard via uap5:StartupTask, stay in the tray silently.
        if (!isStartupTask)
            ShowMainWindow();
    }

    private static async Task<AppInstance?> AcquireOrRedirectSingleInstanceAsync(AppActivationArguments activatedArgs)
    {
        const string instanceKey = "FocusGuardMain";
        var mainInstance = AppInstance.FindOrRegisterForKey(instanceKey);
        if (mainInstance.IsCurrent)
            return mainInstance;

        try
        {
            await mainInstance.RedirectActivationToAsync(activatedArgs);
        }
        catch
        {
            // Ignore cross-privilege redirection errors if another instance owns the key.
        }
        return null;
    }

    private void OnAppActivated(object? sender, AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.StartupTask)
            return;

        _uiDispatcher?.TryEnqueue(ShowMainWindow);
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

    public bool IsFloatingWidgetOpen => _floatingWidget is not null;

    public void SetFloatingWidgetVisible(bool visible)
    {
        if (_services is null) return;
        _services.Settings.ShowFloatingWidget = visible;

        if (visible)
        {
            if (_floatingWidget is null)
            {
                _floatingWidget = new Views.FloatingWidgetWindow(_services);
                _floatingWidget.Closed += (_, _) => _floatingWidget = null;
            }
            _floatingWidget.Activate();
        }
        else
        {
            var widget = _floatingWidget;
            _floatingWidget = null;
            widget?.Close();
        }
    }

    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        _backgroundTimer?.Stop();
        _services?.Tracker.Flush();
        _tray?.Dispose();
        _services?.Dispose();
        _floatingWidget?.Close();
        _window?.Close();
        Exit();
    }

    private void OnBackgroundTick()
    {
        if (_services is null) return;
        _services.Tracker.Tick();
        _services.Focus.Tick();
        _services.Breaks.Tick(
            _services.Tracker.IsCounting,
            _services.Tracker.CurrentIdleSeconds,
            _services.Focus.IsActive && _services.Focus.Current?.IsBreakPhase == true);

        if (++_tickCount % 5 == 0)
            _tray?.UpdateStatus();
    }
}
