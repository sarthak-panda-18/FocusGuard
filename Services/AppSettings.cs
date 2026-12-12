using Windows.Storage;

namespace FocusGuard.Services;

/// <summary>Persists user preferences in MSIX ApplicationData.Current.LocalSettings.</summary>
public sealed class AppSettings
{
    private const string IdleTimeoutKey = "Settings.IdleTimeoutSecondsV2";
    private const string RetentionDaysKey = "Settings.RetentionDays";
    private const string MinimizeToTrayKey = "Settings.MinimizeToTrayOnClose";
    private const string ThemeModeKey = "Settings.ThemeMode";
    private const string MuteIntroSoundKey = "Settings.MuteIntroSound";
    private const string CustomDomainsKey = "Focus.CustomBlockedDomains";
    private const string CustomAppsKey = "Focus.CustomBlockedApps";
    private const string PomodoroEnabledKey = "Focus.PomodoroEnabled";
    private const string PomodoroWorkKey = "Focus.PomodoroWorkMinutes";
    private const string PomodoroBreakKey = "Focus.PomodoroBreakMinutes";
    private const string ScheduleEnabledKey = "Focus.ScheduleEnabled";
    private const string ScheduleStartHourKey = "Focus.ScheduleStartHour";
    private const string ScheduleEndHourKey = "Focus.ScheduleEndHour";
    private const string ScheduleWeekdaysOnlyKey = "Focus.ScheduleWeekdaysOnly";
    private const string EyeBreakEnabledKey = "Wellness.EyeBreakEnabled";
    private const string EyeBreakIntervalKey = "Wellness.EyeBreakIntervalMinutes";
    private const string HydrationBreakEnabledKey = "Wellness.HydrationBreakEnabled";
    private const string HydrationBreakIntervalKey = "Wellness.HydrationBreakIntervalMinutes";
    private const string DailyFocusGoalKey = "Dashboard.DailyFocusGoalMinutes";
    private const string ShowFloatingWidgetKey = "Widget.ShowFloatingWidget";
    private const string StudyYouTubeEnabledKey = "Focus.StudyYouTubeEnabled";
    private const string StudyYouTubeFieldsKey = "Focus.StudyYouTubeFields";
    private const string StudyYouTubeTopicsKey = "Focus.StudyYouTubeTopics";
    private const string BlockSocialKey = "Focus.BlockSocial";
    private const string BlockAdultKey = "Focus.BlockAdult";
    private const string BlockGamblingKey = "Focus.BlockGambling";
    private const string BlockAppsKey = "Focus.BlockApps";
    private const string StrictModeKey = "Focus.StrictMode";
    private const string SelectedMinutesKey = "Focus.SelectedMinutes";
    private const string HasInitializedStartupKey = "Settings.HasInitializedStartup";
    private const string LastSeenAppVersionKey = "Updates.LastSeenAppVersion";
    private const string DismissedUpdateVersionKey = "Updates.DismissedUpdateVersion";
    private const string UserNameKey = "Profile.UserName";

    private static ApplicationDataContainer Values => ApplicationData.Current.LocalSettings;

    public string ThemeMode
    {
        get => Values.Values.TryGetValue(ThemeModeKey, out var raw) && raw is string s && s is "Light" or "Dark" or "System"
            ? s
            : "System";
        set => Values.Values[ThemeModeKey] = value is "Light" or "Dark" or "System" ? value : "System";
    }

    public int IdleTimeoutSeconds
    {
        get => GetInt(IdleTimeoutKey, 0, 0, 3600);
        set => Values.Values[IdleTimeoutKey] = value <= 0 ? 0 : Math.Clamp(value, 30, 3600);
    }

    public int RetentionDays
    {
        get => GetInt(RetentionDaysKey, 90, 7, 365);
        set => Values.Values[RetentionDaysKey] = Math.Clamp(value, 7, 365);
    }

    public bool MinimizeToTrayOnClose
    {
        get => GetBool(MinimizeToTrayKey, true);
        set => Values.Values[MinimizeToTrayKey] = value;
    }

    public bool MuteIntroSound
    {
        get => GetBool(MuteIntroSoundKey, false);
        set => Values.Values[MuteIntroSoundKey] = value;
    }

    public string CustomBlockedDomains
    {
        get => GetString(CustomDomainsKey);
        set => Values.Values[CustomDomainsKey] = value ?? string.Empty;
    }

    public string CustomBlockedApps
    {
        get => GetString(CustomAppsKey);
        set => Values.Values[CustomAppsKey] = value ?? string.Empty;
    }

    public bool PomodoroEnabled
    {
        get => GetBool(PomodoroEnabledKey, false);
        set => Values.Values[PomodoroEnabledKey] = value;
    }

    public int PomodoroWorkMinutes
    {
        get => GetInt(PomodoroWorkKey, 25, 1, 100_000);
        set => Values.Values[PomodoroWorkKey] = Math.Clamp(value, 1, 100_000);
    }

    public int PomodoroBreakMinutes
    {
        get => GetInt(PomodoroBreakKey, 5, 1, 1440);
        set => Values.Values[PomodoroBreakKey] = Math.Clamp(value, 1, 1440);
    }

    public bool ScheduleEnabled
    {
        get => GetBool(ScheduleEnabledKey, false);
        set => Values.Values[ScheduleEnabledKey] = value;
    }

    public int ScheduleStartHour
    {
        get => GetInt(ScheduleStartHourKey, 9, 0, 23);
        set => Values.Values[ScheduleStartHourKey] = Math.Clamp(value, 0, 23);
    }

    public int ScheduleEndHour
    {
        get => GetInt(ScheduleEndHourKey, 17, 0, 23);
        set => Values.Values[ScheduleEndHourKey] = Math.Clamp(value, 0, 23);
    }

    public bool ScheduleWeekdaysOnly
    {
        get => GetBool(ScheduleWeekdaysOnlyKey, true);
        set => Values.Values[ScheduleWeekdaysOnlyKey] = value;
    }

    public bool EyeBreakEnabled
    {
        get => GetBool(EyeBreakEnabledKey, true);
        set => Values.Values[EyeBreakEnabledKey] = value;
    }

    public int EyeBreakIntervalMinutes
    {
        get => GetInt(EyeBreakIntervalKey, 20, 10, 90);
        set => Values.Values[EyeBreakIntervalKey] = Math.Clamp(value, 10, 90);
    }

    public bool HydrationBreakEnabled
    {
        get => GetBool(HydrationBreakEnabledKey, true);
        set => Values.Values[HydrationBreakEnabledKey] = value;
    }

    public int HydrationBreakIntervalMinutes
    {
        get => GetInt(HydrationBreakIntervalKey, 45, 15, 180);
        set => Values.Values[HydrationBreakIntervalKey] = Math.Clamp(value, 15, 180);
    }

    public int DailyFocusGoalMinutes
    {
        get => GetInt(DailyFocusGoalKey, 240, 30, 720);
        set => Values.Values[DailyFocusGoalKey] = Math.Clamp(value, 30, 720);
    }

    public bool ShowFloatingWidget
    {
        get => GetBool(ShowFloatingWidgetKey, false);
        set => Values.Values[ShowFloatingWidgetKey] = value;
    }

    public bool StudyYouTubeEnabled
    {
        get => GetBool(StudyYouTubeEnabledKey, false);
        set => Values.Values[StudyYouTubeEnabledKey] = value;
    }

    public string StudyYouTubeFields
    {
        get => GetString(StudyYouTubeFieldsKey);
        set => Values.Values[StudyYouTubeFieldsKey] = value ?? string.Empty;
    }

    public string StudyYouTubeTopics
    {
        get => GetString(StudyYouTubeTopicsKey);
        set => Values.Values[StudyYouTubeTopicsKey] = value ?? string.Empty;
    }

    public bool BlockSocialEnabled
    {
        get => GetBool(BlockSocialKey, true);
        set => Values.Values[BlockSocialKey] = value;
    }

    public bool BlockAdultEnabled
    {
        get => GetBool(BlockAdultKey, true);
        set => Values.Values[BlockAdultKey] = value;
    }

    public bool BlockGamblingEnabled
    {
        get => GetBool(BlockGamblingKey, true);
        set => Values.Values[BlockGamblingKey] = value;
    }

    public bool BlockAppsEnabled
    {
        get => GetBool(BlockAppsKey, true);
        set => Values.Values[BlockAppsKey] = value;
    }

    public bool StrictModeEnabled
    {
        get => GetBool(StrictModeKey, false);
        set => Values.Values[StrictModeKey] = value;
    }

    public int SelectedFocusMinutes
    {
        get => GetInt(SelectedMinutesKey, 45, 1, 100_000);
        set => Values.Values[SelectedMinutesKey] = Math.Clamp(value, 1, 100_000);
    }

    public bool HasInitializedStartup
    {
        get => GetBool(HasInitializedStartupKey, false);
        set => Values.Values[HasInitializedStartupKey] = value;
    }

    public string LastSeenAppVersion
    {
        get => GetString(LastSeenAppVersionKey);
        set => Values.Values[LastSeenAppVersionKey] = value ?? string.Empty;
    }

    public string DismissedUpdateVersion
    {
        get => GetString(DismissedUpdateVersionKey);
        set => Values.Values[DismissedUpdateVersionKey] = value ?? string.Empty;
    }

    public string UserName
    {
        get => GetString(UserNameKey);
        set
        {
            var clean = (value ?? string.Empty).Trim();
            if (clean.Length > 40) clean = clean[..40].Trim();
            Values.Values[UserNameKey] = clean;
        }
    }

    public static string FormatGreetingPrefix(int hour, string? userName)
    {
        var baseGreeting = hour switch
        {
            < 12 => "Good morning",
            < 17 => "Good afternoon",
            _ => "Good evening"
        };
        var clean = userName?.Trim();
        return string.IsNullOrEmpty(clean) ? baseGreeting : $"{baseGreeting}, {clean}";
    }

    public string[] GetStudyFieldList()
    {
        return StudyYouTubeFields
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string[] GetStudyTopicList()
    {
        var customTopics = StudyYouTubeTopics
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().ToLowerInvariant())
            .Where(s => s.Length >= 2);

        var selectedFields = GetStudyFieldList();
        var fieldSubjects = selectedFields.Length > 0
            ? StudyCatalog.GetSubjectsForFields(selectedFields).Select(s => s.ToLowerInvariant())
            : Enumerable.Empty<string>();

        return customTopics
            .Concat(fieldSubjects)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string[] GetCustomDomainList()
    {
        return CustomBlockedDomains
            .Split([',', ';', '\r', '\n', ' '], StringSplitOptions.RemoveEmptyEntries)
            .Select(raw =>
            {
                var s = raw.Trim().ToLowerInvariant();
                if (s.StartsWith("https://")) s = s[8..];
                else if (s.StartsWith("http://")) s = s[7..];
                var slash = s.IndexOf('/');
                if (slash >= 0) s = s[..slash];
                if (s.StartsWith("www.")) s = s[4..];
                return s;
            })
            .Where(s => s.Contains('.') && s.Length >= 4)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public string[] GetCustomAppList()
    {
        return CustomBlockedApps
            .Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(raw =>
            {
                var s = raw.Trim();
                if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    s = s[..^4];
                return s.Trim();
            })
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static string GetString(string key) =>
        Values.Values.TryGetValue(key, out var raw) && raw is string s ? s : string.Empty;

    private static int GetInt(string key, int fallback, int min, int max)
    {
        if (Values.Values.TryGetValue(key, out var raw) && raw is int v)
            return Math.Clamp(v, min, max);
        return fallback;
    }

    private static bool GetBool(string key, bool fallback)
    {
        if (Values.Values.TryGetValue(key, out var raw) && raw is bool b)
            return b;
        return fallback;
    }
}
