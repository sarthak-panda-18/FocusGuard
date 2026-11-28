namespace FocusGuard.Services;

/// <summary>Application-wide singleton container shared by background tracking, tray icon, and UI.</summary>
public sealed class AppServices : IDisposable
{
    public AppSettings Settings { get; }
    public ThemeService Theme { get; }
    public ScreenTimeDatabase Database { get; }
    public AppMetadataService Metadata { get; }
    public SystemActivityMonitor ActivityMonitor { get; }
    public FocusController Focus { get; }
    public ScreenTimeTracker Tracker { get; }
    public StartupTaskService Startup { get; }

    public AppServices()
    {
        Settings = new AppSettings();
        Theme = new ThemeService(Settings);
        Database = new ScreenTimeDatabase();
        Metadata = new AppMetadataService();
        ActivityMonitor = new SystemActivityMonitor();
        Focus = new FocusController(Database, Settings);
        Tracker = new ScreenTimeTracker(Database, Metadata, ActivityMonitor, Settings);
        Startup = new StartupTaskService();
    }

    public void Dispose()
    {
        Tracker.Dispose();
    }
}
