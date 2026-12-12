using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.UI;

namespace FocusGuard.Services;

public enum AppThemeMode
{
    System,
    Light,
    Dark
}

/// <summary>Applies and persists Light/Dark/System theme and syncs WinUI 3 titlebar button colors.</summary>
public sealed class ThemeService
{
    private readonly AppSettings _settings;
    private Window? _window;

    public event Action<bool>? ThemeChanged;

    public AppThemeMode CurrentMode { get; private set; }
    public bool IsDark { get; private set; }

    public ThemeService(AppSettings settings)
    {
        _settings = settings;
        CurrentMode = Enum.TryParse<AppThemeMode>(_settings.ThemeMode, out var m) ? m : AppThemeMode.System;
    }

    public void Attach(Window window)
    {
        _window = window;
        window.SystemBackdrop = null;
        if (window.Content is FrameworkElement root)
        {
            root.ActualThemeChanged += (_, _) => UpdateResolvedTheme();
        }
        Apply(CurrentMode);
    }

    public void SetTheme(AppThemeMode mode)
    {
        CurrentMode = mode;
        _settings.ThemeMode = mode.ToString();
        Apply(mode);
    }

    public void ToggleLightDark()
    {
        SetTheme(IsDark ? AppThemeMode.Light : AppThemeMode.Dark);
    }

    private void Apply(AppThemeMode mode)
    {
        if (_window?.Content is not FrameworkElement root) return;

        root.RequestedTheme = mode switch
        {
            AppThemeMode.Light => ElementTheme.Light,
            AppThemeMode.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        UpdateResolvedTheme();
    }

    private void UpdateResolvedTheme()
    {
        if (_window?.Content is not FrameworkElement root) return;
        IsDark = root.ActualTheme == ElementTheme.Dark;
        ApplyTitleBarColors(IsDark);
        ThemeChanged?.Invoke(IsDark);
    }

    private void ApplyTitleBarColors(bool dark)
    {
        if (_window is null || !AppWindowTitleBar.IsCustomizationSupported()) return;

        var titleBar = _window.AppWindow.TitleBar;
        titleBar.ExtendsContentIntoTitleBar = true;
        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;

        if (dark)
        {
            titleBar.BackgroundColor = Color.FromArgb(255, 14, 10, 8);
            titleBar.InactiveBackgroundColor = Color.FromArgb(255, 14, 10, 8);
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 246, 238, 232);
            titleBar.ButtonHoverForegroundColor = Color.FromArgb(255, 255, 138, 31);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(32, 255, 138, 31);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(52, 194, 65, 12);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 168, 151, 139);
        }
        else
        {
            titleBar.BackgroundColor = Color.FromArgb(255, 255, 247, 240);
            titleBar.InactiveBackgroundColor = Color.FromArgb(255, 255, 247, 240);
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 42, 24, 16);
            titleBar.ButtonHoverForegroundColor = Color.FromArgb(255, 234, 88, 12);
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(24, 234, 88, 12);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(44, 234, 88, 12);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 122, 101, 88);
        }
    }
}
