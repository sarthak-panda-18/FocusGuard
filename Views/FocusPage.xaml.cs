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
    private bool _motionWired;
    private bool _haloPulsing;

    public FocusViewModel ViewModel { get; private set; } = null!;

    public FocusPage()
    {
        InitializeComponent();
        Loaded += OnPageLoaded;
    }

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        UIElement[] cards =
        [
            ReactorCard, StreakPillCard, DurationCard,
            BlockCategoriesCard, StrictModeCard, CustomBlocksCard, ScheduleCard
        ];
        UiMotion.AnimateEntrance(cards, staggerMs: 45);
        SyncFocusHalo();

        if (_motionWired) return;
        _motionWired = true;

        foreach (var el in new FrameworkElement[]
                 {
                     ReactorCard, StreakPillCard, DurationCard, BlockCategoriesCard,
                     StrictModeCard, CustomBlocksCard, ScheduleCard,
                     PrimaryFocusButton, CardSocial, CardAdult, CardGambling, CardApps
                 })
        {
            UiMotion.AttachInteractiveHover(el, hoverScale: 1.012f, hoverLiftY: -2.0f);
        }
    }

    private void SyncFocusHalo()
    {
        if (_services?.Focus.IsActive == true)
        {
            if (!_haloPulsing)
            {
                _haloPulsing = true;
                UiMotion.StartPulse(FocusOuterHalo, 0.96f, 1.07f, 1800);
            }
        }
        else
        {
            _haloPulsing = false;
        }
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AppServices services) return;

        _services = services;
        ViewModel = new FocusViewModel(services);
        Bindings.Update();

        _services.Focus.SessionCompleted += OnFocusSessionCompleted;
        _services.Focus.SessionStateChanged += OnFocusStateChanged;

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromSeconds(1);
        _timer.Tick += (_, _) => ViewModel.RefreshState();
        _timer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        if (_services is not null)
        {
            _services.Focus.SessionCompleted -= OnFocusSessionCompleted;
            _services.Focus.SessionStateChanged -= OnFocusStateChanged;
        }
        _timer?.Stop();
    }

    private void OnFocusStateChanged() => DispatcherQueue.TryEnqueue(() =>
    {
        ViewModel.RefreshState();
        SyncFocusHalo();
    });

    private void OnFocusSessionCompleted(int _)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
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
        if (ViewModel.CanEditSettings && !string.IsNullOrWhiteSpace(CustomMinutesBox.Text))
            ViewModel.CustomMinutesText = CustomMinutesBox.Text;
        await ViewModel.ToggleFocusAsync();
    }

    private async void OnRefreshListsClick(object sender, RoutedEventArgs e) =>
        await ViewModel.RefreshBlocklistsAsync();
}
