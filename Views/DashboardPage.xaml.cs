using FocusGuard.Services;
using FocusGuard.ViewModels;
using LiveChartsCore.Kernel;
using LiveChartsCore.Kernel.Sketches;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace FocusGuard.Views;

public sealed partial class DashboardPage : Page
{
    private AppServices? _services;
    private DispatcherQueueTimer? _refreshTimer;
    private bool _isActive;

    public DashboardViewModel ViewModel { get; private set; } = null!;

    public DashboardPage()
    {
        InitializeComponent();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AppServices services) return;

        _isActive = true;
        _services = services;
        ViewModel = new DashboardViewModel(services);
        Bindings.Update();

        _services.Tracker.DataChanged += OnTrackerDataChanged;
        _services.Theme.ThemeChanged += OnThemeChanged;
        _services.Focus.SessionCompleted += OnFocusSessionCompleted;

        _refreshTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromSeconds(2);
        _refreshTimer.Tick += (_, _) =>
        {
            if (!_isActive || !(App.CurrentApp.MainWindowInstance?.IsAppWindowVisible ?? false))
                return;
            ViewModel.RefreshLiveStats();
        };
        _refreshTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _isActive = false;
        _refreshTimer?.Stop();
        ViewModel?.Dispose();
        if (_services is not null)
        {
            _services.Tracker.DataChanged -= OnTrackerDataChanged;
            _services.Theme.ThemeChanged -= OnThemeChanged;
            _services.Focus.SessionCompleted -= OnFocusSessionCompleted;
        }
    }

    private void OnTrackerDataChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_isActive && (App.CurrentApp.MainWindowInstance?.IsAppWindowVisible ?? false))
            ViewModel.Refresh();
    });

    private void OnThemeChanged(bool _) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_isActive)
            ViewModel.Refresh();
    });

    private void OnFocusSessionCompleted(int _) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_isActive)
            ViewModel.RefreshStreakOnly();
    });

    private void OnWeeklyDataPointerDown(IChartView chart, IEnumerable<ChartPoint> points)
    {
        var point = points.FirstOrDefault();
        if (point is not null)
            ViewModel.SelectDayByChartIndex(point.Index);
    }

    private void OnPrevDayClick(object sender, RoutedEventArgs e) => ViewModel.SelectPreviousDay();

    private void OnTodayClick(object sender, RoutedEventArgs e) => ViewModel.SelectToday();

    private void OnNextDayClick(object sender, RoutedEventArgs e) => ViewModel.SelectNextDay();

    private void OnGoToFocusClick(object sender, RoutedEventArgs e) =>
        App.CurrentApp.MainWindowInstance?.NavigateToSection("focus");

    private void OnGoToFocusPressed(object sender, PointerRoutedEventArgs e) =>
        App.CurrentApp.MainWindowInstance?.NavigateToSection("focus");

    private void OnBlockSiteClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is string domain)
            ViewModel.ToggleBlockSite(domain);
    }

    private async void OnRefreshDashboardClick(object sender, RoutedEventArgs e)
    {
        if (_services is null || !_isActive) return;

        DashboardRefreshButton.IsEnabled = false;
        DashboardRefreshText.Text = "Refreshing...";
        try
        {
            await Task.Run(() => _services.Tracker.Flush());
            if (_isActive)
                ViewModel.Refresh();
            if (_isActive)
                DashboardRefreshText.Text = "Refreshed";
            await Task.Delay(700);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Manual dashboard refresh failed.", ex);
        }
        finally
        {
            if (_isActive)
            {
                DashboardRefreshText.Text = "Refresh";
                DashboardRefreshButton.IsEnabled = true;
            }
        }
    }

    private void OnRestartAppClick(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.RestartApplication();
    }

    private void OnFocusLetterClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.Tag is int idx)
            ViewModel.ToggleFocusLetter(idx);
        else if (sender is Button b2 && int.TryParse(b2.Tag?.ToString(), out var parsed))
            ViewModel.ToggleFocusLetter(parsed);
    }

    private void OnNextQuoteClick(object sender, RoutedEventArgs e)
    {
        ViewModel.NextMotivationalQuote();
    }

    private void OnQuoteCardPressed(object sender, PointerRoutedEventArgs e)
    {
        ViewModel.NextMotivationalQuote();
    }
}
