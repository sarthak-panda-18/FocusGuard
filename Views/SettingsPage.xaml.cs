using FocusGuard.Services;
using FocusGuard.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WinRT.Interop;

namespace FocusGuard.Views;

public sealed partial class SettingsPage : Page
{
    private bool _isActive;

    public SettingsViewModel ViewModel { get; private set; } = null!;

    public SettingsPage()
    {
        InitializeComponent();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AppServices services) return;

        _isActive = true;
        ViewModel = new SettingsViewModel(services);
        Bindings.Update();
        try
        {
            await ViewModel.LoadStartupAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Settings LoadStartupAsync failed.", ex);
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _isActive = false;
        ViewModel?.Dispose();
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = App.CurrentApp.MainWindowInstance;
            if (!_isActive || window is null || window.IsWindowClosed) return;
            await ViewModel.ExportCsvAsync(WindowNative.GetWindowHandle(window));
        }
        catch (Exception ex)
        {
            AppLogger.Warn("CSV export failed.", ex);
        }
    }

    private async void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_isActive || XamlRoot is null) return;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "Clear all history?",
                Content = "This permanently deletes all local screen-time history and Focus Streak records on this PC.",
                PrimaryButtonText = "Clear history",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close
            };

            if (await App.CurrentApp.ShowContentDialogSafeAsync(dialog) == ContentDialogResult.Primary && _isActive)
                ViewModel.ClearAllHistory();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Clear history dialog failed.", ex);
        }
    }

    private async void OnPrivacyPolicyClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!_isActive || XamlRoot is null) return;
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "FocusGuard Privacy Policy",
                CloseButtonText = "Close",
                Content = new ScrollViewer
                {
                    MaxHeight = 360,
                    Content = new TextBlock
                    {
                        TextWrapping = TextWrapping.Wrap,
                        Text =
                            "All personal screen-time usage data, app categories, and Focus Streak history stay strictly on your local Windows device inside FocusGuard's local SQLite database.\n\n" +
                            "• Zero account, zero telemetry, zero ads, and zero cloud uploads.\n" +
                            "• Network access is used read-only to download open-source StevenBlack hosts domain blocklists from GitHub when updating blocklists.\n" +
                            "• Window titles are inspected in memory only during active Focus Mode sessions to close blocked browser tabs and Microsoft Store social apps.\n" +
                            "• You can export your history to CSV or delete all local data anytime from Settings."
                    }
                }
            };

            await App.CurrentApp.ShowContentDialogSafeAsync(dialog);
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Privacy policy dialog failed.", ex);
        }
    }

    private async void OnCheckForUpdatesClick(object sender, RoutedEventArgs e)
    {
        try
        {
            var window = App.CurrentApp.MainWindowInstance;
            if (!_isActive || window is null || window.IsWindowClosed) return;
            await ViewModel.CheckForUpdatesAsync(WindowNative.GetWindowHandle(window));
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Update check handler failed.", ex);
        }
    }

    private async void OnOpenStoreClick(object sender, RoutedEventArgs e)
    {
        try
        {
            await ViewModel.OpenStoreListingAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Open Store handler failed.", ex);
        }
    }
}
