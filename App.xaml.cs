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
    private Timer? _backgroundTimer;
    private DispatcherQueue? _uiDispatcher;
    private MainWindow? _window;
    private Views.FloatingWidgetWindow? _floatingWidget;
    private bool _isExiting;
    private int _tickCount;
    private int _bgTickBusy;

    public static App CurrentApp => (App)Current;
    public AppServices Services => _services ?? throw new InvalidOperationException("Services not initialized.");
    public MainWindow? MainWindowInstance => _window;
    public bool IsExiting => _isExiting;

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) => e.Handled = true;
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

        if (!isStartupTask && !_services.Settings.HasInitializedStartup)
        {
            _services.Settings.HasInitializedStartup = true;
            try { await _services.Startup.SetEnabledAsync(true); } catch { }
        }

        // Threading timer keeps screen-time & Focus tracking active 100% independently of UI window state.
        _backgroundTimer = new Timer(_ => OnBackgroundTick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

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
            _window.Closed += (_, _) => _window = null;
        }
        else
        {
            Services.Tracker.Flush();
        }

        _window.Show(disableEfficiencyMode: true);
        _window.Activate();
        _window.EnsureMaximized();
        _uiDispatcher?.TryEnqueue(() => _window?.EnsureMaximized());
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

        _backgroundTimer?.Dispose();
        _backgroundTimer = null;
        _services?.Tracker.Flush();
        _tray?.Dispose();
        _services?.Dispose();
        _floatingWidget?.Close();
        _window?.Close();
        Exit();
    }

    private void OnBackgroundTick()
    {
        if (_services is null || _isExiting) return;
        if (Interlocked.Exchange(ref _bgTickBusy, 1) == 1) return;

        try
        {
            _services.Tracker.Tick();
            _services.Focus.Tick();
            _services.Breaks.Tick(
                _services.Tracker.IsCounting,
                _services.Tracker.CurrentIdleSeconds,
                _services.Focus.IsActive && _services.Focus.Current?.IsBreakPhase == true);

            if (++_tickCount % 5 == 0)
                _uiDispatcher?.TryEnqueue(() => _tray?.UpdateStatus());
        }
        finally
        {
            Interlocked.Exchange(ref _bgTickBusy, 0);
        }
    }
}
