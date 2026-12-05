using FocusGuard.Services;
using FocusGuard.Views;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace FocusGuard;

public sealed partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly DispatcherQueueTimer _headerTimer;
    private MediaPlayer? _introPlayer;
    private bool _didApplyStartupWindowMode;
    private string _currentTag = "dashboard";

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        Title = "FocusGuard";
        AppWindow.Resize(new SizeInt32(1280, 820));
        SetTitleBar(AppTitleBar);

        _services.Theme.Attach(this);
        _services.Theme.ThemeChanged += OnThemeChanged;
        UpdateThemeToggleIcon(_services.Theme.IsDark);

        _headerTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _headerTimer.Interval = TimeSpan.FromSeconds(1);
        _headerTimer.Tick += (_, _) => UpdateHeaderStatus();
        _headerTimer.Start();

        Activated += OnFirstActivated;
        Closed += (_, _) => StopIntroAudio();

        UpdateHeaderStatus();
        UiMotion.StartPulse(StatusPulseRing, 0.85f, 1.85f, 1650);
        UiMotion.AttachInteractiveHover(HeaderStatusButton, 1.03f, -1f);
        UiMotion.AttachInteractiveHover(FloatingWidgetButton, 1.06f, -1f);
        UiMotion.AttachInteractiveHover(ThemeToggleButton, 1.06f, -1f);
        NavigateTo("dashboard");
        StartIntro();
    }

    private void OnFirstActivated(object sender, WindowActivatedEventArgs args)
    {
        if (_didApplyStartupWindowMode) return;
        _didApplyStartupWindowMode = true;

        // Apply after Show()/Activate() so H.NotifyIcon ShowWindow doesn't reset size or titlebar.
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (IntroOverlay.Visibility == Visibility.Visible)
                {
                    AppTitleBar.Visibility = Visibility.Collapsed;
                    AppWindow.TitleBar.ExtendsContentIntoTitleBar = false;
                    AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
                }
                else if (AppWindow.Presenter is OverlappedPresenter p)
                {
                    p.Maximize();
                }
            }
            catch { }
        });
    }

    private void StartIntro()
    {
        if (!_services.Settings.MuteIntroSound)
        {
            try
            {
                _introPlayer = new MediaPlayer
                {
                    Volume = 0.65,
                    IsLoopingEnabled = false,
                };
                _introPlayer.Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/PreloaderIntro.wav"));
                _introPlayer.Play();
            }
            catch
            {
                StopIntroAudio();
            }
        }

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
        try
        {
            if (AppWindow.Presenter.Kind != AppWindowPresenterKind.Overlapped)
                AppWindow.SetPresenter(AppWindowPresenterKind.Overlapped);
            AppTitleBar.Visibility = Visibility.Visible;
            AppWindow.TitleBar.ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);
            if (AppWindow.Presenter is OverlappedPresenter p)
                p.Maximize();
        }
        catch { }
    }

    public void NavigateToSection(string tag)
    {
        foreach (var obj in NavView.MenuItems.Concat(NavView.FooterMenuItems))
        {
            if (obj is NavigationViewItem item && Equals(item.Tag, tag))
            {
                NavView.SelectedItem = item;
                break;
            }
        }
        NavigateTo(tag);
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
            NavigateTo(tag);
    }

    private void NavigateTo(string tag)
    {
        _currentTag = tag;
        var (pageType, title) = tag switch
        {
            "focus" => (typeof(FocusPage), "Focus Mode"),
            "settings" => (typeof(SettingsPage), "Settings"),
            _ => (typeof(DashboardPage), "Dashboard"),
        };

        PageHeaderTitle.Text = title;
        if (ContentFrame.CurrentSourcePageType != pageType)
            ContentFrame.Navigate(pageType, _services, new DrillInNavigationTransitionInfo());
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
    }

    private void UpdateThemeToggleIcon(bool isDark)
    {
        // Show Sun when dark (click for Light), Moon when light (click for Dark)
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
            var brush = (Brush)Application.Current.Resources["AccentSolidBrush"];
            StatusDot.Fill = brush;
            StatusPulseRing.Fill = brush;
        }
        else if (_services.Tracker.IsPaused)
        {
            HeaderStatusText.Text = "Tracking paused";
            var brush = (Brush)Application.Current.Resources["WarningBrush"];
            StatusDot.Fill = brush;
            StatusPulseRing.Fill = brush;
        }
        else
        {
            HeaderStatusText.Text = "Tracking active";
            var brush = (Brush)Application.Current.Resources["SuccessBrush"];
            StatusDot.Fill = brush;
            StatusPulseRing.Fill = brush;
        }
    }
}
