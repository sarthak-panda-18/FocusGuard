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
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 248, 250, 252);
            titleBar.ButtonHoverForegroundColor = Colors.White;
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(30, 255, 255, 255);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(50, 255, 255, 255);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 148, 163, 184);
        }
        else
        {
            titleBar.ButtonForegroundColor = Color.FromArgb(255, 15, 23, 42);
            titleBar.ButtonHoverForegroundColor = Colors.Black;
            titleBar.ButtonHoverBackgroundColor = Color.FromArgb(20, 15, 23, 42);
            titleBar.ButtonPressedBackgroundColor = Color.FromArgb(40, 15, 23, 42);
            titleBar.ButtonInactiveForegroundColor = Color.FromArgb(255, 100, 116, 139);
        }
    }
}
