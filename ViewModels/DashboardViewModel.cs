using System.Collections.ObjectModel;
using FocusGuard.Models;
using FocusGuard.Services;
using LiveChartsCore;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;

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
    private SolidColorBrush _tileBrush = new(Windows.UI.Color.FromArgb(255, 46, 41, 56));
    private SolidColorBrush _borderBrush = new(Windows.UI.Color.FromArgb(0, 0, 0, 0));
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
        [AppCategory.Productivity]  = new SKColor(245, 158, 11),
        [AppCategory.Development]   = new SKColor(59, 130, 246),
        [AppCategory.Browsers]      = new SKColor(20, 184, 166),
        [AppCategory.Social]        = new SKColor(236, 107, 145),
        [AppCategory.Entertainment] = new SKColor(232, 186, 158),
        [AppCategory.Games]         = new SKColor(16, 185, 129),
        [AppCategory.Other]         = new SKColor(148, 163, 184),
    };

    private readonly AppServices _services;
    private readonly Dictionary<string, ImageSource?> _iconCache = new(StringComparer.OrdinalIgnoreCase);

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
    private bool _hasApps;
    private bool _hasCategories;
    private ISeries[] _weeklySeries = [];
    private IEnumerable<ICartesianAxis> _weeklyXAxes = [];
    private IEnumerable<ICartesianAxis> _weeklyYAxes = [];
    private ISeries[] _categorySeries = [];

    public ObservableCollection<TopAppItem> TopApps { get; } = [];
    public ObservableCollection<CategorySliceItem> CategoryBreakdown { get; } = [];
    public ObservableCollection<HourlySlotItem> HourlySlots { get; } = [];
    public ObservableCollection<StreakDayItem> StreakDays { get; } = [];

    public DateOnly SelectedDate
    {
        get => _selectedDate;
        set
        {
            if (SetProperty(ref _selectedDate, value))
                Refresh();
        }
    }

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
        Refresh();
    }

    public void SelectDayByChartIndex(int index)
    {
        if (index is < 0 or > 6) return;
        var today = DateOnly.FromDateTime(DateTime.Now);
        SelectedDate = today.AddDays(-(6 - index));
    }

    public void Refresh()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        RefreshSummaryAndLists(today);
        RefreshWeeklyChart(today);
        RefreshCategories(_services.Tracker.GetTotalSeconds(_selectedDate));
        RefreshStreak(today);
    }

    public void RefreshStreakOnly() => RefreshStreak(DateOnly.FromDateTime(DateTime.Now));

    private void RefreshStreak(DateOnly today)
    {
        var stats = _services.Database.GetFocusStreakStats(today, 28);
        StreakBadgeText = $"{stats.CurrentStreak} day{(stats.CurrentStreak == 1 ? "" : "s")} streak";
        LongestStreakText = $"Best: {stats.LongestStreak}d";
        FreezeBadgeText = stats.AvailableFreezes == 1 ? "1 freeze ready" : $"{stats.AvailableFreezes} freezes ready";
        TotalSessionsText = $"{stats.TotalSessions} session{(stats.TotalSessions == 1 ? "" : "s")} ({stats.TotalMinutes}m)";
        TodayStreakStatus = stats.CompletedToday
            ? "Completed today"
            : stats.FreezeUsedYesterday
                ? "Freeze protected yesterday — finish a session today!"
                : "Earn 1 freeze per 7-day streak";

        var isDark = _services.Theme.IsDark;
        var emptyBrush = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(255, 46, 41, 56)
            : Windows.UI.Color.FromArgb(255, 242, 231, 225));
        var frozenBrush = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(255, 110, 175, 220)
            : Windows.UI.Color.FromArgb(255, 165, 212, 245));
        var oneSessionBrush = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(255, 232, 186, 158)
            : Windows.UI.Color.FromArgb(255, 245, 199, 173));
        var multiSessionBrush = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(255, 236, 107, 145)
            : Windows.UI.Color.FromArgb(255, 219, 75, 120));
        var todayRing = new SolidColorBrush(isDark
            ? Windows.UI.Color.FromArgb(255, 246, 231, 204)
            : Windows.UI.Color.FromArgb(255, 30, 20, 24));
        var noBorder = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));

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

    /// <summary>Updates live second-by-second counters without re-animating LiveCharts2 controls.</summary>
    public void RefreshLiveStats()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        if (_selectedDate == today)
            RefreshSummaryAndLists(today);
    }

    private void RefreshSummaryAndLists(DateOnly today)
    {
        var isToday = _selectedDate == today;
        SelectedDayTitle = isToday
            ? "Today's screen time"
            : _selectedDate == today.AddDays(-1)
                ? "Yesterday's screen time"
                : _selectedDate.ToString("ddd, MMM d");

        TrackingBadgeText = _services.Tracker.IsPaused
            ? "Tracking paused"
            : _services.Tracker.IsLocked
                ? "Session locked"
                : "Tracking active";

        var selectedTotal = _services.Tracker.GetTotalSeconds(_selectedDate);
        SelectedTotalText = ScreenTimeDatabase.FormatDuration(selectedTotal);

        var prevTotal = _services.Tracker.GetTotalSeconds(_selectedDate.AddDays(-1));
        ComparisonText = BuildComparisonText(selectedTotal, prevTotal, isToday);
        FocusRatioText = BuildFocusRatioText(_services.Tracker.GetCategoryTotals(_selectedDate), selectedTotal);

        RefreshTopApps(selectedTotal);
        RefreshHourlyStrip();
    }

    private static string BuildFocusRatioText(List<CategoryTotal> cats, int total)
    {
        if (total <= 0)
            return "Track apps to see focus vs. distraction balance";

        var productive = cats
            .Where(c => c.Category is AppCategory.Productivity or AppCategory.Development)
            .Sum(c => c.TotalSeconds);
        var distracting = cats
            .Where(c => c.Category is AppCategory.Social or AppCategory.Entertainment or AppCategory.Games)
            .Sum(c => c.TotalSeconds);

        var prodPct = (int)Math.Round(productive * 100.0 / total);
        var distPct = (int)Math.Round(distracting * 100.0 / total);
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

    private void RefreshWeeklyChart(DateOnly today)
    {
        var weekStart = today.AddDays(-6);
        var totals = _services.Tracker.GetDailyTotals(weekStart, today);
        var isDark = _services.Theme.IsDark;

        var labelColor = isDark ? new SKColor(184, 174, 180) : new SKColor(117, 102, 109);
        var gridColor = isDark ? new SKColor(47, 43, 56) : new SKColor(239, 229, 223);
        var barStart = isDark ? new SKColor(246, 231, 204) : new SKColor(255, 242, 218);
        var barMid = isDark ? new SKColor(232, 186, 158) : new SKColor(245, 199, 173);
        var barEnd = isDark ? new SKColor(236, 107, 145) : new SKColor(242, 121, 157);
        var dimBar = isDark ? new SKColor(68, 60, 74) : new SKColor(229, 214, 207);

        var labels = totals.Select(t => t.Date == today ? "Today" : t.Date.ToString("ddd")).ToArray();
        var values = totals.Select(t => Math.Round(t.TotalSeconds / 60.0, 1)).ToArray();

        // Highlight the selected day bar with the 3-stop gradient accent, and soften unselected days.
        var series = new ColumnSeries<double>
        {
            Values = values,
            Rx = 8,
            Ry = 8,
            MaxBarWidth = 36,
            Fill = new LinearGradientPaint([barStart, barMid, barEnd], new SKPoint(0.5f, 0), new SKPoint(0.5f, 1), [0f, 0.52f, 1f]),
            YToolTipLabelFormatter = point =>
            {
                var secs = (int)Math.Round(point.Coordinate.PrimaryValue * 60);
                return ScreenTimeDatabase.FormatDuration(secs);
            }
        };

        series.PointMeasured += point =>
        {
            if (point.Visual is null) return;
            var pointDate = weekStart.AddDays(point.Index);
            point.Visual.Fill = pointDate == _selectedDate
                ? new LinearGradientPaint([barStart, barMid, barEnd], new SKPoint(0.5f, 0), new SKPoint(0.5f, 1), [0f, 0.52f, 1f])
                : new SolidColorPaint(dimBar);
        };

        WeeklySeries = [series];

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

    private void RefreshTopApps(int dayTotal)
    {
        var top = _services.Tracker.GetDailyUsage(_selectedDate).Take(6).ToList();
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

    private void RefreshCategories(int dayTotal)
    {
        var cats = _services.Tracker.GetCategoryTotals(_selectedDate);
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

    private void RefreshHourlyStrip()
    {
        var hours = _services.Tracker.GetHourlyUsage(_selectedDate);
        var maxSec = Math.Max(60, hours.Max());

        if (HourlySlots.Count != 24)
        {
            HourlySlots.Clear();
            for (var h = 0; h < 24; h++)
            {
                HourlySlots.Add(new HourlySlotItem
                {
                    Hour = h,
                    AxisLabel = h switch { 0 => "12a", 6 => "6a", 12 => "12p", 18 => "6p", _ => string.Empty }
                });
            }
        }

        for (var h = 0; h < 24; h++)
        {
            var secs = hours[h];
            var slot = HourlySlots[h];
            slot.BarHeight = secs <= 0 ? 4.0 : Math.Clamp(6.0 + (secs / (double)maxSec) * 58.0, 6.0, 64.0);
            slot.BarOpacity = secs <= 0 ? 0.22 : Math.Clamp(0.45 + (secs / (double)maxSec) * 0.55, 0.45, 1.0);
            slot.ToolTipText = $"{h:00}:00–{h:00}:59  •  {ScreenTimeDatabase.FormatDuration(secs)}";
        }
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
