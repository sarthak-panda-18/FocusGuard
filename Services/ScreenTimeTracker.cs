using System.Runtime.InteropServices;
using FocusGuard.Models;

namespace FocusGuard.Services;

/// <summary>
/// Background screen-time engine: polls the active foreground app every second, filters out
/// idle time, locked sessions, and PC sleep, batches writes to SQLite, prunes data older than
/// retention days, and checks per-app / per-category daily limits.
/// </summary>
public sealed class ScreenTimeTracker : IDisposable
{
    private const int BatchFlushSeconds = 10;
    private const int MaxExpectedTickGapSeconds = 5;

    private readonly object _pendingGate = new();
    private readonly Dictionary<string, int> _pendingApps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, int> _pendingHours = new();
    private readonly Dictionary<string, AppMetadataUpdate> _pendingMeta = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (AppCategory Category, int Seconds)> _pendingSites = new(StringComparer.OrdinalIgnoreCase);

    private readonly ScreenTimeDatabase _db;
    private readonly AppMetadataService _metadata;
    private readonly BrowserSiteTracker _siteTracker;
    private readonly SystemActivityMonitor _activity;
    private readonly AppSettings _settings;

    private DateOnly _currentDay = DateOnly.FromDateTime(DateTime.Now);
    private DateTimeOffset _lastTickUtc = DateTimeOffset.UtcNow;
    private int _ticksSinceFlush;
    private bool _disposed;
    private readonly object _flushGate = new();

    public bool IsLocked => _activity.IsSessionLocked;
    public bool IsSuspended => _activity.IsSystemSuspended;
    public double CurrentIdleSeconds => IdleSeconds();
    private bool PassesIdleCheck => _settings.IdleTimeoutSeconds <= 0 || CurrentIdleSeconds < _settings.IdleTimeoutSeconds;
    public bool IsCounting => !IsLocked && !IsSuspended && PassesIdleCheck;

    public event Action? DataChanged;

    public ScreenTimeTracker(
        ScreenTimeDatabase db,
        AppMetadataService metadata,
        BrowserSiteTracker siteTracker,
        SystemActivityMonitor activity,
        AppSettings settings)
    {
        _db = db;
        _metadata = metadata;
        _siteTracker = siteTracker;
        _activity = activity;
        _settings = settings;

        _activity.StateChanged += OnSystemActivityChanged;
        _activity.SessionUnlocked += OnSessionUnlocked;
        _activity.SessionEnding += Flush;
        _db.PruneOlderThan(_settings.RetentionDays);
    }

    /// <summary>Call once per second from the background timer.</summary>
    public void Tick()
    {
        if (Volatile.Read(ref _disposed))
            return;

        var nowUtc = DateTimeOffset.UtcNow;
        var gapSeconds = (nowUtc - _lastTickUtc).TotalSeconds;
        _lastTickUtc = nowUtc;

        var nowLocal = DateTime.Now;
        var today = DateOnly.FromDateTime(nowLocal);
        bool dayChanged;
        lock (_pendingGate)
            dayChanged = today != _currentDay;

        if (dayChanged)
        {
            Flush();
            lock (_pendingGate)
                _currentDay = today;
            _db.PruneOlderThan(_settings.RetentionDays);
        }

        // Skip long wall-clock gaps (sleep/hibernation/pause) instead of crediting an idle app.
        if (gapSeconds > MaxExpectedTickGapSeconds)
            return;

        if (!IsLocked && !IsSuspended && PassesIdleCheck)
        {
            var activeApp = _metadata.ResolveForegroundApp((proc, iconPath) => _db.UpdateAppIconPath(proc, iconPath));
            if (activeApp is not null)
            {
                var site = _siteTracker.ResolveForegroundSite(activeApp.ProcessName);
                lock (_pendingGate)
                {
                    _pendingApps[activeApp.ProcessName] = _pendingApps.GetValueOrDefault(activeApp.ProcessName) + 1;
                    _pendingHours[nowLocal.Hour] = _pendingHours.GetValueOrDefault(nowLocal.Hour) + 1;
                    _pendingMeta[activeApp.ProcessName] = activeApp;
                    if (site is not null)
                    {
                        var existing = _pendingSites.GetValueOrDefault(site.Domain);
                        _pendingSites[site.Domain] = (site.Category, existing.Seconds + 1);
                    }
                }
            }
        }

        if (++_ticksSinceFlush >= BatchFlushSeconds)
        {
            Flush();
            _ticksSinceFlush = 0;
        }
    }

    public void Flush()
    {
        lock (_flushGate)
        {
            Dictionary<string, int> appsCopy;
            Dictionary<int, int> hoursCopy;
            List<AppMetadataUpdate> metaCopy;
            Dictionary<string, (AppCategory Category, int Seconds)> sitesCopy;
            DateOnly day;

            lock (_pendingGate)
            {
                if (_pendingApps.Count == 0 && _pendingHours.Count == 0 && _pendingSites.Count == 0)
                    return;

                day = _currentDay;
                appsCopy = new Dictionary<string, int>(_pendingApps, StringComparer.OrdinalIgnoreCase);
                hoursCopy = new Dictionary<int, int>(_pendingHours);
                metaCopy = _pendingMeta.Values.ToList();
                sitesCopy = new Dictionary<string, (AppCategory Category, int Seconds)>(_pendingSites, StringComparer.OrdinalIgnoreCase);

                _pendingApps.Clear();
                _pendingHours.Clear();
                _pendingMeta.Clear();
                _pendingSites.Clear();
            }

            try
            {
                _db.FlushBatch(day, appsCopy, hoursCopy, metaCopy, sitesCopy);
                DataChanged?.Invoke();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("ScreenTimeTracker.FlushBatch failed; re-queuing deltas.", ex);
                // Re-queue deltas if a transient DB error occurred so no seconds are dropped.
                lock (_pendingGate)
                {
                    if (day == _currentDay)
                    {
                        foreach (var (k, v) in appsCopy) _pendingApps[k] = _pendingApps.GetValueOrDefault(k) + v;
                        foreach (var (k, v) in hoursCopy) _pendingHours[k] = _pendingHours.GetValueOrDefault(k) + v;
                        foreach (var m in metaCopy) _pendingMeta.TryAdd(m.ProcessName, m);
                        foreach (var (d, s) in sitesCopy)
                        {
                            var cur = _pendingSites.GetValueOrDefault(d);
                            _pendingSites[d] = (s.Category, cur.Seconds + s.Seconds);
                        }
                    }
                }
            }
        }
    }

    public List<AppUsageRecord> GetDailyUsage(DateOnly date)
    {
        var persisted = _db.GetDailyUsage(date);
        if (date != _currentDay)
            return persisted;

        Dictionary<string, int> pendingApps;
        Dictionary<string, AppMetadataUpdate> pendingMeta;
        lock (_pendingGate)
        {
            if (_pendingApps.Count == 0)
                return persisted;

            pendingApps = new Dictionary<string, int>(_pendingApps, StringComparer.OrdinalIgnoreCase);
            pendingMeta = new Dictionary<string, AppMetadataUpdate>(_pendingMeta, StringComparer.OrdinalIgnoreCase);
        }

        var merged = persisted.ToDictionary(r => r.ProcessName, StringComparer.OrdinalIgnoreCase);
        foreach (var (proc, delta) in pendingApps)
        {
            if (merged.TryGetValue(proc, out var existing))
            {
                merged[proc] = existing with { Seconds = existing.Seconds + delta };
            }
            else
            {
                var dbApp = _db.GetApp(proc);
                var meta = pendingMeta.GetValueOrDefault(proc);
                merged[proc] = new AppUsageRecord(
                    proc,
                    dbApp?.FriendlyName ?? meta?.FriendlyName ?? proc,
                    dbApp?.ExePath ?? meta?.ExePath ?? string.Empty,
                    dbApp?.IconPath ?? meta?.IconPath ?? string.Empty,
                    dbApp?.Category ?? meta?.DefaultCategory ?? BuiltInCategoryMapper.InferCategory(proc),
                    delta,
                    dbApp?.DailyLimitSeconds);
            }
        }

        return merged.Values.OrderByDescending(x => x.Seconds).ToList();
    }

    public int GetTotalSeconds(DateOnly date) => GetDailyUsage(date).Sum(x => x.Seconds);

    public List<DailyTotal> GetDailyTotals(DateOnly from, DateOnly to)
    {
        var totals = _db.GetDailyTotals(from, to);
        int pendingTotal;
        lock (_pendingGate)
            pendingTotal = _pendingApps.Values.Sum();

        if (pendingTotal == 0)
            return totals;

        for (var i = 0; i < totals.Count; i++)
        {
            if (totals[i].Date == _currentDay)
                totals[i] = totals[i] with { TotalSeconds = totals[i].TotalSeconds + pendingTotal };
        }
        return totals;
    }

    public int[] GetHourlyUsage(DateOnly date)
    {
        var hours = _db.GetHourlyUsage(date);
        if (date != _currentDay)
            return hours;

        lock (_pendingGate)
        {
            foreach (var (h, delta) in _pendingHours)
            {
                if (h is >= 0 and <= 23)
                    hours[h] += delta;
            }
        }
        return hours;
    }

    public List<CategoryTotal> GetCategoryTotals(DateOnly date)
    {
        var apps = GetDailyUsage(date);
        return apps
            .GroupBy(a => a.Category)
            .Select(g => new CategoryTotal(g.Key, g.Sum(x => x.Seconds)))
            .OrderByDescending(c => c.TotalSeconds)
            .ToList();
    }

    public List<SiteUsageRecord> GetSiteUsage(DateOnly date)
    {
        var persisted = _db.GetSiteUsage(date);
        if (date != _currentDay)
            return persisted;

        Dictionary<string, (AppCategory Category, int Seconds)> pendingSites;
        lock (_pendingGate)
        {
            if (_pendingSites.Count == 0)
                return persisted;
            pendingSites = new Dictionary<string, (AppCategory Category, int Seconds)>(_pendingSites, StringComparer.OrdinalIgnoreCase);
        }

        var merged = persisted.ToDictionary(s => s.Domain, StringComparer.OrdinalIgnoreCase);
        foreach (var (domain, info) in pendingSites)
        {
            if (merged.TryGetValue(domain, out var existing))
                merged[domain] = existing with { Seconds = existing.Seconds + info.Seconds };
            else
                merged[domain] = new SiteUsageRecord(domain, info.Category, info.Seconds);
        }

        return merged.Values.OrderByDescending(x => x.Seconds).ToList();
    }

    public int GetDailyUnlocks(DateOnly date) => _db.GetDailyUnlocks(date);

    private void OnSessionUnlocked()
    {
        try
        {
            _db.IncrementDailyUnlock(DateOnly.FromDateTime(DateTime.Now));
        }
        catch { }
    }

    private void OnSystemActivityChanged()
    {
        if (IsLocked || IsSuspended)
            Flush();
    }

    public static string Format(double seconds) => ScreenTimeDatabase.FormatDuration((int)Math.Round(seconds));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedInt, 1) == 1) return;
        _disposed = true;
        _activity.StateChanged -= OnSystemActivityChanged;
        _activity.SessionUnlocked -= OnSessionUnlocked;
        _activity.SessionEnding -= Flush;
        Flush();
        _activity.Dispose();
    }

    private int _disposedInt;

    private static double IdleSeconds()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return unchecked((uint)Environment.TickCount - info.dwTime) / 1000.0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO
    {
        public uint cbSize;
        public uint dwTime;
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);
}
