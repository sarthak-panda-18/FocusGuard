using System.ComponentModel;
using System.Diagnostics;

namespace FocusGuard.Services;

/// <summary>
/// Provides elevation status checks and fallback relaunch via the packaged execution alias.
/// Primary elevation is handled natively by Windows via <c>rescap:allowElevation</c> in
/// Package.appxmanifest and <c>requireAdministrator</c> in app.manifest so UAC displays
/// FocusGuard's own icon and application name.
/// </summary>
public static class ElevationService
{
    public const string ElevateTriedArg = "--elevate-tried";

    private static string AliasPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft",
        "WindowsApps",
        "focusguard.exe");

    public static bool AlreadyTriedThisLaunch =>
        Environment.GetCommandLineArgs().Contains(ElevateTriedArg, StringComparer.OrdinalIgnoreCase);

    public static bool TryRelaunchElevated(bool force = false)
    {
        if (HostsBlocker.IsAdministrator())
            return false;

        if (!force && AlreadyTriedThisLaunch)
            return false;

        var alias = AliasPath;
        if (!File.Exists(alias))
            return false;

        try
        {
            // Launch without Verb="runas": Windows honors requireAdministrator + allowElevation
            // from the package manifest and shows FocusGuard's own UAC prompt directly.
            var psi = new ProcessStartInfo(alias)
            {
                Arguments = ElevateTriedArg,
                UseShellExecute = true,
            };

            using var proc = Process.Start(psi);
            return proc is not null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            // User declined the UAC prompt.
            return false;
        }
        catch
        {
            return false;
        }
    }
}
