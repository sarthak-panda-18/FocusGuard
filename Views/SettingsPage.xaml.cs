using FocusGuard.Services;
using FocusGuard.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WinRT.Interop;

namespace FocusGuard.Views;

public sealed partial class SettingsPage : Page
{
    public SettingsViewModel ViewModel { get; private set; } = null!;
    private bool _motionWired;

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += OnPageLoaded;
    }

    private void OnPageLoaded(object sender, RoutedEventArgs e)
    {
        UIElement[] cards = [AppearanceCard, StartupCard, WellnessCard, PrivacyCard, UpdatesCard];
        UiMotion.AnimateEntrance(cards, staggerMs: 50);

        if (_motionWired) return;
        _motionWired = true;
        foreach (var card in cards)
        {
            if (card is FrameworkElement fe)
                UiMotion.AttachInteractiveHover(fe, hoverScale: 1.008f, hoverLiftY: -1.5f);
        }
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (e.Parameter is not AppServices services) return;

        ViewModel = new SettingsViewModel(services);
        Bindings.Update();
        await ViewModel.LoadStartupAsync();
    }

    private async void OnExportCsvClick(object sender, RoutedEventArgs e)
    {
        var window = App.CurrentApp.MainWindowInstance;
        if (window is null) return;
        await ViewModel.ExportCsvAsync(WindowNative.GetWindowHandle(window));
    }

    private async void OnClearHistoryClick(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "Clear all history?",
            Content = "This permanently deletes all local screen-time history and Focus Streak records on this PC.",
            PrimaryButtonText = "Clear history",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            ViewModel.ClearAllHistory();
    }

    private async void OnPrivacyPolicyClick(object sender, RoutedEventArgs e)
    {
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

        await dialog.ShowAsync();
    }

    private async void OnCheckForUpdatesClick(object sender, RoutedEventArgs e)
    {
        var window = App.CurrentApp.MainWindowInstance;
        if (window is null) return;
        await ViewModel.CheckForUpdatesAsync(WindowNative.GetWindowHandle(window));
    }

    private async void OnOpenStoreClick(object sender, RoutedEventArgs e)
    {
        await ViewModel.OpenStoreListingAsync();
    }
}
