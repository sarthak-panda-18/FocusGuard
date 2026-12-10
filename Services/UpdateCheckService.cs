using System.Reflection;
using System.Text.Json;
using Windows.ApplicationModel;
using Windows.Services.Store;

namespace FocusGuard.Services;

public sealed record RemoteVersionInfo(string Version, string Headline, string[] Highlights);

public sealed record AvailableReleaseInfo(
    string Version,
    string Headline,
    IReadOnlyList<string> Highlights,
    IReadOnlyList<StorePackageUpdate>? StoreUpdates);

/// <summary>
/// Checks Microsoft Store (via StoreContext) and the hosted version manifest for newly
/// released Focus-Guard updates so the app can show a clean in-app popup when a new build ships.
/// </summary>
public static class UpdateCheckService
{
    public const string StoreProductId = "9NT95FD2SQLJ";
    private const string RemoteVersionUrl = "https://sarthak-panda-18.github.io/FocusGuard/version.json";

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    static UpdateCheckService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("FocusGuard/1.1");
    }

    public static Version GetInstalledVersion()
    {
        try
        {
            var v = Package.Current.Id.Version;
            return new Version(v.Major, v.Minor, v.Build, v.Revision);
        }
        catch
        {
            return Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 1, 5, 0);
        }
    }

    public static string GetInstalledVersionString() => GetInstalledVersion().ToString(4);

    public static async Task<AvailableReleaseInfo?> CheckForNewReleaseAsync()
    {
        var installed = GetInstalledVersion();
        IReadOnlyList<StorePackageUpdate>? storeUpdates = null;

        try
        {
            var context = StoreContext.GetDefault();
            var updates = await context.GetAppAndOptionalStorePackageUpdatesAsync();
            if (updates is { Count: > 0 })
                storeUpdates = updates;
        }
        catch
        {
            // Expected on sideloaded/unpackaged dev builds or offline devices.
        }

        RemoteVersionInfo? remote = null;
        try
        {
            var json = await Http.GetStringAsync(RemoteVersionUrl).ConfigureAwait(false);
            remote = JsonSerializer.Deserialize(json, FocusGuardJsonContext.Default.RemoteVersionInfo);
        }
        catch
        {
            // Network optional; silently skip remote check when offline.
        }

        if (remote is not null &&
            Version.TryParse(remote.Version?.Trim().TrimStart('v', 'V'), out var remoteVer) &&
            remoteVer > installed)
        {
            return new AvailableReleaseInfo(
                remoteVer.ToString(4),
                string.IsNullOrWhiteSpace(remote.Headline) ? "A new Focus-Guard update is available." : remote.Headline,
                remote.Highlights ?? [],
                storeUpdates);
        }

        if (storeUpdates is { Count: > 0 })
        {
            return new AvailableReleaseInfo(
                "store-update",
                "A newer Focus-Guard update is ready in Microsoft Store.",
                ["• Open Microsoft Store or install directly to get the latest fixes and tracking improvements."],
                storeUpdates);
        }

        return null;
    }
}
