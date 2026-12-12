using System.Runtime.InteropServices;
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
    private readonly SolidColorBrush _transparentBrush = new(Microsoft.UI.Colors.Transparent);
    private DispatcherQueueTimer? _introFallbackTimer;
    private MediaPlayer? _introPlayer;
    private string _currentTag = "dashboard";
    private bool _introStarted;
    private bool _introBegan;
    private bool _isClosed;
    private IntPtr _bigIconHandle;
    private IntPtr _smallIconHandle;

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();

        Title = "FocusGuard";
        ApplyWindowIcons();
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
            _isClosed = true;
            _headerTimer.Stop();
            _introFallbackTimer?.Stop();
            _services.Theme.ThemeChanged -= OnThemeChanged;
            StopIntroAudio();
            if (_bigIconHandle != IntPtr.Zero) { DestroyIcon(_bigIconHandle); _bigIconHandle = IntPtr.Zero; }
            if (_smallIconHandle != IntPtr.Zero) { DestroyIcon(_smallIconHandle); _smallIconHandle = IntPtr.Zero; }
        };

        UpdateHeaderStatus();
        UpdateNavPillVisuals();
        // Defer initial Dashboard + SkiaSharp chart creation by one dispatch turn so the window paints immediately.
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            if (!_isClosed && ContentFrame.Content is null)
                NavigateTo(_currentTag);
        });
    }

    private volatile bool _introStopped;

    private void OnIntroOverlayLoaded(object sender, RoutedEventArgs e)
    {
        if (_introStarted) return;
        _introStarted = true;

        if (_services.Settings.MuteIntroSound)
        {
            DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
            return;
        }

        // Start audio initialization off the UI thread so broken/slow audio drivers never freeze startup.
        _introFallbackTimer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _introFallbackTimer.Interval = TimeSpan.FromMilliseconds(220);
        _introFallbackTimer.IsRepeating = false;
        _introFallbackTimer.Tick += (_, _) => BeginIntroPlaybackAndStoryboard();
        _introFallbackTimer.Start();

        _ = Task.Run(() =>
        {
            MediaPlayer? player = null;
            try
            {
                if (_introStopped) return;
                player = new MediaPlayer
                {
                    Volume = 0.50,
                    IsLoopingEnabled = false,
                    AutoPlay = false,
                };
                player.MediaOpened += (_, _) => DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
                player.MediaFailed += (_, _) => DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
                player.Source = MediaSource.CreateFromUri(new Uri("ms-appx:///Assets/PreloaderIntro.wav"));

                var existing = Interlocked.CompareExchange(ref _introPlayer, player, null);
                if (existing is not null || _introStopped)
                {
                    player.Dispose();
                    if (_introStopped) StopIntroAudio();
                    return;
                }

                if (_introBegan && !_introStopped)
                    try { player.Play(); } catch { }
            }
            catch
            {
                try { player?.Dispose(); } catch { }
                DispatcherQueue.TryEnqueue(BeginIntroPlaybackAndStoryboard);
            }
        });
    }

    private void BeginIntroPlaybackAndStoryboard()
    {
        if (_isClosed || _introBegan || _introStopped) return;
        _introBegan = true;

        _introFallbackTimer?.Stop();
        _introFallbackTimer = null;

        try { _introPlayer?.Play(); } catch { StopIntroAudio(); }
        try { IntroStoryboard.Begin(); } catch { FinishIntro(); }
    }

    private void StopIntroAudio()
    {
        _introStopped = true;
        var player = Interlocked.Exchange(ref _introPlayer, null);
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
        try { IntroStoryboard.Stop(); } catch { }
        FinishIntro();
    }

    private volatile bool _introCompletedFired;

    public bool IsIntroCompleted => _introCompletedFired;
    public bool IsWindowClosed => _isClosed;
    public bool IsAppWindowVisible
    {
        get
        {
            if (_isClosed) return false;
            try { return AppWindow.IsVisible; }
            catch { return false; }
        }
    }
    public event Action? IntroFinished;

    private void FinishIntro()
    {
        StopIntroAudio();
        if (!_isClosed)
        {
            try
            {
                IntroStoryboard.Stop();
                IntroOverlay.Visibility = Visibility.Collapsed;
                if (IntroGlow is not null)
                    IntroGlow.Source = null;
                RootGrid.Children.Remove(IntroOverlay);
            }
            catch { }
        }
        if (!_introCompletedFired)
        {
            _introCompletedFired = true;
            if (!_isClosed)
                IntroFinished?.Invoke();
        }
    }

    public void PrepareForTrayHide()
    {
        if (_isClosed) return;
        _headerTimer.Stop();
        if (ContentFrame.CurrentSourcePageType != typeof(Page))
        {
            // Navigate to an empty lightweight Page so OnNavigatedFrom cleanly stops timers/charts and CurrentSourcePageType updates.
            ContentFrame.Navigate(typeof(Page), null, new SuppressNavigationTransitionInfo());
        }
        ContentFrame.Content = null;
        ContentFrame.BackStack.Clear();
        ContentFrame.ForwardStack.Clear();
    }

    public void RestoreContentIfCleared()
    {
        if (_isClosed) return;
        UpdateHeaderStatus();
        _headerTimer.Start();
        var current = ContentFrame.Content;
        if (current is null || current.GetType() == typeof(Page))
            NavigateTo(_currentTag);
    }

    public void EnsureMaximized()
    {
        if (_isClosed) return;
        try
        {
            if (AppWindow.Presenter is OverlappedPresenter presenter &&
                presenter.State != OverlappedPresenterState.Maximized)
            {
                presenter.Maximize();
            }
        }
        catch { }
    }

    public void NavigateToSection(string tag)
    {
        if (!_isClosed) NavigateTo(tag);
    }

    private void OnNavPillClick(object sender, RoutedEventArgs e)
    {
        if (!_isClosed && sender is Button { Tag: string tag })
            NavigateTo(tag);
    }

    private void NavigateTo(string tag)
    {
        if (_isClosed) return;
        var oldIdx = _currentTag switch { "focus" => 1, "settings" => 2, _ => 0 };
        var newIdx = tag switch { "focus" => 1, "settings" => 2, _ => 0 };
        var isInitial = ContentFrame.Content is null ||
                        ContentFrame.CurrentSourcePageType is null ||
                        ContentFrame.CurrentSourcePageType == typeof(Page);

        _currentTag = tag;
        var pageType = tag switch
        {
            "focus" => typeof(FocusPage),
            "settings" => typeof(SettingsPage),
            _ => typeof(DashboardPage),
        };

        UpdateHeaderStatus();
        UpdateNavPillVisuals();
        if (ContentFrame.Content is null || ContentFrame.Content.GetType() != pageType || ContentFrame.CurrentSourcePageType != pageType)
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
            if (isInitial)
                ContentFrame.BackStack.Clear();
        }
    }

    private void UpdateNavPillVisuals()
    {
        if (_isClosed) return;
        var isDark = Content is FrameworkElement root ? root.ActualTheme == ElementTheme.Dark : _services.Theme.IsDark;
        var dictKey = isDark ? "Dark" : "Light";
        if (!Application.Current.Resources.ThemeDictionaries.TryGetValue(dictKey, out var obj) ||
            obj is not ResourceDictionary dict)
            return;

        var activeBg = dict["HeroGradientBrush"] as Brush;
        var activeBorder = dict["HeroBorderBrush"] as Brush;
        var activeFg = dict["HeroForegroundBrush"] as Brush;
        var inactiveFg = dict["SecondaryTextBrush"] as Brush;

        void Apply(Button btn, FontIcon icon, TextBlock text, bool isSelected)
        {
            btn.Background = isSelected ? activeBg : _transparentBrush;
            btn.BorderBrush = isSelected ? activeBorder : _transparentBrush;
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
        if (_isClosed) return;
        UpdateThemeToggleIcon(isDark);
        UpdateNavPillVisuals();
        UpdateHeaderStatus();
    }

    private void UpdateThemeToggleIcon(bool isDark)
    {
        if (_isClosed) return;
        ThemeToggleIcon.Glyph = isDark ? "\uE706" : "\uE708";
    }

    public void RefreshGreeting() => UpdateHeaderStatus();

    private void UpdateHeaderStatus()
    {
        if (_isClosed) return;
        var now = DateTime.Now;
        var greeting = AppSettings.FormatGreetingPrefix(now.Hour, _services.Settings.UserName);
        var sectionName = _currentTag switch
        {
            "focus" => "Focus Mode",
            "settings" => "Settings",
            _ => "Dashboard"
        };
        PageHeaderTitle.Text = greeting;
        GreetingSubtext.Text = $"{sectionName}  •  {now:ddd, MMM d}";

        if (_services.Focus.IsActive && _services.Focus.Current is { } session)
        {
            var left = session.IsPaused
                ? TimeSpan.FromSeconds(Math.Max(0, session.PausedRemainingSeconds))
                : session.EndsAt - DateTimeOffset.Now;
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;

            if (session.IsPaused)
            {
                HeaderStatusText.Text = $"Paused • {(int)left.TotalMinutes:00}:{left.Seconds:00}";
                StatusDot.Fill = (Brush)Application.Current.Resources["WarningBrush"];
                HeaderStatusText.Foreground = (Brush)Application.Current.Resources["WarningBrush"];
            }
            else if (session.IsEmergencyBreak)
            {
                HeaderStatusText.Text = $"Emergency 5m • {(int)left.TotalMinutes:00}:{left.Seconds:00}";
                StatusDot.Fill = (Brush)Application.Current.Resources["WarningBrush"];
                HeaderStatusText.Foreground = (Brush)Application.Current.Resources["WarningBrush"];
            }
            else
            {
                HeaderStatusText.Text = $"Focus ON • {(int)left.TotalMinutes:00}:{left.Seconds:00}";
                StatusDot.Fill = (Brush)Application.Current.Resources["SuccessBrush"];
                HeaderStatusText.Foreground = (Brush)Application.Current.Resources["SuccessBrush"];
            }
        }
        else
        {
            HeaderStatusText.Text = "Tracking active";
            StatusDot.Fill = (Brush)Application.Current.Resources["SuccessBrush"];
            HeaderStatusText.Foreground = (Brush)Application.Current.Resources["SecondaryTextBrush"];
        }
    }

    private void ApplyWindowIcons()
    {
        try
        {
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (!File.Exists(iconPath))
                return;

            AppWindow.SetIcon(iconPath);
            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            _bigIconHandle = LoadImageW(IntPtr.Zero, iconPath, IMAGE_ICON, 48, 48, LR_LOADFROMFILE);
            if (_bigIconHandle != IntPtr.Zero)
                SendMessageW(hwnd, WM_SETICON, (IntPtr)ICON_BIG, _bigIconHandle);

            _smallIconHandle = LoadImageW(IntPtr.Zero, iconPath, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
            if (_smallIconHandle != IntPtr.Zero)
                SendMessageW(hwnd, WM_SETICON, (IntPtr)ICON_SMALL, _smallIconHandle);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Failed to apply Alt+Tab window icon.", ex);
        }
    }

    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;
    private const uint WM_SETICON = 0x0080;
    private const int ICON_SMALL = 0;
    private const int ICON_BIG = 1;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImageW(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
