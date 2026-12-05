namespace FocusGuard.Services;

/// <summary>
/// Reports runtime privilege status without triggering UAC self-elevation.
/// Focus-Guard operates strictly unelevated (asInvoker) to comply with Store guidelines.
/// </summary>
public static class ElevationService
{
    public static bool IsElevated => HostsBlocker.IsAdministrator();
}
