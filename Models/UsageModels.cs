namespace FocusGuard.Models;

public sealed record AppInfo(
    string ProcessName,
    string FriendlyName,
    string ExePath,
    string IconPath,
    AppCategory Category,
    bool CategoryOverridden,
    int? DailyLimitSeconds);

public sealed record AppUsageRecord(
    string ProcessName,
    string FriendlyName,
    string ExePath,
    string IconPath,
    AppCategory Category,
    int Seconds,
    int? DailyLimitSeconds,
    int Visits = 1);

public sealed record DailyTotal(DateOnly Date, int TotalSeconds);

public sealed record CategoryTotal(AppCategory Category, int TotalSeconds);

public sealed record SiteUsageRecord(
    string Domain,
    AppCategory Category,
    int Seconds,
    int Visits = 1);

public sealed record AppMetadataUpdate(
    string ProcessName,
    string FriendlyName,
    string ExePath,
    string IconPath,
    AppCategory DefaultCategory);

public sealed record FocusStreakDay(DateOnly Date, int SessionsCount, int MinutesTotal, bool UsedFreeze = false);

public sealed record FocusStreakStats(
    int CurrentStreak,
    int LongestStreak,
    int TotalSessions,
    int TotalMinutes,
    bool CompletedToday,
    int AvailableFreezes,
    bool FreezeUsedYesterday,
    IReadOnlyList<FocusStreakDay> RecentDays);
