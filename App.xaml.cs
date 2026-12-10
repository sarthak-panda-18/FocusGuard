using System.Runtime.InteropServices;
using System.Security.Principal;
using FocusGuard.Services;
using FocusGuard.ViewModels;
using H.NotifyIcon;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Windows.Services.Store;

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
    private int _updateCheckStarted;
    private string? _pendingStartupNotice;
    private readonly SemaphoreSlim _dialogGate = new(1, 1);

    public static App CurrentApp => (App)Current;
    public AppServices Services => _services ?? throw new InvalidOperationException("Services not initialized.");
    public MainWindow? MainWindowInstance => _window;
    public bool IsExiting => _isExiting;

    public App()
    {
        InitializeComponent();

        UnhandledException += OnWinUiUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            AppLogger.Error("AppDomain unhandled exception.", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLogger.Warn("Unobserved task exception.", e.Exception);
            e.SetObserved();
        };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => _services?.Tracker.Flush();
    }

    private void OnWinUiUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        AppLogger.Error($"UI unhandled exception: {e.Message}", e.Exception);

        // Only mark known recoverable framework glitches as handled after the main window is up.
        if (_window is not null && e.Exception is OperationCanceledException or COMException)
        {
            e.Handled = true;
            return;
        }

        e.Handled = false;
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        try
        {
            _uiDispatcher = DispatcherQueue.GetForCurrentThread();
            var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
            var isStartupTask = activatedArgs.Kind == ExtendedActivationKind.StartupTask;
            var isSilentLaunch = isStartupTask || Environment.GetCommandLineArgs().Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));

            // Enforce single instance so StartupTask and user launches share one tray/DB owner.
            var mainInstance = await AcquireOrRedirectSingleInstanceAsync(activatedArgs);
            if (mainInstance is null)
            {
                Exit();
                return;
            }
            mainInstance.Activated += OnAppActivated;

            try
            {
                AppNotificationManager.Default.Register();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("AppNotificationManager registration failed.", ex);
            }

            _services = new AppServices();

            // Start tracking & Focus watchdog immediately so screen-time is never delayed or blocked by tray/UI setup.
            AppLogger.Info($"OnLaunched initialized (silent={isSilentLaunch}, kind={activatedArgs.Kind}). Starting 1s background tracker.");
            _backgroundTimer = new Timer(_ => OnBackgroundTick(), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

            try
            {
                await _services.Focus.ResumeAsync();
            }
            catch (Exception ex)
            {
                AppLogger.Error("Failed to resume previous Focus session.", ex);
                _pendingStartupNotice =
                    "Focus-Guard could not restore your previous Focus Mode session after restart. " +
                    "Check Settings or start a new session manually.";
            }

            try
            {
                _tray = new TrayIconService(
                    _services.Tracker,
                    _services.Focus,
                    ShowMainWindow,
                    () => SetFloatingWidgetVisible(!IsFloatingWidgetOpen),
                    ExitApplication);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("TrayIconService initialization failed; tracking continues.", ex);
            }

            if (_services.Settings.ShowFloatingWidget)
                SetFloatingWidgetVisible(true);

            // Auto-enable sign-in tray startup for new Store installs unless disabled by user or policy.
            if (!_services.Settings.HasInitializedStartup)
            {
                _services.Settings.HasInitializedStartup = true;
                try
                {
                    var state = await _services.Startup.GetStateAsync();
                    if (state == Windows.ApplicationModel.StartupTaskState.Disabled)
                        await _services.Startup.SetEnabledAsync(true);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Could not auto-enable Windows StartupTask.", ex);
                }
            }

            // When Windows launches FocusGuard via uap5:StartupTask (or --tray), stay in the tray silently.
            if (!isSilentLaunch)
                ShowMainWindow();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Fatal startup failure in OnLaunched.", ex);
            ShowNativeAlert(
                "Focus-Guard failed to start",
                $"Focus-Guard ran into an unexpected startup error and needs to close.\n\n{ex.Message}\n\nLog: {AppLogger.LogFilePath}");
            CleanupAndExit();
        }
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
        catch (Exception ex)
        {
            AppLogger.Warn("Single-instance activation redirect failed (possible elevation mismatch).", ex);
            if (IsRunningAsAdministrator())
            {
                ShowNativeAlert(
                    "Focus-Guard Already Running",
                    "Focus-Guard is already running in standard mode in the system tray.\n\n" +
                    "Right-click the Focus-Guard tray icon and select Exit before launching as Administrator.");
            }
        }
        return null;
    }

    private static bool IsRunningAsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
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
            _window.IntroFinished += () => _ = ShowStartupAndUpdateDialogsAsync();
            _window.AppWindow.Closing += (appWin, closingArgs) =>
            {
                if (!_isExiting && Services.Settings.MinimizeToTrayOnClose)
                {
                    closingArgs.Cancel = true;
                    _window.Hide(enableEfficiencyMode: false);
                    _ = Task.Run(() => Services.Tracker.Flush());
                }
            };
            _window.Closed += (_, _) => _window = null;
        }
        else
        {
            _ = Task.Run(() => Services.Tracker.Flush());
        }

        _window.Show(disableEfficiencyMode: true);
        _window.Activate();
        _window.EnsureMaximized();
        _uiDispatcher?.TryEnqueue(() =>
        {
            _window?.EnsureMaximized();
            if (_window?.IsIntroCompleted == true)
                _ = ShowStartupAndUpdateDialogsAsync();
        });
    }

    private async Task ShowStartupAndUpdateDialogsAsync()
    {
        if (_services is null || _window is null || !_window.IsIntroCompleted)
            return;

        if (!await _dialogGate.WaitAsync(0))
            return;

        try
        {
            if (_window.Content?.XamlRoot is not { } xamlRoot || !_window.AppWindow.IsVisible)
                return;

            if (_pendingStartupNotice is { } notice)
            {
                _pendingStartupNotice = null;
                try
                {
                    var dlg = new ContentDialog
                    {
                        Title = "Session restore issue",
                        Content = notice,
                        CloseButtonText = "OK",
                        XamlRoot = xamlRoot
                    };
                    await dlg.ShowAsync();
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Could not show startup notice dialog.", ex);
                }
            }

            // Show post-update changelog popup once after an update is installed.
            var currentVer = UpdateCheckService.GetInstalledVersionString();
            if (!string.Equals(Services.Settings.LastSeenAppVersion, currentVer, StringComparison.OrdinalIgnoreCase))
            {
                Services.Settings.LastSeenAppVersion = currentVer;
                var latestNote = SettingsViewModel.LatestReleaseNotes.FirstOrDefault();
                if (latestNote is not null && _window?.Content?.XamlRoot is { } updatedRoot && _window.AppWindow.IsVisible)
                {
                    try
                    {
                        var body = $"{latestNote.Headline}\n\n" + string.Join("\n", latestNote.Highlights);
                        var updatedDlg = new ContentDialog
                        {
                            Title = $"Focus-Guard Updated to {latestNote.Version}",
                            Content = new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap },
                            PrimaryButtonText = "Got it",
                            DefaultButton = ContentDialogButton.Primary,
                            XamlRoot = updatedRoot
                        };
                        await updatedDlg.ShowAsync();
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Warn("Could not show post-update changelog popup.", ex);
                    }
                }
            }
        }
        finally
        {
            _dialogGate.Release();
        }

        // Check once per session in the background if Microsoft Store / remote manifest has a newer release.
        if (Interlocked.Exchange(ref _updateCheckStarted, 1) == 0)
            _ = CheckAndPromptNewReleaseAsync();
    }

    private async Task CheckAndPromptNewReleaseAsync()
    {
        try
        {
            var release = await UpdateCheckService.CheckForNewReleaseAsync().ConfigureAwait(false);
            if (release is null || _isExiting)
                return;

            if (string.Equals(Services.Settings.DismissedUpdateVersion, release.Version, StringComparison.OrdinalIgnoreCase))
                return;

            _uiDispatcher?.TryEnqueue(async () =>
            {
                if (_window is null || !_window.IsIntroCompleted || !_window.AppWindow.IsVisible || _isExiting)
                    return;

                await _dialogGate.WaitAsync();
                try
                {
                    if (_window?.Content?.XamlRoot is not { } xamlRoot || !_window.AppWindow.IsVisible)
                        return;

                    var details = release.Highlights.Count > 0
                        ? $"{release.Headline}\n\n" + string.Join("\n", release.Highlights.Select(h => h.StartsWith("•") ? h : $"• {h}"))
                        : release.Headline;

                    var updateDlg = new ContentDialog
                    {
                        Title = release.Version == "store-update"
                            ? "New Focus-Guard Update Released"
                            : $"Update Released: Focus-Guard v{release.Version}",
                        Content = new TextBlock { Text = details, TextWrapping = TextWrapping.Wrap },
                        PrimaryButtonText = "Update Now",
                        CloseButtonText = "Later",
                        DefaultButton = ContentDialogButton.Primary,
                        XamlRoot = xamlRoot
                    };

                    var choice = await updateDlg.ShowAsync();
                    if (choice == ContentDialogResult.Primary)
                    {
                        await ApplyOrOpenStoreUpdateAsync(release);
                    }
                    else
                    {
                        Services.Settings.DismissedUpdateVersion = release.Version;
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Could not show new update available dialog.", ex);
                }
                finally
                {
                    _dialogGate.Release();
                }
            });
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Background update check failed.", ex);
        }
    }

    private async Task ApplyOrOpenStoreUpdateAsync(AvailableReleaseInfo release)
    {
        try
        {
            if (release.StoreUpdates is { Count: > 0 } && _window is not null)
            {
                var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
                var context = StoreContext.GetDefault();
                WinRT.Interop.InitializeWithWindow.Initialize(context, hwnd);
                await context.RequestDownloadAndInstallStorePackageUpdatesAsync(release.StoreUpdates);
                return;
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Inline Store update install fell back to Microsoft Store URI.", ex);
        }

        try
        {
            await Windows.System.Launcher.LaunchUriAsync(new Uri($"ms-windows-store://pdp/?ProductId={UpdateCheckService.StoreProductId}"));
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Failed to open Microsoft Store PDP.", ex);
        }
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
        CleanupAndExit();
    }

    private void CleanupAndExit()
    {
        var timer = _backgroundTimer;
        _backgroundTimer = null;
        if (timer is not null)
        {
            using var drained = new ManualResetEvent(false);
            if (timer.Dispose(drained))
                drained.WaitOne(TimeSpan.FromSeconds(3));
        }

        try { _services?.Tracker.Flush(); } catch (Exception ex) { AppLogger.Warn("Flush failed during shutdown.", ex); }
        try { _tray?.Dispose(); } catch (Exception ex) { AppLogger.Warn("Tray dispose failed during shutdown.", ex); }
        try { _services?.Dispose(); } catch (Exception ex) { AppLogger.Warn("Services dispose failed during shutdown.", ex); }
        try { _floatingWidget?.Close(); } catch { }
        try { _window?.Close(); } catch { }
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

            var tick = Interlocked.Increment(ref _tickCount);
            if (tick == 1 || tick == 10)
            {
                var todayTotal = _services.Tracker.GetTotalSeconds(DateOnly.FromDateTime(DateTime.Now));
                AppLogger.Info($"Background tick #{tick}: counting={_services.Tracker.IsCounting}, idle={_services.Tracker.CurrentIdleSeconds:F1}s, todayTotal={todayTotal}s");
            }

            if (tick % 5 == 0)
                _uiDispatcher?.TryEnqueue(() => _tray?.UpdateStatus());
        }
        catch (Exception ex)
        {
            AppLogger.Error("Unhandled exception in OnBackgroundTick.", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _bgTickBusy, 0);
        }
    }

    private static void ShowNativeAlert(string title, string message)
    {
        try
        {
            MessageBoxW(IntPtr.Zero, message, title, 0x00000010 | 0x00010000);
        }
        catch
        {
            // Alert fallback should never throw.
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
