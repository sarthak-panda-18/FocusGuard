using System.Runtime.InteropServices;
using FocusGuard.Models;
using FocusGuard.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WinRT.Interop;

namespace FocusGuard.Views;

/// <summary>
/// Compact always-on-top desktop HUD displaying the active Focus countdown when Focus Mode
/// is active, or today's screen time and break readiness when Focus Mode is off.
/// </summary>
public sealed partial class FloatingWidgetWindow : Window
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer _timer;
    private bool _isDragging;
    private bool _isClosed;
    private int _metricsRefreshInFlight;
    private POINT _dragStartCursor;
    private PointInt32 _dragStartWindowPos;

    public FloatingWidgetWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = true;
            presenter.IsResizable = false;
            presenter.IsMinimizable = false;
            presenter.IsMaximizable = false;
            presenter.SetBorderAndTitleBar(false, false);
        }

        var hwnd = WindowNative.GetWindowHandle(this);
        var dpi = GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var width = (int)Math.Ceiling(312 * scale);
        var height = (int)Math.Ceiling(126 * scale);
        AppWindow.ResizeClient(new SizeInt32(width, height));

        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(
            Math.Max(16, workArea.X + workArea.Width - width - (int)Math.Ceiling(20 * scale)),
            Math.Max(16, workArea.Y + workArea.Height - height - (int)Math.Ceiling(20 * scale))));

        int cornerPref = 2; // DWMWCP_ROUND
        DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));

        _services.Theme.ThemeChanged += OnThemeChanged;
        ApplyTheme(_services.Theme.IsDark);

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => UpdateMetrics();
        _timer.Start();

        Closed += (_, _) =>
        {
            _isClosed = true;
            _timer.Stop();
            _services.Theme.ThemeChanged -= OnThemeChanged;
        };

        UpdateMetrics();
    }

    private void OnThemeChanged(bool isDark) => DispatcherQueue.TryEnqueue(() =>
    {
        if (!_isClosed)
            ApplyTheme(isDark);
    });

    private void ApplyTheme(bool isDark)
    {
        if (_isClosed) return;
        RootSurface.RequestedTheme = isDark ? ElementTheme.Dark : ElementTheme.Light;
        var hwnd = WindowNative.GetWindowHandle(this);
        uint borderColor = isDark ? 0x00222A3Au : 0x00CBDCF0u;
        DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(uint));
    }

    private static Brush? ResolveSuccessBrush(bool isDark)
    {
        var dictKey = isDark ? "Dark" : "Light";
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(dictKey, out var obj) &&
            obj is ResourceDictionary dict &&
            dict.TryGetValue("SuccessBrush", out var val) &&
            val is Brush brush)
        {
            return brush;
        }
        return null;
    }

    private void UpdateMetrics()
    {
        if (_isClosed) return;

        var isDark = _services.Theme.IsDark;
        if (_services.Focus.IsActive && _services.Focus.Current is { } session)
        {
            var left = session.IsPaused
                ? TimeSpan.FromSeconds(Math.Max(0, session.PausedRemainingSeconds))
                : session.EndsAt - DateTimeOffset.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;

            HudStatusLabel.Text = session.IsPaused
                ? "Focus Paused"
                : session.IsEmergencyBreak
                    ? "Emergency Break"
                    : session.IsBreakPhase ? "Pomodoro Break" : "Focus Mode";
            PrimaryReadoutText.Text = left.TotalHours >= 1
                ? $"{(int)left.TotalHours:00}:{left.Minutes:00}:{left.Seconds:00}"
                : $"{(int)left.TotalMinutes:00}:{left.Seconds:00}";
            SubStatusText.Text = session.IsBreakPhase
                ? "Break time — recharge"
                : session.Strict ? "Strict lock active" : "Blocking distractions";
            WorkRatioChip.Text = $"{session.PlannedMinutes}m goal";
            if (ResolveSuccessBrush(isDark) is { } success)
                HudDot.Fill = success;
            return;
        }

        if (Interlocked.CompareExchange(ref _metricsRefreshInFlight, 1, 0) != 0)
            return;

        _ = Task.Run(() =>
        {
            try
            {
                if (_isClosed) return;
                var today = DateOnly.FromDateTime(DateTime.Now);
                var apps = _services.Tracker.GetDailyUsage(today);
                var total = apps.Sum(a => a.Seconds);
                var prod = apps.Where(a => a.Category is AppCategory.Productivity or AppCategory.Development).Sum(a => a.Seconds);
                var prodPct = total > 0 ? (int)Math.Round(prod * 100.0 / total) : 0;
                var eyeText = _services.Breaks.EyeBreakStatusText;

                DispatcherQueue.TryEnqueue(() =>
                {
                    if (_isClosed) return;
                    PrimaryReadoutText.Text = ScreenTimeDatabase.FormatDuration(total);
                    WorkRatioChip.Text = $"{prodPct}% dev";
                    HudStatusLabel.Text = "Tracking active";
                    SubStatusText.Text = eyeText;
                    if (ResolveSuccessBrush(_services.Theme.IsDark) is { } success)
                        HudDot.Fill = success;
                });
            }
            catch { }
            finally
            {
                Interlocked.Exchange(ref _metricsRefreshInFlight, 0);
            }
        });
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

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref uint attrValue, int attrSize);
}
