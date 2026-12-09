using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using FocusGuard.Models;
using FocusGuard.Services;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Windows.Storage;

namespace FocusGuard.ViewModels;

public sealed class TopAppItem : ObservableObject
{
    private string _friendlyName = string.Empty;
    private string _categoryText = string.Empty;
    private string _durationText = string.Empty;
    private double _progressPercent;
    private ImageSource? _iconSource;

    public required string ProcessName { get; init; }

    public string FriendlyName
    {
        get => _friendlyName;
        set => SetProperty(ref _friendlyName, value);
    }

    public string CategoryText
    {
        get => _categoryText;
        set => SetProperty(ref _categoryText, value);
    }

    public string DurationText
    {
        get => _durationText;
        set => SetProperty(ref _durationText, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetProperty(ref _progressPercent, value);
    }

    public ImageSource? IconSource
    {
        get => _iconSource;
        set => SetProperty(ref _iconSource, value);
    }
}

public sealed class TopSiteItem : ObservableObject
{
    private string _categoryText = string.Empty;
    private string _durationText = string.Empty;
    private double _progressPercent;
    private bool _isBlocked;
    private ImageSource? _iconSource;

    public required string Domain { get; init; }

    public string CategoryText
    {
        get => _categoryText;
        set => SetProperty(ref _categoryText, value);
    }

    public string DurationText
    {
        get => _durationText;
        set => SetProperty(ref _durationText, value);
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        set => SetProperty(ref _progressPercent, value);
    }

    public bool IsBlocked
    {
        get => _isBlocked;
        set
        {
            if (SetProperty(ref _isBlocked, value))
                OnPropertyChanged(nameof(BlockButtonText));
        }
    }

    public ImageSource? IconSource
    {
        get => _iconSource;
        set
        {
            if (SetProperty(ref _iconSource, value))
                OnPropertyChanged(nameof(FallbackIconVisibility));
        }
    }

    public Visibility FallbackIconVisibility => _iconSource is null ? Visibility.Visible : Visibility.Collapsed;
    public string BlockButtonText => _isBlocked ? "✓ Blocked" : "Block";
}

public sealed class CategorySliceItem
{
    public required string Name { get; init; }
    public required string DurationText { get; init; }
    public required string PercentText { get; init; }
    public required SolidColorBrush ColorBrush { get; init; }
}

public sealed class HourlySlotItem : ObservableObject
{
    private double _barHeight = 4;
    private double _barOpacity = 0.22;
    private string _toolTipText = string.Empty;

    public required int Hour { get; init; }
    public required string AxisLabel { get; init; }

    public double BarHeight
    {
        get => _barHeight;
        set => SetProperty(ref _barHeight, value);
    }

    public double BarOpacity
    {
        get => _barOpacity;
        set => SetProperty(ref _barOpacity, value);
    }

    public string ToolTipText
    {
        get => _toolTipText;
        set => SetProperty(ref _toolTipText, value);
    }
}

public sealed class StreakDayItem : ObservableObject
{
    private SolidColorBrush _tileBrush = new(Colors.Transparent);
    private SolidColorBrush _borderBrush = new(Colors.Transparent);
    private Microsoft.UI.Xaml.Thickness _borderThickness = new(0);
    private string _toolTipText = string.Empty;

    public required DateOnly Date { get; init; }

    public SolidColorBrush TileBrush
    {
        get => _tileBrush;
        set => SetProperty(ref _tileBrush, value);
    }

    public SolidColorBrush BorderBrush
    {
        get => _borderBrush;
        set => SetProperty(ref _borderBrush, value);
    }

    public Microsoft.UI.Xaml.Thickness BorderThickness
    {
        get => _borderThickness;
        set => SetProperty(ref _borderThickness, value);
    }

    public string ToolTipText
    {
        get => _toolTipText;
        set => SetProperty(ref _toolTipText, value);
    }
}

public sealed class DashboardViewModel : ObservableObject
{
    private static readonly Dictionary<AppCategory, SKColor> CategoryColors = new()
    {
        [AppCategory.Productivity]  = new SKColor(255, 138, 31),
        [AppCategory.Development]   = new SKColor(52, 211, 153),
        [AppCategory.Browsers]      = new SKColor(251, 191, 36),
        [AppCategory.Social]        = new SKColor(239, 68, 68),
        [AppCategory.Entertainment] = new SKColor(251, 146, 60),
        [AppCategory.Games]         = new SKColor(22, 163, 74),
        [AppCategory.Other]         = new SKColor(168, 151, 139),
    };

    private static readonly HttpClient FaviconHttp = CreateFaviconClient();
    private static readonly ConcurrentDictionary<string, byte> PendingFavicons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> FailedFavicons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim FaviconFetchGate = new(2, 2);

    private readonly AppServices _services;
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);
    private int _pendingRefresh;
    private int _refreshRunning;
    private volatile bool _isDisposed;
    private string _lastWeeklySignature = string.Empty;
    private string _lastCategorySignature = string.Empty;

    private sealed record DashboardSnapshot(
        DateOnly Today,
        DateOnly SelectedDate,
        bool IsLocked,
        bool IsDark,
        int GoalMinutes,
        string EyeBreakStatusText,
        bool EyeBreakEnabled,
        List<AppUsageRecord> DailyApps,
        int PrevTotalSeconds,
        int UnlocksCount,
        List<SiteUsageRecord> Sites,
        HashSet<string> BlockedDomains,
        int[] HourlyHours,
        List<DailyTotal>? WeeklyTotals,
        List<CategoryTotal>? CategoryTotals,
        FocusStreakStats? StreakStats);

    private static HttpClient CreateFaviconClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("FocusGuard/1.1");
        return c;
    }

    private DateOnly _selectedDate = DateOnly.FromDateTime(DateTime.Now);
    private string _selectedDayTitle = "Today's screen time";
    private string _selectedTotalText = "0s";
    private string _comparisonText = "No data for yesterday yet";
    private string _focusRatioText = "Focus vs. distraction breakdown will appear as you use apps";
    private string _trackingBadgeText = "Tracking active";
    private string _streakBadgeText = "0 day streak";
    private string _longestStreakText = "Best: 0d";
    private string _freezeBadgeText = "0 freezes";
    private string _totalSessionsText = "0 sessions";
    private string _todayStreakStatus = "Finish a focus session without stopping today";
    private string _appsCountText = "0";
    private string _streakShortText = "0d";
    private string _workDevPercentText = "0%";
    private string _unlocksCountText = "0";
    private double _workDevPercent;
    private string _goalProgressText = "Goal: 0% of 4h";
    private string _distractionPercentText = "0%";
    private string _peakHourTitle = "Building activity insight...";
    private string _peakHourDetail = "Keep working and FocusGuard will surface your highest-output hours.";
    private string _wellnessStatusText = "Eye break in 20m";
    private DateOnly _cachedPrevDate = DateOnly.MinValue;
    private int _cachedPrevTotal;
    private bool _hasApps;
    private bool _hasSites;
    private bool _hasCategories;
    private ISeries[] _weeklySeries = [];
    private IEnumerable<ICartesianAxis> _weeklyXAxes = [];
    private IEnumerable<ICartesianAxis> _weeklyYAxes = [];
    private ISeries[] _categorySeries = [];

    public ObservableCollection<TopAppItem> TopApps { get; } = [];
    public ObservableCollection<TopSiteItem> TopSites { get; } = [];
    public ObservableCollection<CategorySliceItem> CategoryBreakdown { get; } = [];
    public ObservableCollection<HourlySlotItem> HourlySlots { get; } = [];
    public ObservableCollection<StreakDayItem> StreakDays { get; } = [];

    public DateOnly SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (SetProperty(ref _selectedDate, value))
            {
                OnPropertyChanged(nameof(CanSelectNextDay));
                OnPropertyChanged(nameof(IsViewingToday));
                Refresh();
            }
        }
    }

    public bool CanSelectNextDay => _selectedDate < DateOnly.FromDateTime(DateTime.Now);
    public bool IsViewingToday => _selectedDate == DateOnly.FromDateTime(DateTime.Now);

    public string AppsCountText
    {
        get => _appsCountText;
        private set => SetProperty(ref _appsCountText, value);
    }

    public string StreakShortText
    {
        get => _streakShortText;
        private set => SetProperty(ref _streakShortText, value);
    }

    public string WorkDevPercentText
    {
        get => _workDevPercentText;
        private set => SetProperty(ref _workDevPercentText, value);
    }

    public double WorkDevPercent
    {
        get => _workDevPercent;
        private set => SetProperty(ref _workDevPercent, value);
    }

    public string DistractionPercentText
    {
        get => _distractionPercentText;
        private set => SetProperty(ref _distractionPercentText, value);
    }

    public string PeakHourTitle
    {
        get => _peakHourTitle;
        private set => SetProperty(ref _peakHourTitle, value);
    }

    public string PeakHourDetail
    {
        get => _peakHourDetail;
        private set => SetProperty(ref _peakHourDetail, value);
    }

    public string UnlocksCountText
    {
        get => _unlocksCountText;
        private set => SetProperty(ref _unlocksCountText, value);
    }

    public string GoalProgressText
    {
        get => _goalProgressText;
        private set => SetProperty(ref _goalProgressText, value);
    }

    public string WellnessStatusText
    {
        get => _wellnessStatusText;
        private set
        {
            if (SetProperty(ref _wellnessStatusText, value))
                OnPropertyChanged(nameof(WellnessForegroundBrush));
        }
    }

    public Brush WellnessForegroundBrush
    {
        get
        {
            var isDark = _services.Theme.IsDark;
            if (!_services.Settings.EyeBreakEnabled)
                return ResolveThemeBrush("SecondaryTextBrush", isDark);
            return ResolveThemeBrush("WarningBrush", isDark);
        }
    }

    public bool HasSites
    {
        get => _hasSites;
        private set
        {
            if (SetProperty(ref _hasSites, value))
                OnPropertyChanged(nameof(HasNoSites));
        }
    }

    public bool HasNoSites => !_hasSites;

    public string SelectedDayTitle
    {
        get => _selectedDayTitle;
        private set => SetProperty(ref _selectedDayTitle, value);
    }

    public string SelectedTotalText
    {
        get => _selectedTotalText;
        private set => SetProperty(ref _selectedTotalText, value);
    }

    public string ComparisonText
    {
        get => _comparisonText;
        private set => SetProperty(ref _comparisonText, value);
    }

    public string TrackingBadgeText
    {
        get => _trackingBadgeText;
        private set => SetProperty(ref _trackingBadgeText, value);
    }

    public string FocusRatioText
    {
        get => _focusRatioText;
        private set => SetProperty(ref _focusRatioText, value);
    }

    public string StreakBadgeText
    {
        get => _streakBadgeText;
        private set => SetProperty(ref _streakBadgeText, value);
    }

    public string LongestStreakText
    {
        get => _longestStreakText;
        private set => SetProperty(ref _longestStreakText, value);
    }

    public string FreezeBadgeText
    {
        get => _freezeBadgeText;
        private set => SetProperty(ref _freezeBadgeText, value);
    }

    public string TotalSessionsText
    {
        get => _totalSessionsText;
        private set => SetProperty(ref _totalSessionsText, value);
    }

    public string TodayStreakStatus
    {
        get => _todayStreakStatus;
        private set => SetProperty(ref _todayStreakStatus, value);
    }

    public bool HasApps
    {
        get => _hasApps;
        private set
        {
            if (SetProperty(ref _hasApps, value))
                OnPropertyChanged(nameof(HasNoApps));
        }
    }

    public bool HasNoApps => !_hasApps;

    public bool HasCategories
    {
        get => _hasCategories;
        private set
        {
            if (SetProperty(ref _hasCategories, value))
                OnPropertyChanged(nameof(HasNoCategories));
        }
    }

    public bool HasNoCategories => !_hasCategories;

    public ISeries[] WeeklySeries
    {
        get => _weeklySeries;
        private set => SetProperty(ref _weeklySeries, value);
    }

    public IEnumerable<ICartesianAxis> WeeklyXAxes
    {
        get => _weeklyXAxes;
        private set => SetProperty(ref _weeklyXAxes, value);
    }

    public IEnumerable<ICartesianAxis> WeeklyYAxes
    {
        get => _weeklyYAxes;
        private set => SetProperty(ref _weeklyYAxes, value);
    }

    public ISeries[] CategorySeries
    {
        get => _categorySeries;
        private set => SetProperty(ref _categorySeries, value);
    }

    public DashboardViewModel(AppServices services)
    {
        _services = services;
        _ = RefreshAsync(includeCharts: true);
    }

    public void Dispose()
    {
        _isDisposed = true;
    }

    public void SelectDayByChartIndex(int index)
    {
        if (index is < 0 or > 6) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        SelectedDate = today.AddDays(-(6 - index));
    }

    public void SelectPreviousDay()
    {
        SelectedDate = _selectedDate.AddDays(-1);
    }

    public void SelectNextDay()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_selectedDate < today)
            SelectedDate = _selectedDate.AddDays(1);
    }

    public void SelectToday()
    {
        SelectedDate = DateOnly.FromDateTime(DateTime.Now);
    }

    public void Refresh()
    {
        _cachedPrevDate = DateOnly.MinValue;
        _ = RefreshAsync(includeCharts: true);
    }

    public void RefreshStreakOnly()
    {
        if (_isDisposed) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        var isDark = _services.Theme.IsDark;
        _ = Task.Run(() =>
        {
            if (_isDisposed) return;
            try
            {
                var stats = _services.Database.GetFocusStreakStats(today, 28);
                _dispatcher?.TryEnqueue(() =>
                {
                    if (!_isDisposed)
                        ApplyStreakStats(stats, today, isDark);
                });
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Streak refresh failed.", ex);
            }
        });
    }

    /// <summary>Updates live second-by-second counters without re-animating LiveCharts2 controls.</summary>
    public void RefreshLiveStats()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_selectedDate == today)
            _ = RefreshAsync(includeCharts: false);
    }

    private Task RefreshAsync(bool includeCharts)
    {
        if (_isDisposed) return Task.CompletedTask;

        var requested = includeCharts ? 2 : 1;
        while (true)
        {
            var current = Volatile.Read(ref _pendingRefresh);
            if (current >= requested) break;
            if (Interlocked.CompareExchange(ref _pendingRefresh, requested, current) == current)
                break;
        }

        if (Interlocked.CompareExchange(ref _refreshRunning, 1, 0) != 0)
            return Task.CompletedTask;

        return RunRefreshLoopAsync();
    }

    private async Task RunRefreshLoopAsync()
    {
        try
        {
            while (!_isDisposed)
            {
                var mode = Interlocked.Exchange(ref _pendingRefresh, 0);
                if (mode == 0) break;

                var includeCharts = mode >= 2;
                var selectedDate = _selectedDate;
                var cachedPrevDate = _cachedPrevDate;
                var cachedPrevTotal = _cachedPrevTotal;

                var snapshot = await Task.Run(() =>
                    CollectSnapshot(selectedDate, includeCharts, cachedPrevDate, cachedPrevTotal));

                if (_isDisposed || snapshot is null) break;

                if (_dispatcher is not null)
                {
                    var applied = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (_dispatcher.TryEnqueue(() =>
                    {
                        try
                        {
                            if (!_isDisposed && snapshot.SelectedDate == _selectedDate)
                                ApplySnapshot(snapshot);
                        }
                        finally
                        {
                            applied.TrySetResult(true);
                        }
                    }))
                    {
                        await applied.Task;
                    }
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn("Dashboard snapshot refresh failed.", ex);
        }
        finally
        {
            Interlocked.Exchange(ref _refreshRunning, 0);
            if (!_isDisposed && Volatile.Read(ref _pendingRefresh) != 0 &&
                Interlocked.CompareExchange(ref _refreshRunning, 1, 0) == 0)
            {
                _ = RunRefreshLoopAsync();
            }
        }
    }

    private DashboardSnapshot? CollectSnapshot(
        DateOnly selectedDate,
        bool includeCharts,
        DateOnly cachedPrevDate,
        int cachedPrevTotal)
    {
        if (_isDisposed) return null;

        var today = DateOnly.FromDateTime(DateTime.Now);
        var dailyApps = _services.Tracker.GetDailyUsage(selectedDate);
        var prevDate = selectedDate.AddDays(-1);
        var prevTotal = cachedPrevDate == prevDate
            ? cachedPrevTotal
            : _services.Tracker.GetTotalSeconds(prevDate);
        var unlocks = _services.Tracker.GetDailyUnlocks(selectedDate);
        var sites = _services.Tracker.GetSiteUsage(selectedDate).Take(6).ToList();
        var blockedDomains = _services.Settings.GetCustomDomainList().ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hourly = _services.Tracker.GetHourlyUsage(selectedDate);

        List<DailyTotal>? weeklyTotals = null;
        List<CategoryTotal>? categoryTotals = null;
        FocusStreakStats? streakStats = null;

        if (includeCharts)
        {
            var weekStart = today.AddDays(-6);
            weeklyTotals = _services.Tracker.GetDailyTotals(weekStart, today);
            categoryTotals = _services.Tracker.GetCategoryTotals(selectedDate);
            streakStats = _services.Database.GetFocusStreakStats(today, 28);
        }

        return new DashboardSnapshot(
            today,
            selectedDate,
            _services.Tracker.IsLocked,
            _services.Theme.IsDark,
            Math.Max(30, _services.Settings.DailyFocusGoalMinutes),
            _services.Breaks.EyeBreakStatusText,
            _services.Settings.EyeBreakEnabled,
            dailyApps,
            prevTotal,
            unlocks,
            sites,
            blockedDomains,
            hourly,
            weeklyTotals,
            categoryTotals,
            streakStats);
    }

    private void ApplySnapshot(DashboardSnapshot s)
    {
        _cachedPrevDate = s.SelectedDate.AddDays(-1);
        _cachedPrevTotal = s.PrevTotalSeconds;

        var isToday = s.SelectedDate == s.Today;
        SelectedDayTitle = isToday
            ? "Today's screen time"
            : s.SelectedDate == s.Today.AddDays(-1)
                ? "Yesterday's screen time"
                : s.SelectedDate.ToString("ddd, MMM d");

        TrackingBadgeText = s.IsLocked ? "Session locked" : "Tracking active";

        var selectedTotal = s.DailyApps.Sum(x => x.Seconds);
        SelectedTotalText = ScreenTimeDatabase.FormatDuration(selectedTotal);
        AppsCountText = s.DailyApps.Count.ToString();
        ComparisonText = BuildComparisonText(selectedTotal, s.PrevTotalSeconds, isToday);
        FocusRatioText = BuildFocusRatioFromApps(s.DailyApps, selectedTotal, s.GoalMinutes);
        UnlocksCountText = s.UnlocksCount.ToString();
        WellnessStatusText = s.EyeBreakStatusText;
        OnPropertyChanged(nameof(WellnessForegroundBrush));

        RefreshTopApps(s.DailyApps);
        RefreshTopSites(s.Sites, s.BlockedDomains);
        RefreshHourlyStrip(s.HourlyHours);

        if (s.WeeklyTotals is not null)
            RefreshWeeklyChart(s.Today, s.WeeklyTotals, s.IsDark);
        if (s.CategoryTotals is not null)
            RefreshCategories(s.CategoryTotals, selectedTotal, s.SelectedDate);
        if (s.StreakStats is not null)
            ApplyStreakStats(s.StreakStats, s.Today, s.IsDark);
    }

    private void ApplyStreakStats(FocusStreakStats stats, DateOnly today, bool isDark)
    {
        StreakShortText = $"{stats.CurrentStreak}d";
        StreakBadgeText = $"{stats.CurrentStreak} day{(stats.CurrentStreak == 1 ? "" : "s")} streak";
        LongestStreakText = $"Best: {stats.LongestStreak}d";
        FreezeBadgeText = stats.AvailableFreezes == 1 ? "1 freeze ready" : $"{stats.AvailableFreezes} freezes ready";
        TotalSessionsText = $"{stats.TotalSessions} session{(stats.TotalSessions == 1 ? "" : "s")} ({stats.TotalMinutes}m)";
        TodayStreakStatus = stats.CompletedToday
            ? "Completed today"
            : stats.FreezeUsedYesterday
                ? "Freeze protected yesterday — finish a session today!"
                : "Earn 1 freeze per 7-day streak";

        var emptyBrush = AsSolidBrush(ResolveThemeColor("BarTrackBrush", isDark));
        var frozenBrush = AsSolidBrush(ResolveThemeColor("WarningBrush", isDark));
        var accentColor = ResolveThemeColor("AccentSolidBrush", isDark);
        var oneSessionBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(165, accentColor.R, accentColor.G, accentColor.B));
        var multiSessionBrush = AsSolidBrush(ResolveThemeColor("SuccessBrush", isDark));
        var todayRing = AsSolidBrush(ResolveThemeColor("PrimaryTextBrush", isDark));
        var noBorder = new SolidColorBrush(Colors.Transparent);

        var sameGrid = StreakDays.Count == stats.RecentDays.Count &&
                       Enumerable.Range(0, stats.RecentDays.Count).All(i => StreakDays[i].Date == stats.RecentDays[i].Date);

        if (!sameGrid)
        {
            StreakDays.Clear();
            foreach (var d in stats.RecentDays)
                StreakDays.Add(new StreakDayItem { Date = d.Date });
        }

        for (var i = 0; i < stats.RecentDays.Count; i++)
        {
            var d = stats.RecentDays[i];
            var tile = StreakDays[i];
            tile.TileBrush = d.UsedFreeze && d.SessionsCount == 0
                ? frozenBrush
                : d.SessionsCount switch
                {
                    0 => emptyBrush,
                    1 => oneSessionBrush,
                    _ => multiSessionBrush
                };
            var isToday = d.Date == today;
            tile.BorderBrush = isToday ? todayRing : noBorder;
            tile.BorderThickness = isToday ? new Microsoft.UI.Xaml.Thickness(1.5) : new Microsoft.UI.Xaml.Thickness(0);

            var label = isToday ? $"{d.Date:MMM d} (Today)" : d.Date.ToString("MMM d");
            tile.ToolTipText = d.SessionsCount > 0
                ? $"{label}: {d.SessionsCount} session{(d.SessionsCount == 1 ? "" : "s")} ({d.MinutesTotal}m)"
                : d.UsedFreeze
                    ? $"{label}: Saved by Streak Freeze"
                    : $"{label}: No completed session";
        }
    }

    /// <summary>Updates top sites list from pre-queried background snapshot.</summary>
    private void RefreshTopSites(List<SiteUsageRecord> sites, HashSet<string> blocked)
    {
        HasSites = sites.Count > 0;
        var maxSecs = Math.Max(1, sites.FirstOrDefault()?.Seconds ?? 1);

        var sameOrder = TopSites.Count == sites.Count &&
                        Enumerable.Range(0, sites.Count).All(i =>
                            TopSites[i].Domain.Equals(sites[i].Domain, StringComparison.OrdinalIgnoreCase));

        if (sameOrder)
        {
            for (var i = 0; i < sites.Count; i++)
            {
                var s = sites[i];
                var item = TopSites[i];
                item.CategoryText = s.Category.ToString();
                item.DurationText = ScreenTimeDatabase.FormatDuration(s.Seconds);
                item.ProgressPercent = Math.Clamp(s.Seconds * 100.0 / maxSecs, 2, 100);
                item.IsBlocked = blocked.Contains(s.Domain);
                if (item.IconSource is null)
                    EnsureSiteIcon(item);
            }
            return;
        }

        TopSites.Clear();
        foreach (var s in sites)
        {
            var item = new TopSiteItem
            {
                Domain = s.Domain,
                CategoryText = s.Category.ToString(),
                DurationText = ScreenTimeDatabase.FormatDuration(s.Seconds),
                ProgressPercent = Math.Clamp(s.Seconds * 100.0 / maxSecs, 2, 100),
                IsBlocked = blocked.Contains(s.Domain)
            };
            EnsureSiteIcon(item);
            TopSites.Add(item);
        }
    }

    private string BuildFocusRatioFromApps(List<AppUsageRecord> apps, int total, int goalMinutes)
    {
        var goalLabel = goalMinutes % 60 == 0 ? $"{goalMinutes / 60}h" : $"{goalMinutes}m";

        if (total <= 0)
        {
            WorkDevPercent = 0;
            WorkDevPercentText = "0%";
            DistractionPercentText = "0%";
            GoalProgressText = $"Goal: 0% of {goalLabel} focus";
            return "Track apps to see focus vs. distraction balance";
        }

        var productive = apps
            .Where(a => a.Category is AppCategory.Productivity or AppCategory.Development)
            .Sum(a => a.Seconds);
        var distracting = apps
            .Where(a => a.Category is AppCategory.Social or AppCategory.Entertainment or AppCategory.Games)
            .Sum(a => a.Seconds);

        var prodPct = (int)Math.Round(productive * 100.0 / total);
        var distPct = (int)Math.Round(distracting * 100.0 / total);
        var goalPct = (int)Math.Clamp(Math.Round(productive * 100.0 / (goalMinutes * 60.0)), 0, 100);
        WorkDevPercent = prodPct;
        WorkDevPercentText = $"{prodPct}%";
        DistractionPercentText = $"{distPct}%";
        GoalProgressText = $"Work goal: {goalPct}% of {goalLabel}";
        return $"{prodPct}% work/dev  •  {distPct}% social/games";
    }

    private static string BuildComparisonText(int selectedTotal, int prevTotal, bool isToday)
    {
        var baseline = isToday ? "yesterday" : "the day before";
        if (prevTotal == 0 && selectedTotal == 0)
            return $"No activity recorded on {baseline}";
        if (prevTotal == 0)
            return $"First recorded day compared to {baseline}";

        var diff = selectedTotal - prevTotal;
        if (Math.Abs(diff) < 30)
            return $"About the same as {baseline}";

        var formatted = ScreenTimeDatabase.FormatDuration(Math.Abs(diff));
        return diff > 0
            ? $"+{formatted} more than {baseline}"
            : $"-{formatted} less than {baseline}";
    }

    public void ToggleBlockSite(string domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return;

        var normalized = domain.Trim().ToLowerInvariant();
        var existing = _services.Settings.GetCustomDomainList().ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!existing.Remove(normalized))
            existing.Add(normalized);

        _services.Settings.CustomBlockedDomains = string.Join(", ", existing.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        _services.Focus.RefreshCustomSiteGuard();
        foreach (var item in TopSites)
        {
            if (item.Domain.Equals(normalized, StringComparison.OrdinalIgnoreCase))
                item.IsBlocked = existing.Contains(normalized);
        }
    }

    private void RefreshWeeklyChart(DateOnly today, List<DailyTotal> totals, bool isDark)
    {
        var weekStart = today.AddDays(-6);
        var values = totals.Select(t => Math.Round(t.TotalSeconds / 60.0, 1)).ToArray();
        var sig = $"{today}|{ _selectedDate }|{isDark}|{string.Join(",", values)}";
        if (sig == _lastWeeklySignature)
            return;
        _lastWeeklySignature = sig;

        var labelColor = ResolveSkColor("SecondaryTextBrush", isDark);
        var gridColor = ResolveSkColor("CardBorderSolidBrush", isDark);
        var defaultBarColor = ResolveSkColor("WeeklyBarDefaultBrush", isDark);
        var selectedStart = ResolveSkColor("WeeklyBarSelectedStartBrush", isDark);
        var selectedEnd = ResolveSkColor("WeeklyBarSelectedEndBrush", isDark);
        var selectedGlow = ResolveSkColor("WeeklyBarSelectedGlowBrush", isDark);
        var areaStroke = ResolveSkColor("WeeklyAreaStrokeBrush", isDark);
        var areaTop = ResolveSkColor("WeeklyAreaFillTopBrush", isDark);
        var areaBottom = ResolveSkColor("WeeklyAreaFillBottomBrush", isDark);

        var labels = totals.Select(t => t.Date == today ? "Today" : t.Date.ToString("ddd")).ToArray();

        // Orange area-style gradient curve fading cleanly to transparent behind the 7-day bars.
        var areaSeries = new LineSeries<double>
        {
            Values = values,
            GeometrySize = 0,
            LineSmoothness = 0.45,
            Stroke = new SolidColorPaint(areaStroke, 2),
            Fill = new LinearGradientPaint([areaTop, areaBottom], new SKPoint(0.5f, 0), new SKPoint(0.5f, 1)),
            IsHoverable = false,
            ZIndex = 0
        };

        // Soft emerald halo behind the currently selected day bar (without GPU Blur ImageFilter stalls).
        var glowValues = totals.Select(t => t.Date == _selectedDate ? Math.Round(t.TotalSeconds / 60.0, 1) : 0.0).ToArray();
        var glowSeries = new ColumnSeries<double>
        {
            Values = glowValues,
            Rx = 10,
            Ry = 10,
            MaxBarWidth = 42,
            IgnoresBarPosition = true,
            IsHoverable = false,
            ZIndex = 1,
            Fill = new SolidColorPaint(selectedGlow)
        };

        // Bars: dark brown in Dark / orange in Light; selected bar gets green gradient (#34D399 -> #16A34A).
        var columnSeries = new ColumnSeries<double>
        {
            Values = values,
            Rx = 8,
            Ry = 8,
            MaxBarWidth = 34,
            IgnoresBarPosition = true,
            ZIndex = 2,
            Fill = new SolidColorPaint(defaultBarColor),
            YToolTipLabelFormatter = point =>
            {
                var secs = (int)Math.Round(point.Coordinate.PrimaryValue * 60);
                return ScreenTimeDatabase.FormatDuration(secs);
            }
        };

        columnSeries.PointMeasured += point =>
        {
            if (point.Visual is null) return;
            var pointDate = weekStart.AddDays(point.Index);
            point.Visual.Fill = pointDate == _selectedDate
                ? new LinearGradientPaint([selectedStart, selectedEnd], new SKPoint(0.5f, 0), new SKPoint(0.5f, 1))
                : new SolidColorPaint(defaultBarColor);
        };

        WeeklySeries = [areaSeries, glowSeries, columnSeries];

        WeeklyXAxes =
        [
            new Axis
            {
                Labels = labels,
                LabelsPaint = new SolidColorPaint(labelColor),
                TextSize = 12,
                SeparatorsPaint = null,
            }
        ];

        WeeklyYAxes =
        [
            new Axis
            {
                MinLimit = 0,
                LabelsPaint = new SolidColorPaint(labelColor),
                TextSize = 11,
                SeparatorsPaint = new SolidColorPaint(gridColor) { StrokeThickness = 1 },
                Labeler = mins =>
                {
                    var m = (int)Math.Round(mins);
                    if (m == 0) return "0m";
                    if (m < 60) return $"{m}m";
                    var rem = m % 60;
                    return rem == 0 ? $"{m / 60}h" : $"{m / 60}h {rem}m";
                }
            }
        ];
    }

    private void RefreshTopApps(List<AppUsageRecord> dailyApps)
    {
        var top = dailyApps.Take(6).ToList();
        HasApps = top.Count > 0;
        var maxSecs = Math.Max(1, top.FirstOrDefault()?.Seconds ?? 1);

        var sameOrder = TopApps.Count == top.Count &&
                        Enumerable.Range(0, top.Count).All(i =>
                            TopApps[i].ProcessName.Equals(top[i].ProcessName, StringComparison.OrdinalIgnoreCase));

        if (sameOrder)
        {
            for (var i = 0; i < top.Count; i++)
            {
                var app = top[i];
                var item = TopApps[i];
                item.FriendlyName = app.FriendlyName;
                item.CategoryText = app.Category.ToString();
                item.DurationText = ScreenTimeDatabase.FormatDuration(app.Seconds);
                item.ProgressPercent = Math.Clamp(app.Seconds * 100.0 / maxSecs, 2, 100);
                item.IconSource ??= LoadIcon(app.IconPath);
            }
            return;
        }

        TopApps.Clear();
        foreach (var app in top)
        {
            TopApps.Add(new TopAppItem
            {
                ProcessName = app.ProcessName,
                FriendlyName = app.FriendlyName,
                CategoryText = app.Category.ToString(),
                DurationText = ScreenTimeDatabase.FormatDuration(app.Seconds),
                ProgressPercent = Math.Clamp(app.Seconds * 100.0 / maxSecs, 2, 100),
                IconSource = LoadIcon(app.IconPath)
            });
        }
    }

    private void RefreshCategories(List<CategoryTotal> cats, int dayTotal, DateOnly selectedDate)
    {
        var sig = $"{selectedDate}|{dayTotal}|{string.Join(",", cats.Select(c => $"{(int)c.Category}:{c.TotalSeconds}"))}";
        if (sig == _lastCategorySignature)
            return;
        _lastCategorySignature = sig;

        HasCategories = cats.Count > 0 && dayTotal > 0;

        CategoryBreakdown.Clear();
        var pieList = new List<ISeries>();

        foreach (var cat in cats)
        {
            var sk = CategoryColors.GetValueOrDefault(cat.Category, new SKColor(148, 163, 184));
            var pct = dayTotal > 0 ? Math.Round(cat.TotalSeconds * 100.0 / dayTotal) : 0;

            pieList.Add(new PieSeries<double>
            {
                Values = [Math.Round(cat.TotalSeconds / 60.0, 1)],
                Name = cat.Category.ToString(),
                InnerRadius = 52,
                Fill = new SolidColorPaint(sk),
                ToolTipLabelFormatter = _ => $"{cat.Category}: {ScreenTimeDatabase.FormatDuration(cat.TotalSeconds)} ({pct}%)"
            });

            CategoryBreakdown.Add(new CategorySliceItem
            {
                Name = cat.Category.ToString(),
                DurationText = ScreenTimeDatabase.FormatDuration(cat.TotalSeconds),
                PercentText = $"{pct}%",
                ColorBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(255, sk.Red, sk.Green, sk.Blue))
            });
        }

        CategorySeries = pieList.ToArray();
    }

    private static Brush ResolveThemeBrush(string key, bool isDark)
    {
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(isDark ? "Dark" : "Light", out var dictObj) &&
            dictObj is ResourceDictionary dict &&
            dict.TryGetValue(key, out var val) &&
            val is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Colors.Transparent);
    }

    private static Windows.UI.Color ResolveThemeColor(string key, bool isDark)
    {
        var brush = ResolveThemeBrush(key, isDark);
        return brush switch
        {
            SolidColorBrush scb => scb.Color,
            LinearGradientBrush lgb when lgb.GradientStops.Count > 0 => lgb.GradientStops[0].Color,
            _ => Colors.Transparent
        };
    }

    private static SolidColorBrush AsSolidBrush(Windows.UI.Color c) => new(c);

    private static SKColor ResolveSkColor(string key, bool isDark)
    {
        var c = ResolveThemeColor(key, isDark);
        return new SKColor(c.R, c.G, c.B, c.A);
    }

    private void RefreshHourlyStrip(int[] hours)
    {
        var maxSec = Math.Max(60, hours.Max());

        if (HourlySlots.Count != 24)
        {
            HourlySlots.Clear();
            for (var h = 0; h < 24; h++)
            {
                HourlySlots.Add(new HourlySlotItem
                {
                    Hour = h,
                    AxisLabel = h switch
                    {
                        0 => "12am",
                        4 => "4am",
                        8 => "8am",
                        12 => "12pm",
                        16 => "4pm",
                        20 => "8pm",
                        _ => string.Empty
                    }
                });
            }
        }

        static string FormatHour12(int hour) => hour switch
        {
            0 => "12 AM",
            < 12 => $"{hour} AM",
            12 => "12 PM",
            _ => $"{hour - 12} PM"
        };

        var maxHour = 0;
        var maxHourSecs = 0;
        for (var h = 0; h < 24; h++)
        {
            var secs = hours[h];
            if (secs > maxHourSecs)
            {
                maxHourSecs = secs;
                maxHour = h;
            }
            var slot = HourlySlots[h];
            slot.BarHeight = secs <= 0 ? 4.0 : Math.Clamp(6.0 + (secs / (double)maxSec) * 58.0, 6.0, 64.0);
            slot.BarOpacity = secs <= 0 ? 0.22 : Math.Clamp(0.45 + (secs / (double)maxSec) * 0.55, 0.45, 1.0);
            slot.ToolTipText = $"{FormatHour12(h)} – {FormatHour12((h + 1) % 24)}  •  {ScreenTimeDatabase.FormatDuration(secs)}";
        }

        if (maxHourSecs > 0)
        {
            PeakHourTitle = $"Peak window: {FormatHour12(maxHour)} – {FormatHour12((maxHour + 1) % 24)}";
            PeakHourDetail = $"{ScreenTimeDatabase.FormatDuration(maxHourSecs)} active • Click to protect this window with Focus Mode.";
        }
        else
        {
            PeakHourTitle = "No peak window recorded yet";
            PeakHourDetail = "Start working and FocusGuard will identify your busiest productivity hours.";
        }
    }

    private void EnsureSiteIcon(TopSiteItem item)
    {
        var domain = item.Domain.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(domain) || FailedFavicons.ContainsKey(domain)) return;

        var cacheDir = Path.Combine(ApplicationData.Current.LocalFolder.Path, "favicons");
        var safeFile = string.Concat(domain.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' ? ch : '_')) + ".png";
        var cachePath = Path.Combine(cacheDir, safeFile);

        if (_iconCache.TryGetValue(cachePath, out var memCached))
        {
            item.IconSource = memCached;
            return;
        }

        if (File.Exists(cachePath))
        {
            item.IconSource = LoadIcon(cachePath);
            return;
        }

        if (!PendingFavicons.TryAdd(domain, 1))
            return;

        _ = Task.Run(async () =>
        {
            await FaviconFetchGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (_isDisposed) return;

                Directory.CreateDirectory(cacheDir);
                var urls = new[]
                {
                    $"https://www.google.com/s2/favicons?domain_url=https://{Uri.EscapeDataString(domain)}&sz=64",
                    $"https://icon.horse/icon/{Uri.EscapeDataString(domain)}"
                };

                byte[]? iconBytes = null;
                foreach (var url in urls)
                {
                    try
                    {
                        var bytes = await FaviconHttp.GetByteArrayAsync(url).ConfigureAwait(false);
                        if (bytes.Length > 80)
                        {
                            iconBytes = bytes;
                            break;
                        }
                    }
                    catch { }
                }

                if (iconBytes is not null)
                {
                    await File.WriteAllBytesAsync(cachePath, iconBytes).ConfigureAwait(false);
                    if (!_isDisposed)
                        _dispatcher?.TryEnqueue(() =>
                        {
                            if (!_isDisposed)
                                item.IconSource = LoadIcon(cachePath);
                        });
                }
                else
                {
                    FailedFavicons.TryAdd(domain, 1);
                }
            }
            catch
            {
                FailedFavicons.TryAdd(domain, 1);
            }
            finally
            {
                PendingFavicons.TryRemove(domain, out _);
                FaviconFetchGate.Release();
            }
        });
    }

    private ImageSource? LoadIcon(string iconPath)
    {
        if (string.IsNullOrEmpty(iconPath) || !File.Exists(iconPath))
            return null;

        if (_iconCache.TryGetValue(iconPath, out var cached))
            return cached;

        try
        {
            var bmp = new BitmapImage(new Uri(iconPath));
            _iconCache[iconPath] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
