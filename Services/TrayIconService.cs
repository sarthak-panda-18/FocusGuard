using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;

namespace FocusGuard.Services;

/// <summary>
/// Manages the persistent Windows system-tray icon (H.NotifyIcon.WinUI) with Open,
/// Toggle Widget, and Exit actions so FocusGuard runs continuously in the background.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly TaskbarIcon _trayIcon;
    private readonly MenuFlyoutItem _widgetItem;
    private readonly ScreenTimeTracker _tracker;
    private readonly FocusController _focus;
    private readonly Action _openWindow;
    private readonly Action _toggleWidget;
    private readonly Action _exitApp;
    private System.Drawing.Icon? _icon;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _retryTimer;
    private int _createAttempts;
    private bool _created;
    private bool _disposed;

    public TrayIconService(
        ScreenTimeTracker tracker,
        FocusController focus,
        Action openWindow,
        Action toggleWidget,
        Action exitApp)
    {
        _tracker = tracker;
        _focus = focus;
        _openWindow = openWindow;
        _toggleWidget = toggleWidget;
        _exitApp = exitApp;

        var openItem = new MenuFlyoutItem
        {
            Text = "Open Focus-Guard",
            Command = new RelayCommand(_openWindow),
        };

        _widgetItem = new MenuFlyoutItem
        {
            Text = "Toggle floating widget",
            Command = new RelayCommand(_toggleWidget),
        };

        var exitItem = new MenuFlyoutItem
        {
            Text = "Quit FocusGuard",
            Command = new RelayCommand(_exitApp),
        };

        var flyout = new MenuFlyout();
        flyout.Items.Add(openItem);
        flyout.Items.Add(_widgetItem);
        flyout.Items.Add(new MenuFlyoutSeparator());
        flyout.Items.Add(exitItem);

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "TrayIcon.ico");
        if (File.Exists(iconPath))
            _icon = new System.Drawing.Icon(iconPath);

        _trayIcon = new TaskbarIcon
        {
            ToolTipText = "FocusGuard — Tracking active",
            ContextFlyout = flyout,
            ContextMenuMode = ContextMenuMode.PopupMenu,
            MenuActivation = PopupActivationMode.RightClick,
            NoLeftClickDelay = true,
            LeftClickCommand = new RelayCommand(_openWindow),
            DoubleClickCommand = new RelayCommand(_openWindow),
        };

        if (_icon is not null)
            _trayIcon.Icon = _icon;

        TryCreateIconWithRetry();
    }

    private void TryCreateIconWithRetry()
    {
        if (_disposed || _created) return;

        try
        {
            _trayIcon.ForceCreate(enablesEfficiencyMode: false);
            _created = true;
            if (_createAttempts > 0)
                AppLogger.Info($"TrayIcon created cleanly on retry #{_createAttempts}.");
            _retryTimer?.Stop();
            _retryTimer = null;
            UpdateStatus();
        }
        catch (Exception ex)
        {
            if (_createAttempts == 0)
                AppLogger.Warn("TrayIcon creation deferred (Explorer taskbar may still be starting).", ex);

            if (++_createAttempts >= 15)
                return;

            if (_retryTimer is null && Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread() is { } dq)
            {
                _retryTimer = dq.CreateTimer();
                _retryTimer.Interval = TimeSpan.FromSeconds(2);
                _retryTimer.Tick += (_, _) => TryCreateIconWithRetry();
                _retryTimer.Start();
            }
        }
    }

    public void UpdateStatus()
    {
        if (_disposed || !_created) return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var total = ScreenTimeDatabase.FormatDuration(_tracker.GetTotalSeconds(today));
        var state = _focus.IsActive
            ? (_focus.Current?.IsPaused == true
                ? "Paused"
                : _focus.Current?.IsEmergencyBreak == true
                    ? "Emergency 5m"
                    : "Focus ON")
            : "Tracking";
        _trayIcon.ToolTipText = $"FocusGuard ({state}) — Today: {total}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _retryTimer?.Stop();
        _retryTimer = null;
        if (_created)
        {
            try { _trayIcon.Dispose(); } catch { }
        }
        _icon?.Dispose();
    }
}
