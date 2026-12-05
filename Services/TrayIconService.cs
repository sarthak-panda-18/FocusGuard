using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.UI.Xaml.Controls;

namespace FocusGuard.Services;

/// <summary>
/// Manages the persistent Windows system-tray icon (H.NotifyIcon.WinUI) with Open,
/// Pause/Resume tracking, and Exit actions so FocusGuard runs in the background.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly TaskbarIcon _trayIcon;
    private readonly MenuFlyoutItem _pauseItem;
    private readonly MenuFlyoutItem _widgetItem;
    private readonly ScreenTimeTracker _tracker;
    private readonly FocusController _focus;
    private readonly Action _openWindow;
    private readonly Action _toggleWidget;
    private readonly Action _exitApp;
    private System.Drawing.Icon? _icon;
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

        _pauseItem = new MenuFlyoutItem
        {
            Text = "Pause tracking",
            Command = new RelayCommand(TogglePause),
        };

        var exitItem = new MenuFlyoutItem
        {
            Text = "Exit",
            Command = new RelayCommand(_exitApp),
        };

        var flyout = new MenuFlyout();
        flyout.Items.Add(openItem);
        flyout.Items.Add(_widgetItem);
        flyout.Items.Add(_pauseItem);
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

        _trayIcon.ForceCreate(enablesEfficiencyMode: false);
        UpdateStatus();
    }

    public void UpdateStatus()
    {
        if (_disposed) return;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var total = ScreenTimeDatabase.FormatDuration(_tracker.GetTotalSeconds(today));
        var state = _tracker.IsPaused ? "Paused" : (_focus.IsActive ? "Focus ON" : "Tracking");
        _pauseItem.Text = _tracker.IsPaused ? "Resume tracking" : "Pause tracking";
        _trayIcon.ToolTipText = $"FocusGuard ({state}) — Today: {total}";
    }

    private void TogglePause()
    {
        _tracker.SetPaused(!_tracker.IsPaused);
        UpdateStatus();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _trayIcon.Dispose();
        _icon?.Dispose();
    }
}
