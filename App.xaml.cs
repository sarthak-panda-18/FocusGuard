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
    private AppInstance? _singleInstance;
    private Views.FloatingWidgetWindow? _floatingWidget;
    private bool _isExiting;
    private int _tickCount;
    private int _bgTickBusy;
    private int _trimBusy;
    private int _updateCheckStarted;
    private bool _wasExistingInstall;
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
            _singleInstance = mainInstance;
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

            // Record whether this install already existed before this launch (to show "Updated" only after upgrades).
            _wasExistingInstall = _services.Settings.HasInitializedStartup ||
                                  !string.IsNullOrEmpty(_services.Settings.LastSeenAppVersion);

            // Auto-enable sign-in tray startup for new Store installs unless disabled by user or policy.
            if (!_services.Settings.HasInitializedStartup)
            {
                try
                {
                    var state = await _services.Startup.GetStateAsync();
                    if (state == Windows.ApplicationModel.StartupTaskState.Disabled)
                        state = await _services.Startup.SetEnabledAsync(true);

                    AppLogger.Info($"StartupTask auto-check state={state}.");
                    if (state is Windows.ApplicationModel.StartupTaskState.Enabled
                        or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy
                        or Windows.ApplicationModel.StartupTaskState.DisabledByUser
                        or Windows.ApplicationModel.StartupTaskState.DisabledByPolicy)
                    {
                        _services.Settings.HasInitializedStartup = true;
                    }
                }
                catch (Exception ex)
                {
                    AppLogger.Warn("Could not auto-enable Windows StartupTask; will retry next launch.", ex);
                }
            }

            // When Windows launches FocusGuard via uap5:StartupTask (or --tray), stay in the tray silently and trim RAM.
            if (!isSilentLaunch)
                ShowMainWindow();
            else
                _ = TrimBackgroundMemoryAsync(delayMs: 3000);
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
            _window.IntroFinished += () =>
            {
                _ = ShowStartupAndUpdateDialogsAsync();
                _ = Task.Run(async () =>
                {
                    await Task.Delay(1200).ConfigureAwait(false);
                    if (!_isExiting)
                        TrimIdleMemoryNow(fullGc: false);
                });
            };
            _window.AppWindow.Closing += (appWin, closingArgs) =>
            {
                if (!_isExiting && Services.Settings.MinimizeToTrayOnClose)
                {
                    closingArgs.Cancel = true;
                    _window.PrepareForTrayHide();
                    _window.Hide(enableEfficiencyMode: false);
                    _ = Task.Run(() => Services.Tracker.Flush());
                    _ = TrimBackgroundMemoryAsync(delayMs: 450, secondPassDelayMs: 2200);
                }
            };
            _window.Closed += (_, _) => _window = null;
        }
        else
        {
            _window.RestoreContentIfCleared();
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
                // Yield one brief beat after IntroOverlay collapses so initial page layout finishes cleanly.
                await Task.Delay(120);
                if (_isExiting || _window is null || !_window.IsAppWindowVisible || _window.Content?.XamlRoot is not { } xamlRoot)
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

                // Show post-update changelog popup only after an update completes on an existing install (zero username prompt).
                var currentVer = UpdateCheckService.GetInstalledVersionString();
                var lastSeen = Services.Settings.LastSeenAppVersion;
                var isUpgrade = _wasExistingInstall && !string.Equals(lastSeen, currentVer, StringComparison.OrdinalIgnoreCase);

                if (!string.Equals(lastSeen, currentVer, StringComparison.OrdinalIgnoreCase))
                    Services.Settings.LastSeenAppVersion = currentVer;

                if (isUpgrade)
                {
                    var latestNote = SettingsViewModel.LatestReleaseNotes.FirstOrDefault();
                    if (latestNote is not null && !_isExiting && _window is not null &&
                        _window.IsAppWindowVisible && _window.Content?.XamlRoot is { } updatedRoot)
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

        public async Task<ContentDialogResult?> ShowContentDialogSafeAsync(ContentDialog dialog)
        {
            if (_isExiting) return null;

            await _dialogGate.WaitAsync();
            try
            {
                if (_isExiting || _window is null || !_window.IsAppWindowVisible)
                    return null;

                dialog.XamlRoot ??= _window.Content?.XamlRoot;
                if (dialog.XamlRoot is null)
                    return null;

                return await dialog.ShowAsync();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("ContentDialog display skipped or interrupted.", ex);
                return null;
            }
            finally
            {
                _dialogGate.Release();
            }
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
                if (_window is null || !_window.IsIntroCompleted || !_window.IsAppWindowVisible || _isExiting)
                    return;

                await _dialogGate.WaitAsync();
                try
                {
                    if (_isExiting || _window is null || !_window.IsAppWindowVisible || _window.Content?.XamlRoot is not { } xamlRoot)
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
        if (_services is null || _isExiting) return;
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
            try { widget?.Close(); } catch { }
        }
    }

    public void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;
        CleanupAndExit();
    }

    public void RestartApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        var timer = _backgroundTimer;
        _backgroundTimer = null;
        try { timer?.Dispose(); } catch { }

        try { _services?.Tracker.Flush(); } catch { }
        try { _tray?.Dispose(); } catch { }
        try { _services?.Dispose(); } catch { }
        try { _floatingWidget?.Close(); } catch { }
        try { _singleInstance?.UnregisterKey(); } catch { }

        var restartResult = AppInstance.Restart(string.Empty);
        if (restartResult != global::Windows.ApplicationModel.Core.AppRestartFailureReason.RestartPending)
        {
            try
            {
                var exe = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(exe))
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true });
            }
            catch { }
            try { _window?.Close(); } catch { }
            Exit();
        }
    }

    private void CleanupAndExit()
    {
        var timer = _backgroundTimer;
        _backgroundTimer = null;
        try { timer?.Dispose(); } catch { }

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

            // Periodically trim standby/SQLite pages when minimized or silent in the tray so RAM stays low over long sessions.
            if (tick % 30 == 0 && (_window is null || !_window.IsAppWindowVisible))
            {
                var fullCollect = tick % 120 == 0;
                _ = Task.Run(() => TrimIdleMemoryNow(fullCollect));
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

    private async Task TrimBackgroundMemoryAsync(int delayMs, int secondPassDelayMs = 0)
    {
        try
        {
            await Task.Delay(delayMs).ConfigureAwait(false);
            TrimIdleMemoryNow(fullGc: true);

            if (secondPassDelayMs > 0 && !_isExiting && (_window is null || !_window.IsAppWindowVisible))
            {
                await Task.Delay(secondPassDelayMs).ConfigureAwait(false);
                if (!_isExiting && (_window is null || !_window.IsAppWindowVisible))
                    TrimIdleMemoryNow(fullGc: true);
            }
        }
        catch
        {
            // Memory trimming is best-effort.
        }
    }

    private void TrimIdleMemoryNow(bool fullGc)
    {
        if (Interlocked.CompareExchange(ref _trimBusy, 1, 0) != 0)
            return;
        try
        {
            if (fullGc)
            {
                _services?.Database.TrimMemory();
                System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                GC.WaitForPendingFinalizers();
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                CoFreeUnusedLibraries();
            }
            else
            {
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, blocking: false);
            }
            SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
        }
        catch
        {
            // Memory trimming is best-effort.
        }
        finally
        {
            Interlocked.Exchange(ref _trimBusy, 0);
        }
    }

    [DllImport("ole32.dll")]
    private static extern void CoFreeUnusedLibraries();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);
}
