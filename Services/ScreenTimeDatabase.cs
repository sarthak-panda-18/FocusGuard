using System.Globalization;
using System.Text;
using System.Text.Json;
using FocusGuard.Models;
using Microsoft.Data.Sqlite;
using Windows.Storage;

namespace FocusGuard.Services;

/// <summary>
/// Thread-safe local SQLite store for daily per-app usage, hourly totals, app metadata,
/// categories, daily limits, and 90-day retention pruning. All data stays on-device.
/// </summary>
public sealed class ScreenTimeDatabase
{
    private readonly object _gate = new();
    private readonly string _connectionString;

    public string DatabasePath { get; }

    public ScreenTimeDatabase(string? databasePath = null)
    {
        DatabasePath = databasePath ?? Path.Combine(ApplicationData.Current.LocalFolder.Path, "focusguard.db");
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Default,
        }.ToString();

        Initialize();
        if (databasePath is null)
            ImportLegacyJsonIfPresent();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 3000; PRAGMA cache_size = -512; PRAGMA temp_store = MEMORY;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    public void TrimMemory()
    {
        try
        {
            lock (_gate)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "PRAGMA shrink_memory;";
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();
        }
        catch { }
    }

    private void Initialize()
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                PRAGMA journal_mode = WAL;
                PRAGMA synchronous = NORMAL;
                PRAGMA busy_timeout = 3000;

                CREATE TABLE IF NOT EXISTS apps (
                    process_name TEXT PRIMARY KEY COLLATE NOCASE,
                    friendly_name TEXT NOT NULL,
                    exe_path TEXT NOT NULL DEFAULT '',
                    icon_path TEXT NOT NULL DEFAULT '',
                    category TEXT NOT NULL DEFAULT 'Other',
                    category_overridden INTEGER NOT NULL DEFAULT 0,
                    daily_limit_seconds INTEGER NULL
                );

                CREATE TABLE IF NOT EXISTS daily_usage (
                    usage_date TEXT NOT NULL,
                    process_name TEXT NOT NULL COLLATE NOCASE,
                    seconds INTEGER NOT NULL DEFAULT 0,
                    visit_count INTEGER NOT NULL DEFAULT 1,
                    PRIMARY KEY (usage_date, process_name)
                );

                CREATE INDEX IF NOT EXISTS ix_daily_usage_date ON daily_usage (usage_date);

                CREATE TABLE IF NOT EXISTS hourly_usage (
                    usage_date TEXT NOT NULL,
                    hour INTEGER NOT NULL,
                    seconds INTEGER NOT NULL DEFAULT 0,
                    PRIMARY KEY (usage_date, hour)
                );

                CREATE INDEX IF NOT EXISTS ix_hourly_usage_date ON hourly_usage (usage_date);

                CREATE TABLE IF NOT EXISTS category_limits (
                    category TEXT PRIMARY KEY,
                    daily_limit_seconds INTEGER NOT NULL
                );

                CREATE TABLE IF NOT EXISTS limit_lockouts (
                    usage_date TEXT NOT NULL,
                    process_name TEXT NOT NULL COLLATE NOCASE,
                    PRIMARY KEY (usage_date, process_name)
                );

                CREATE TABLE IF NOT EXISTS focus_sessions (
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    completed_date TEXT NOT NULL,
                    completed_at_utc TEXT NOT NULL,
                    duration_minutes INTEGER NOT NULL,
                    categories TEXT NOT NULL DEFAULT ''
                );

                CREATE INDEX IF NOT EXISTS ix_focus_sessions_date ON focus_sessions (completed_date);

                CREATE TABLE IF NOT EXISTS site_usage (
                    usage_date TEXT NOT NULL,
                    domain TEXT NOT NULL COLLATE NOCASE,
                    category TEXT NOT NULL DEFAULT 'Browsers',
                    seconds INTEGER NOT NULL DEFAULT 0,
                    visit_count INTEGER NOT NULL DEFAULT 1,
                    PRIMARY KEY (usage_date, domain)
                );

                CREATE INDEX IF NOT EXISTS ix_site_usage_date ON site_usage (usage_date);

                CREATE TABLE IF NOT EXISTS daily_metrics (
                    usage_date TEXT PRIMARY KEY,
                    unlocks INTEGER NOT NULL DEFAULT 0
                );
                """;
            cmd.ExecuteNonQuery();
            EnsureVisitCountColumn(conn, "daily_usage");
            EnsureVisitCountColumn(conn, "site_usage");
            RefreshBuiltInOtherCategories(conn);
        }
    }

    private static void EnsureVisitCountColumn(SqliteConnection conn, string tableName)
    {
        var hasVisitColumn = false;
        using (var pragma = conn.CreateCommand())
        {
            pragma.CommandText = $"PRAGMA table_info({tableName});";
            using var reader = pragma.ExecuteReader();
            while (reader.Read())
            {
                if (reader.GetString(1).Equals("visit_count", StringComparison.OrdinalIgnoreCase))
                {
                    hasVisitColumn = true;
                    break;
                }
            }
        }

        if (!hasVisitColumn)
        {
            using var alter = conn.CreateCommand();
            alter.CommandText = $"ALTER TABLE {tableName} ADD COLUMN visit_count INTEGER NOT NULL DEFAULT 1;";
            alter.ExecuteNonQuery();
        }
    }

    private static void RefreshBuiltInOtherCategories(SqliteConnection conn)
    {
        var updates = new List<(string Proc, AppCategory Category)>();
        using (var selectCmd = conn.CreateCommand())
        {
            selectCmd.CommandText = "SELECT process_name FROM apps WHERE category_overridden = 0 AND category = 'Other';";
            using var reader = selectCmd.ExecuteReader();
            while (reader.Read())
            {
                var proc = reader.GetString(0);
                var inferred = BuiltInCategoryMapper.InferCategory(proc);
                if (inferred != AppCategory.Other)
                    updates.Add((proc, inferred));
            }
        }

        if (updates.Count == 0) return;

        using var tx = conn.BeginTransaction();
        foreach (var (proc, cat) in updates)
        {
            using var updateCmd = conn.CreateCommand();
            updateCmd.Transaction = tx;
            updateCmd.CommandText = "UPDATE apps SET category = @cat WHERE process_name = @proc AND category_overridden = 0;";
            updateCmd.Parameters.AddWithValue("@cat", cat.ToString());
            updateCmd.Parameters.AddWithValue("@proc", proc);
            updateCmd.ExecuteNonQuery();
        }
        tx.Commit();
    }

    /// <summary>Migrates any pre-SQLite usage-yyyy-MM-dd.json files from LocalFolder once.</summary>
    private void ImportLegacyJsonIfPresent()
    {
        var folder = ApplicationData.Current.LocalFolder.Path;
        string[] files;
        try { files = Directory.GetFiles(folder, "usage-*.json"); }
        catch { return; }

        if (files.Length == 0) return;

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            foreach (var file in files)
            {
                var stem = Path.GetFileNameWithoutExtension(file);
                if (!DateOnly.TryParseExact(stem.AsSpan(6), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    continue;

                try
                {
                    var dict = JsonSerializer.Deserialize(File.ReadAllText(file), FocusGuardJsonContext.Default.DictionaryStringDouble);
                    if (dict is null) continue;

                    foreach (var (proc, secs) in dict)
                    {
                        var rounded = (int)Math.Round(secs);
                        if (rounded <= 0) continue;

                        UpsertAppInternal(conn, tx, new AppMetadataUpdate(
                            proc, proc, string.Empty, string.Empty, BuiltInCategoryMapper.InferCategory(proc)));
                        AddDailySecondsInternal(conn, tx, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), proc, rounded, 1);
                    }

                    File.Move(file, file + ".migrated", overwrite: true);
                }
                catch { /* skip corrupt legacy file */ }
            }

            tx.Commit();
        }
    }

    public void FlushBatch(
        DateOnly date,
        IReadOnlyDictionary<string, int> appDeltas,
        IReadOnlyDictionary<int, int> hourlyDeltas,
        IEnumerable<AppMetadataUpdate> metadataUpdates,
        IReadOnlyDictionary<string, (AppCategory Category, int Seconds)>? siteDeltas = null,
        IReadOnlyDictionary<string, int>? siteVisits = null,
        IReadOnlyDictionary<string, int>? appVisits = null)
    {
        if (appDeltas.Count == 0 && hourlyDeltas.Count == 0 && (siteDeltas is null || siteDeltas.Count == 0))
            return;

        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            foreach (var meta in metadataUpdates)
                UpsertAppInternal(conn, tx, meta);

            foreach (var (proc, delta) in appDeltas)
            {
                if (delta > 0)
                {
                    var visits = appVisits?.GetValueOrDefault(proc) ?? 0;
                    AddDailySecondsInternal(conn, tx, dateKey, proc, delta, visits);
                }
            }

            foreach (var (hour, delta) in hourlyDeltas)
            {
                if (delta > 0 && hour is >= 0 and <= 23)
                    AddHourlySecondsInternal(conn, tx, dateKey, hour, delta);
            }

            if (siteDeltas is not null)
            {
                foreach (var (domain, info) in siteDeltas)
                {
                    if (info.Seconds > 0)
                    {
                        var visits = siteVisits?.GetValueOrDefault(domain) ?? 0;
                        AddSiteSecondsInternal(conn, tx, dateKey, domain, info.Category, info.Seconds, visits);
                    }
                }
            }

            tx.Commit();
        }
    }

    public void UpdateAppIconPath(string processName, string iconPath)
    {
        if (string.IsNullOrWhiteSpace(processName) || string.IsNullOrWhiteSpace(iconPath))
            return;

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE apps SET icon_path = @icon WHERE process_name = @proc;";
            cmd.Parameters.AddWithValue("@icon", iconPath);
            cmd.Parameters.AddWithValue("@proc", processName);
            cmd.ExecuteNonQuery();
        }
    }

    public void PruneOlderThan(int retentionDays)
    {
        var cutoff = DateOnly.FromDateTime(DateTime.Now).AddDays(-Math.Max(1, retentionDays))
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    DELETE FROM daily_usage WHERE usage_date < @cutoff;
                    DELETE FROM hourly_usage WHERE usage_date < @cutoff;
                    DELETE FROM limit_lockouts WHERE usage_date < @cutoff;
                    DELETE FROM site_usage WHERE usage_date < @cutoff;
                    DELETE FROM daily_metrics WHERE usage_date < @cutoff;
                    """;
                cmd.Parameters.AddWithValue("@cutoff", cutoff);
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    public List<AppUsageRecord> GetDailyUsage(DateOnly date)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var list = new List<AppUsageRecord>();

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT d.process_name,
                       COALESCE(a.friendly_name, d.process_name),
                       COALESCE(a.exe_path, ''),
                       COALESCE(a.icon_path, ''),
                       COALESCE(a.category, 'Other'),
                       d.seconds,
                       a.daily_limit_seconds,
                       d.visit_count
                FROM daily_usage d
                LEFT JOIN apps a ON a.process_name = d.process_name
                WHERE d.usage_date = @date AND d.seconds > 0
                ORDER BY d.seconds DESC;
                """;
            cmd.Parameters.AddWithValue("@date", dateKey);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new AppUsageRecord(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    ParseCategory(reader.GetString(4)),
                    reader.GetInt32(5),
                    reader.IsDBNull(6) ? null : reader.GetInt32(6),
                    Math.Max(1, reader.GetInt32(7))));
            }
        }

        return list;
    }

    public List<DailyTotal> GetDailyTotals(DateOnly from, DateOnly to)
    {
        var fromKey = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toKey = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var map = new Dictionary<DateOnly, int>();

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT usage_date, SUM(seconds)
                FROM daily_usage
                WHERE usage_date BETWEEN @from AND @to
                GROUP BY usage_date;
                """;
            cmd.Parameters.AddWithValue("@from", fromKey);
            cmd.Parameters.AddWithValue("@to", toKey);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (DateOnly.TryParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    map[d] = reader.GetInt32(1);
            }
        }

        var result = new List<DailyTotal>();
        for (var d = from; d <= to; d = d.AddDays(1))
            result.Add(new DailyTotal(d, map.GetValueOrDefault(d)));

        return result;
    }

    public int[] GetHourlyUsage(DateOnly date)
    {
        var hours = new int[24];
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT hour, seconds FROM hourly_usage WHERE usage_date = @date;";
            cmd.Parameters.AddWithValue("@date", dateKey);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var h = reader.GetInt32(0);
                if (h is >= 0 and <= 23)
                    hours[h] = reader.GetInt32(1);
            }
        }

        return hours;
    }

    public List<AppInfo> GetAllApps()
    {
        var list = new List<AppInfo>();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT process_name, friendly_name, exe_path, icon_path, category, category_overridden, daily_limit_seconds
                FROM apps
                ORDER BY friendly_name COLLATE NOCASE ASC;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new AppInfo(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    ParseCategory(reader.GetString(4)),
                    reader.GetInt32(5) != 0,
                    reader.IsDBNull(6) ? null : reader.GetInt32(6)));
            }
        }
        return list;
    }

    public AppInfo? GetApp(string processName)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT process_name, friendly_name, exe_path, icon_path, category, category_overridden, daily_limit_seconds
                FROM apps WHERE process_name = @proc;
                """;
            cmd.Parameters.AddWithValue("@proc", processName);

            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;

            return new AppInfo(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                ParseCategory(reader.GetString(4)),
                reader.GetInt32(5) != 0,
                reader.IsDBNull(6) ? null : reader.GetInt32(6));
        }
    }

    public void SetAppCategory(string processName, AppCategory category, string? friendlyName = null, string? exePath = null, string? iconPath = null)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO apps (process_name, friendly_name, exe_path, icon_path, category, category_overridden)
                VALUES (@proc, @friendly, @exe, @icon, @cat, 1)
                ON CONFLICT(process_name) DO UPDATE SET
                    category = excluded.category,
                    category_overridden = 1,
                    friendly_name = CASE WHEN apps.friendly_name = apps.process_name THEN excluded.friendly_name ELSE apps.friendly_name END,
                    exe_path = CASE WHEN apps.exe_path = '' THEN excluded.exe_path ELSE apps.exe_path END,
                    icon_path = CASE WHEN apps.icon_path = '' THEN excluded.icon_path ELSE apps.icon_path END;
                """;
            cmd.Parameters.AddWithValue("@proc", processName);
            cmd.Parameters.AddWithValue("@friendly", string.IsNullOrWhiteSpace(friendlyName) ? processName : friendlyName);
            cmd.Parameters.AddWithValue("@exe", exePath ?? string.Empty);
            cmd.Parameters.AddWithValue("@icon", iconPath ?? string.Empty);
            cmd.Parameters.AddWithValue("@cat", category.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    public void SetAppDailyLimit(string processName, int? limitSeconds, string? friendlyName = null, string? exePath = null, string? iconPath = null)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO apps (process_name, friendly_name, exe_path, icon_path, category, daily_limit_seconds)
                VALUES (@proc, @friendly, @exe, @icon, @cat, @limit)
                ON CONFLICT(process_name) DO UPDATE SET
                    daily_limit_seconds = excluded.daily_limit_seconds,
                    friendly_name = CASE WHEN apps.friendly_name = apps.process_name THEN excluded.friendly_name ELSE apps.friendly_name END,
                    exe_path = CASE WHEN apps.exe_path = '' THEN excluded.exe_path ELSE apps.exe_path END,
                    icon_path = CASE WHEN apps.icon_path = '' THEN excluded.icon_path ELSE apps.icon_path END;
                """;
            cmd.Parameters.AddWithValue("@proc", processName);
            cmd.Parameters.AddWithValue("@friendly", string.IsNullOrWhiteSpace(friendlyName) ? processName : friendlyName);
            cmd.Parameters.AddWithValue("@exe", exePath ?? string.Empty);
            cmd.Parameters.AddWithValue("@icon", iconPath ?? string.Empty);
            cmd.Parameters.AddWithValue("@cat", BuiltInCategoryMapper.InferCategory(processName).ToString());
            cmd.Parameters.AddWithValue("@limit", limitSeconds is > 0 ? limitSeconds.Value : DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public List<AppInfo> GetAppsWithDailyLimits()
    {
        var list = new List<AppInfo>();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT process_name, friendly_name, exe_path, icon_path, category, category_overridden, daily_limit_seconds
                FROM apps
                WHERE daily_limit_seconds IS NOT NULL AND daily_limit_seconds > 0;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new AppInfo(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    ParseCategory(reader.GetString(4)),
                    reader.GetInt32(5) != 0,
                    reader.IsDBNull(6) ? null : reader.GetInt32(6)));
            }
        }
        return list;
    }

    public HashSet<string> GetLockedOutProcesses(DateOnly date)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT process_name FROM limit_lockouts WHERE usage_date = @date;";
            cmd.Parameters.AddWithValue("@date", dateKey);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                set.Add(reader.GetString(0));
        }
        return set;
    }

    public void MarkLockedOut(DateOnly date, string processName)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO limit_lockouts (usage_date, process_name)
                VALUES (@date, @proc);
                """;
            cmd.Parameters.AddWithValue("@date", dateKey);
            cmd.Parameters.AddWithValue("@proc", processName);
            cmd.ExecuteNonQuery();
        }
    }

    public void RecordCompletedFocusSession(
        DateOnly completedDate,
        DateTimeOffset completedAtUtc,
        int durationMinutes,
        string categories)
    {
        if (durationMinutes <= 0)
            return;

        var dateKey = completedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO focus_sessions (completed_date, completed_at_utc, duration_minutes, categories)
                VALUES (@date, @utc, @mins, @cats);
                """;
            cmd.Parameters.AddWithValue("@date", dateKey);
            cmd.Parameters.AddWithValue("@utc", completedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            cmd.Parameters.AddWithValue("@mins", durationMinutes);
            cmd.Parameters.AddWithValue("@cats", categories ?? string.Empty);
            cmd.ExecuteNonQuery();
        }
    }

    public FocusStreakStats GetFocusStreakStats(DateOnly today, int heatmapDays = 28)
    {
        var byDate = new Dictionary<DateOnly, (int Count, int Minutes)>();
        var totalSessions = 0;
        var totalMinutes = 0;

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT completed_date, COUNT(*), COALESCE(SUM(duration_minutes), 0)
                FROM focus_sessions
                GROUP BY completed_date;
                """;
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                if (!DateOnly.TryParseExact(reader.GetString(0), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    continue;

                var count = reader.GetInt32(1);
                var mins = reader.GetInt32(2);
                byDate[d] = (count, mins);
                totalSessions += count;
                totalMinutes += mins;
            }
        }

        // Chronological LeetCode + Streak Freeze calculation:
        // Every 7 consecutive days earns 1 Freeze (max 2 banked) that automatically bridges a 1-day gap.
        var sortedDates = byDate.Keys.OrderBy(x => x).ToList();
        var frozenDates = new HashSet<DateOnly>();
        var longestStreak = 0;
        var run = 0;
        var freezes = 0;
        DateOnly? prev = null;

        foreach (var d in sortedDates)
        {
            if (prev.HasValue)
            {
                var gapDays = d.DayNumber - prev.Value.DayNumber;
                if (gapDays == 1)
                {
                    run++;
                }
                else if (gapDays == 2 && freezes > 0)
                {
                    freezes--;
                    frozenDates.Add(prev.Value.AddDays(1));
                    run += 2; // bridged missed day + today
                }
                else
                {
                    run = 1;
                }
            }
            else
            {
                run = 1;
            }

            if (run > 0 && run % 7 == 0 && freezes < 2)
                freezes++;

            if (run > longestStreak)
                longestStreak = run;

            prev = d;
        }

        var completedToday = byDate.ContainsKey(today);
        var currentStreak = 0;
        var freezeUsedYesterday = false;

        if (prev.HasValue)
        {
            var daysSinceLast = today.DayNumber - prev.Value.DayNumber;
            if (daysSinceLast == 0 || daysSinceLast == 1)
            {
                currentStreak = run;
            }
            else if (daysSinceLast == 2 && freezes > 0)
            {
                // Yesterday missed, auto-saved by an earned Streak Freeze until end of today!
                freezes--;
                frozenDates.Add(today.AddDays(-1));
                freezeUsedYesterday = true;
                currentStreak = run + 1;
                if (currentStreak > longestStreak)
                    longestStreak = currentStreak;
            }
        }

        var daysCount = Math.Max(7, heatmapDays);
        var start = today.AddDays(-(daysCount - 1));
        var recent = new List<FocusStreakDay>(daysCount);
        for (var i = 0; i < daysCount; i++)
        {
            var d = start.AddDays(i);
            byDate.TryGetValue(d, out var stats);
            recent.Add(new FocusStreakDay(d, stats.Count, stats.Minutes, frozenDates.Contains(d)));
        }

        return new FocusStreakStats(
            currentStreak,
            longestStreak,
            totalSessions,
            totalMinutes,
            completedToday,
            freezes,
            freezeUsedYesterday,
            recent);
    }

    public void ClearAllHistory()
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var tx = conn.BeginTransaction();
            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    DELETE FROM daily_usage;
                    DELETE FROM hourly_usage;
                    DELETE FROM focus_sessions;
                    DELETE FROM limit_lockouts;
                    DELETE FROM site_usage;
                    DELETE FROM daily_metrics;
                    """;
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    public List<SiteUsageRecord> GetSiteUsage(DateOnly date)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var list = new List<SiteUsageRecord>();

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT domain, category, seconds, visit_count
                FROM site_usage
                WHERE usage_date = @date AND seconds > 0
                ORDER BY seconds DESC;
                """;
            cmd.Parameters.AddWithValue("@date", dateKey);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new SiteUsageRecord(
                    reader.GetString(0),
                    ParseCategory(reader.GetString(1)),
                    reader.GetInt32(2),
                    Math.Max(1, reader.GetInt32(3))));
            }
        }

        return list;
    }

    public void IncrementDailyUnlock(DateOnly date)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO daily_metrics (usage_date, unlocks)
                VALUES (@date, 1)
                ON CONFLICT(usage_date) DO UPDATE SET unlocks = unlocks + 1;
                """;
            cmd.Parameters.AddWithValue("@date", dateKey);
            cmd.ExecuteNonQuery();
        }
    }

    public int GetDailyUnlocks(DateOnly date)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT unlocks FROM daily_metrics WHERE usage_date = @date LIMIT 1;";
            cmd.Parameters.AddWithValue("@date", dateKey);
            var scalar = cmd.ExecuteScalar();
            return scalar is null or DBNull ? 0 : Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
        }
    }

    public void ClearLockout(DateOnly date, string processName)
    {
        var dateKey = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM limit_lockouts WHERE usage_date = @date AND process_name = @proc;";
            cmd.Parameters.AddWithValue("@date", dateKey);
            cmd.Parameters.AddWithValue("@proc", processName);
            cmd.ExecuteNonQuery();
        }
    }

    public Dictionary<AppCategory, int> GetCategoryDailyLimits()
    {
        var result = new Dictionary<AppCategory, int>();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT category, daily_limit_seconds FROM category_limits;";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result[ParseCategory(reader.GetString(0))] = reader.GetInt32(1);
        }
        return result;
    }

    public void SetCategoryDailyLimit(AppCategory category, int? limitSeconds)
    {
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            if (limitSeconds is > 0)
            {
                cmd.CommandText = """
                    INSERT INTO category_limits (category, daily_limit_seconds)
                    VALUES (@cat, @limit)
                    ON CONFLICT(category) DO UPDATE SET daily_limit_seconds = excluded.daily_limit_seconds;
                    """;
                cmd.Parameters.AddWithValue("@limit", limitSeconds.Value);
            }
            else
            {
                cmd.CommandText = "DELETE FROM category_limits WHERE category = @cat;";
            }
            cmd.Parameters.AddWithValue("@cat", category.ToString());
            cmd.ExecuteNonQuery();
        }
    }

    public async Task ExportCsvAsync(DateOnly from, DateOnly to, string outputPath)
    {
        var fromKey = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toKey = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var rows = new List<(string Date, string Friendly, string Proc, string Cat, int Seconds)>();

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT d.usage_date,
                       COALESCE(a.friendly_name, d.process_name),
                       d.process_name,
                       COALESCE(a.category, 'Other'),
                       d.seconds
                FROM daily_usage d
                LEFT JOIN apps a ON a.process_name = d.process_name
                WHERE d.usage_date BETWEEN @from AND @to AND d.seconds > 0
                ORDER BY d.usage_date DESC, d.seconds DESC;
                """;
            cmd.Parameters.AddWithValue("@from", fromKey);
            cmd.Parameters.AddWithValue("@to", toKey);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                rows.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetString(3),
                    reader.GetInt32(4)));
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine("Date,AppName,ProcessName,Category,Seconds,Duration");
        foreach (var r in rows)
        {
            sb.Append(CsvEscape(r.Date)).Append(',')
              .Append(CsvEscape(r.Friendly)).Append(',')
              .Append(CsvEscape(r.Proc)).Append(',')
              .Append(CsvEscape(r.Cat)).Append(',')
              .Append(r.Seconds).Append(',')
              .AppendLine(CsvEscape(FormatDuration(r.Seconds)));
        }

        await File.WriteAllTextAsync(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static void UpsertAppInternal(SqliteConnection conn, SqliteTransaction tx, AppMetadataUpdate meta)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO apps (process_name, friendly_name, exe_path, icon_path, category, category_overridden)
            VALUES (@proc, @friendly, @exe, @icon, @cat, 0)
            ON CONFLICT(process_name) DO UPDATE SET
                friendly_name = CASE WHEN excluded.friendly_name <> '' THEN excluded.friendly_name ELSE apps.friendly_name END,
                exe_path = CASE WHEN excluded.exe_path <> '' THEN excluded.exe_path ELSE apps.exe_path END,
                icon_path = CASE WHEN excluded.icon_path <> '' THEN excluded.icon_path ELSE apps.icon_path END,
                category = CASE WHEN apps.category_overridden = 0 THEN excluded.category ELSE apps.category END;
            """;
        cmd.Parameters.AddWithValue("@proc", meta.ProcessName);
        cmd.Parameters.AddWithValue("@friendly", meta.FriendlyName);
        cmd.Parameters.AddWithValue("@exe", meta.ExePath);
        cmd.Parameters.AddWithValue("@icon", meta.IconPath);
        cmd.Parameters.AddWithValue("@cat", meta.DefaultCategory.ToString());
        cmd.ExecuteNonQuery();
    }

    private static void AddDailySecondsInternal(SqliteConnection conn, SqliteTransaction tx, string dateKey, string proc, int delta, int visits)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO daily_usage (usage_date, process_name, seconds, visit_count)
            VALUES (@date, @proc, @delta, @visits)
            ON CONFLICT(usage_date, process_name) DO UPDATE SET
                seconds = seconds + excluded.seconds,
                visit_count = visit_count + excluded.visit_count;
            """;
        cmd.Parameters.AddWithValue("@date", dateKey);
        cmd.Parameters.AddWithValue("@proc", proc);
        cmd.Parameters.AddWithValue("@delta", delta);
        cmd.Parameters.AddWithValue("@visits", Math.Max(0, visits));
        cmd.ExecuteNonQuery();
    }

    private static void AddSiteSecondsInternal(SqliteConnection conn, SqliteTransaction tx, string dateKey, string domain, AppCategory category, int delta, int visits)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO site_usage (usage_date, domain, category, seconds, visit_count)
            VALUES (@date, @domain, @cat, @delta, @visits)
            ON CONFLICT(usage_date, domain) DO UPDATE SET
                seconds = seconds + excluded.seconds,
                visit_count = visit_count + excluded.visit_count,
                category = excluded.category;
            """;
        cmd.Parameters.AddWithValue("@date", dateKey);
        cmd.Parameters.AddWithValue("@domain", domain);
        cmd.Parameters.AddWithValue("@cat", category.ToString());
        cmd.Parameters.AddWithValue("@delta", delta);
        cmd.Parameters.AddWithValue("@visits", Math.Max(0, visits));
        cmd.ExecuteNonQuery();
    }

    private static void AddHourlySecondsInternal(SqliteConnection conn, SqliteTransaction tx, string dateKey, int hour, int delta)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO hourly_usage (usage_date, hour, seconds)
            VALUES (@date, @hour, @delta)
            ON CONFLICT(usage_date, hour) DO UPDATE SET
                seconds = seconds + excluded.seconds;
            """;
        cmd.Parameters.AddWithValue("@date", dateKey);
        cmd.Parameters.AddWithValue("@hour", hour);
        cmd.Parameters.AddWithValue("@delta", delta);
        cmd.ExecuteNonQuery();
    }

    private static AppCategory ParseCategory(string value) =>
        Enum.TryParse<AppCategory>(value, ignoreCase: true, out var cat) ? cat : AppCategory.Other;

    private static string CsvEscape(string value)
    {
        if (value.IndexOfAny([',', '"', '\r', '\n']) < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static string FormatDuration(int totalSeconds)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, totalSeconds));
        if (t.TotalHours >= 1)
            return $"{(int)t.TotalHours}h {t.Minutes}m {t.Seconds}s";
        if (t.Minutes > 0)
            return $"{t.Minutes}m {t.Seconds}s";
        return $"{t.Seconds}s";
    }
}
