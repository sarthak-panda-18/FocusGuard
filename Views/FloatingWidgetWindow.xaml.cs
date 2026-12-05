using System.Runtime.InteropServices;
using FocusGuard.Models;
using FocusGuard.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace FocusGuard.Views;

/// <summary>
/// Compact always-on-top desktop HUD displaying live screen time, active Focus countdown,
/// and 20-20-20 break readiness with drag-anywhere support.
/// </summary>
public sealed partial class FloatingWidgetWindow : Window
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer _timer;
    private bool _isDragging;
    private POINT _dragStartCursor;
    private PointInt32 _dragStartWindowPos;

    public FloatingWidgetWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        const int width = 284;
        const int height = 114;
        AppWindow.Resize(new SizeInt32(width, height));

        // Position near bottom-right above the taskbar cleanly.
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(
            Math.Max(16, workArea.X + workArea.Width - width - 20),
            Math.Max(16, workArea.Y + workArea.Height - height - 20)));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
        }

        _services.Theme.ThemeChanged += OnThemeChanged;
        ApplyTheme(_services.Theme.IsDark);

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => UpdateMetrics();
        _timer.Start();

        Closed += (_, _) =>
        {
            _timer.Stop();
            _services.Theme.ThemeChanged -= OnThemeChanged;
        };

        UpdateMetrics();
    }

    private void OnThemeChanged(bool isDark) => DispatcherQueue.TryEnqueue(() => ApplyTheme(isDark));

    private void ApplyTheme(bool isDark)
    {
        RootSurface.RequestedTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
    }

    private void UpdateMetrics()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        var apps = _services.Tracker.GetDailyUsage(today);
        var total = apps.Sum(a => a.Seconds);
        ScreenTimeText.Text = ScreenTimeDatabase.FormatDuration(total);

        var prod = apps.Where(a => a.Category is AppCategory.Productivity or AppCategory.Development).Sum(a => a.Seconds);
        var prodPct = total > 0 ? (int)Math.Round(prod * 100.0 / total) : 0;
        WorkRatioChip.Text = $"{prodPct}% dev";

        PauseIcon.Glyph = _services.Tracker.IsPaused ? "\uE768" : "\uE769";

        if (_services.Focus.IsActive && _services.Focus.Current is { } session)
        {
            var left = session.EndsAt - DateTimeOffset.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            HudStatusLabel.Text = session.IsBreakPhase ? "Pomodoro Break" : "Focus Active";
            SubStatusText.Text = $"Ends in {(int)left.TotalMinutes:00}:{left.Seconds:00}";
            HudDot.Fill = (Brush)Application.Current.Resources["AccentSolidBrush"];
        }
        else if (_services.Tracker.IsPaused)
        {
            HudStatusLabel.Text = "Tracking paused";
            SubStatusText.Text = "Click Play to resume";
            HudDot.Fill = (Brush)Application.Current.Resources["WarningBrush"];
        }
        else
        {
            HudStatusLabel.Text = "Tracking active";
            SubStatusText.Text = _services.Breaks.EyeBreakStatusText;
            HudDot.Fill = (Brush)Application.Current.Resources["SuccessBrush"];
        }
    }

    private void OnTogglePauseClick(object sender, RoutedEventArgs e)
    {
        _services.Tracker.SetPaused(!_services.Tracker.IsPaused);
        UpdateMetrics();
    }

    private void OnOpenDashboardClick(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.ShowMainWindow();
    }

    private void OnCloseWidgetClick(object sender, RoutedEventArgs e)
    {
        _services.Settings.ShowFloatingWidget = false;
        App.CurrentApp.SetFloatingWidgetVisible(false);
    }

    private void OnDragPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!GetCursorPos(out _dragStartCursor)) return;
        _dragStartWindowPos = AppWindow.Position;
        _isDragging = true;
        RootSurface.CapturePointer(e.Pointer);
    }

    private void OnDragPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || !GetCursorPos(out var cur)) return;
        var dx = cur.X - _dragStartCursor.X;
        var dy = cur.Y - _dragStartCursor.Y;
        AppWindow.Move(new PointInt32(_dragStartWindowPos.X + dx, _dragStartWindowPos.Y + dy));
    }

    private void OnDragPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging) return;
        _isDragging = false;
        RootSurface.ReleasePointerCaptures();
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
