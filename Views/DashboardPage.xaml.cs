using FocusGuard.Services;
using FocusGuard.ViewModels;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Sketches;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace FocusGuard.Views;

public sealed partial class DashboardPage : Page
{
    private AppServices? _services;
    private DispatcherQueueTimer? _refreshTimer;

    public DashboardViewModel ViewModel { get; private set; } = null!;

    public DashboardPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AppServices services) return;

        _services = services;
        ViewModel = new DashboardViewModel(services);
        Bindings.Update();

        _services.Tracker.DataChanged += OnTrackerDataChanged;
        _services.Theme.ThemeChanged += OnThemeChanged;
        _services.Focus.SessionCompleted += OnFocusSessionCompleted;

        _refreshTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromSeconds(1);
        _refreshTimer.Tick += (_, _) => ViewModel.RefreshLiveStats();
        _refreshTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refreshTimer?.Stop();
        if (_services is not null)
        {
            _services.Tracker.DataChanged -= OnTrackerDataChanged;
            _services.Theme.ThemeChanged -= OnThemeChanged;
            _services.Focus.SessionCompleted -= OnFocusSessionCompleted;
        }
    }

    private void OnTrackerDataChanged() => DispatcherQueue.TryEnqueue(() => ViewModel.Refresh());

    private void OnThemeChanged(bool _) => DispatcherQueue.TryEnqueue(() => ViewModel.Refresh());

    private void OnFocusSessionCompleted(int _) => DispatcherQueue.TryEnqueue(() => ViewModel.RefreshStreakOnly());

    private void OnWeeklyDataPointerDown(IChartView chart, IEnumerable<ChartPoint> points)
    {
        var point = points.FirstOrDefault();
        if (point is not null)
            ViewModel.SelectDayByChartIndex(point.Index);
    }
}
