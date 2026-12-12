using FocusGuard.Services;
using FocusGuard.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Navigation;

namespace FocusGuard.Views;

public sealed partial class FocusPage : Page
{
    private AppServices? _services;
    private DispatcherQueueTimer? _timer;

    public FocusViewModel ViewModel { get; private set; } = null!;

    public FocusPage()
    {
        InitializeComponent();
    }

    private bool _isActive;

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AppServices services) return;

        _isActive = true;
        _services = services;
        ViewModel = new FocusViewModel(services);
        Bindings.Update();

        _services.Focus.SessionCompleted += OnFocusSessionCompleted;
        _services.Focus.SessionStateChanged += OnFocusStateChanged;
        _services.Theme.ThemeChanged += OnThemeChanged;

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) =>
        {
            if (!_isActive || !(App.CurrentApp.MainWindowInstance?.IsAppWindowVisible ?? false))
                return;
            ViewModel.RefreshState();
        };
        _timer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _isActive = false;
        if (_services is not null)
        {
            _services.Focus.SessionCompleted -= OnFocusSessionCompleted;
            _services.Focus.SessionStateChanged -= OnFocusStateChanged;
            _services.Theme.ThemeChanged -= OnThemeChanged;
        }
        _timer?.Stop();
    }

    private void OnThemeChanged(bool _) => DispatcherQueue.TryEnqueue(() =>
    {
        if (_isActive)
            ViewModel.RefreshState();
    });

    private void OnFocusStateChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        if (_isActive)
            ViewModel.RefreshState();
    });

    private void OnFocusSessionCompleted(int _)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isActive) return;
            ViewModel.RefreshState();
            ViewModel.RefreshStreak();
        });
    }

    private void OnPresetClick(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton btn && btn.Tag is string s && int.TryParse(s, out var mins))
            ViewModel.SelectPreset(mins);
    }

    private void OnCustomMinutesKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && sender is TextBox tb)
        {
            ViewModel.CustomMinutesText = tb.Text;
            e.Handled = true;
        }
    }

    private void OnMinusClick(object sender, RoutedEventArgs e) => ViewModel.AdjustMinutes(-5);

    private void OnPlusClick(object sender, RoutedEventArgs e) => ViewModel.AdjustMinutes(5);

    private async void OnToggleFocusClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel.CanEditSettings && !string.IsNullOrWhiteSpace(CustomMinutesBox.Text))
                ViewModel.CustomMinutesText = CustomMinutesBox.Text;
            await ViewModel.ToggleFocusAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Toggle focus click handler failed.", ex);
        }
    }

    private async void OnSecondaryFocusClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.SecondaryActionAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Secondary focus click handler failed.", ex);
        }
    }

    private async void OnRefreshListsClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.RefreshBlocklistsAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Refresh blocklists click handler failed.", ex);
        }
    }

    private void OnAddAllStudySubjectsClick(object sender, RoutedEventArgs e) =>
        ViewModel.AddAllSelectedFieldSubjects();
}
