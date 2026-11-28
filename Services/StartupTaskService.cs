using Windows.ApplicationModel;

namespace FocusGuard.Services;

/// <summary>Store-compliant wrapper around uap5:StartupTask declared in Package.appxmanifest.</summary>
public sealed class StartupTaskService
{
    public const string TaskId = "FocusGuardStartup";

    public async Task<StartupTaskState> GetStateAsync()
    {
        var task = await StartupTask.GetAsync(TaskId);
        return task.State;
    }

    public async Task<StartupTaskState> SetEnabledAsync(bool enable)
    {
        var task = await StartupTask.GetAsync(TaskId);
        if (enable)
            return await task.RequestEnableAsync();

        task.Disable();
        return task.State;
    }
}
