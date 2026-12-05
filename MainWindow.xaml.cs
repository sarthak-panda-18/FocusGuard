using FocusGuard.Services;
using FocusGuard.Views;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace FocusGuard;

public sealed partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer _headerTimer;
    private DispatcherQueueTimer? _introFallbackTimer;
    private MediaPlayer? _introPlayer;
    private string _currentTag = "dashboard";
    private bool _introStarted;
    private bool _introBegan;

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        Title = "FocusGuard";
        var displayArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
        if (displayArea is not null)
            AppWindow.MoveAndResize(displayArea.WorkArea);
        EnsureMaximized();

        AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        _services.Theme.Attach(this);
        _services.Theme.ThemeChanged += OnThemeChanged;
        UpdateThemeToggleIcon(_services.Theme.IsDark);

        _headerTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _headerTimer.Interval = TimeSpan.FromSeconds(1);
        _headerTimer.Tick += (_, _) => UpdateHeaderStatus();
        _headerTimer.Start();

        IntroOverlay.Loaded += OnIntroOverlayLoaded;
        Closed += (_, _) =>
        {
            _introFallbackTimer?.Stop();
            StopIntroAudio();
        };

        UpdateHeaderStatus();
        NavigateTo("dashboard");
    }

    private void OnIntroOverlayLoaded(object sender, RoutedEventArgs e)
    {
        if (_introStarted) return;
        _introStarted = true;

        if (_services.Settings.MuteIntroSound)
        {
            DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
            return;
        }

        try
        {
            _introPlayer = new MediaPlayer
            {
                Volume = 0.65,
                IsLoopingEnabled = false,
                AutoPlay = false,
            };
            _introPlayer.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
            _introPlayer.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
            _introPlayer.Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/PreloaderIntro.wav"));

            // Never stall the preloader if an audio endpoint takes too long to initialize.
            _introFallbackTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _introFallbackTimer.Interval = TimeSpan.FromMilliseconds(250);
            _introFallbackTimer.IsRepeating = false;
            _introFallbackTimer.Tick += (_, _) => BeginIntroPlaybackAndStoryboard();
            _introFallbackTimer.Start();
        }
        catch
        {
            StopIntroAudio();
            BeginIntroPlaybackAndStoryboard();
        }
    }

    private void BeginIntroPlaybackAndStoryboard()
    {
        if (_introBegan) return;
        _introBegan = true;

        _introFallbackTimer?.Stop();
        _introFallbackTimer = null;

        try { _introPlayer?.Play(); } catch { StopIntroAudio(); }
        IntroStoryboard.Begin();
    }

    private void StopIntroAudio()
    {
        var player = _introPlayer;
        _introPlayer = null;
        if (player is null) return;

        try
        {
            player.Pause();
            player.Dispose();
        }
        catch { }
    }

    private void OnIntroCompleted(object? sender, object e) => FinishIntro();

    private void OnIntroSkipPressed(object sender, PointerRoutedEventArgs e)
    {
        IntroStoryboard.Stop();
        FinishIntro();
    }

    private void FinishIntro()
    {
        StopIntroAudio();
        IntroOverlay.Visibility = Visibility.Collapsed;
    }

    public void EnsureMaximized()
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter &&
            presenter.State != OverlappedPresenterState.Maximized)
        {
            presenter.Maximize();
        }
    }

    public void NavigateToSection(string tag) => NavigateTo(tag);

    private void OnNavPillClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag })
            NavigateTo(tag);
    }

    private void NavigateTo(string tag)
    {
        var oldIdx = _currentTag switch { "focus" => 1, "settings" => 2, _ => 0 };
        var newIdx = tag switch { "focus" => 1, "settings" => 2, _ => 0 };
        var isInitial = ContentFrame.CurrentSourcePageType is null;

        _currentTag = tag;
        var (pageType, title) = tag switch
        {
            "focus" => (typeof(FocusPage), "Focus Mode"),
            "settings" => (typeof(SettingsPage), "Settings"),
            _ => (typeof(DashboardPage), "Dashboard"),
        };

        PageHeaderTitle.Text = title;
        UpdateNavPillVisuals();
        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            NavigationTransitionInfo transition = isInitial
                ? new SuppressNavigationTransitionInfo()
                : new SlideNavigationTransitionInfo
                {
                    Effect = newIdx >= oldIdx
                        ? SlideNavigationTransitionEffect.FromRight
                        : SlideNavigationTransitionEffect.FromLeft
                };
            ContentFrame.Navigate(pageType, _services, transition);
        }
    }

    private void UpdateNavPillVisuals()
    {
        var isDark = Content is FrameworkElement root ? root.ActualTheme == ElementTheme.Dark : _services.Theme.IsDark;
        var dictKey = isDark ? "Dark" : "Light";
        if (!Application.Current.Resources.ThemeDictionaries.TryGetValue(dictKey, out var obj) ||
            obj is not ResourceDictionary dict)
            return;

        var activeBg = dict["HeroGradientBrush"] as Brush;
        var activeBorder = dict["HeroBorderBrush"] as Brush;
        var activeFg = dict["HeroForegroundBrush"] as Brush;
        var inactiveFg = dict["SecondaryTextBrush"] as Brush;
        var transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

        void Apply(Button btn, FontIcon icon, TextBlock text, bool isSelected)
        {
            btn.Background = isSelected ? activeBg : transparent;
            btn.BorderBrush = isSelected ? activeBorder : transparent;
            icon.Foreground = isSelected ? activeFg : inactiveFg;
            text.Foreground = isSelected ? activeFg : inactiveFg;
        }

        Apply(NavDashboardBtn, NavDashboardIcon, NavDashboardText, _currentTag == "dashboard");
        Apply(NavFocusBtn, NavFocusIcon, NavFocusText, _currentTag == "focus");
        Apply(NavSettingsBtn, NavSettingsIcon, NavSettingsText, _currentTag == "settings");
    }

    private void OnHeaderStatusClick(object sender, RoutedEventArgs e)
    {
        NavigateToSection("focus");
    }

    private void OnFloatingWidgetClick(object sender, RoutedEventArgs e)
    {
        App.CurrentApp.SetFloatingWidgetVisible(!App.CurrentApp.IsFloatingWidgetOpen);
    }

    private void OnThemeToggleClick(object sender, RoutedEventArgs e)
    {
        _services.Theme.ToggleLightDark();
    }

    private void OnThemeChanged(bool isDark)
    {
        UpdateThemeToggleIcon(isDark);
        UpdateNavPillVisuals();
        UpdateHeaderStatus();
    }

    private void UpdateThemeToggleIcon(bool isDark)
    {
        ThemeToggleIcon.Glyph = isDark ? "\uE706" : "\uE708";
    }

    private void UpdateHeaderStatus()
    {
        var now = DateTime.Now;
        var greeting = now.Hour switch
        {
            < 12 => "Good morning",
            < 17 => "Good afternoon",
            _ => "Good evening"
        };
        GreetingSubtext.Text = $"{greeting}  •  {now:ddd, MMM d}";

        if (_services.Focus.IsActive && _services.Focus.Current is { } session)
        {
            var left = session.EndsAt - DateTimeOffset.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            HeaderStatusText.Text = $"Focus ON • {(int)left.TotalMinutes:00}:{left.Seconds:00}";
            StatusDot.Fill = (Brush)Application.Current.Resources["SuccessBrush"];
            HeaderStatusText.Foreground = (Brush)Application.Current.Resources["SuccessBrush"];
        }
        else
        {
            HeaderStatusText.Text = "Tracking active";
            StatusDot.Fill = (Brush)Application.Current.Resources["SuccessBrush"];
            HeaderStatusText.Foreground = (Brush)Application.Current.Resources["SecondaryTextBrush"];
        }
    }
}
