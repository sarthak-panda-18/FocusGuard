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
        set
        {
            if (SetProperty(ref _iconSource, value))
                OnPropertyChanged(nameof(FallbackIconVisibility));
        }
    }

    public Visibility FallbackIconVisibility => _iconSource is null ? Visibility.Visible : Visibility.Collapsed;
}

public sealed class TopSiteItem : ObservableObject
{
    private string _displayName = string.Empty;
    private string _categoryText = string.Empty;
    private string _durationText = string.Empty;
    private double _progressPercent;
    private bool _isBlocked;
    private bool _canBlock = true;
    private ImageSource? _iconSource;

    public required string Domain { get; init; }

    public string DisplayName
    {
        get => string.IsNullOrEmpty(_displayName) ? Domain : _displayName;
        set => SetProperty(ref _displayName, value);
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

    public bool CanBlock
    {
        get => _canBlock;
        set
        {
            if (SetProperty(ref _canBlock, value))
                OnPropertyChanged(nameof(BlockButtonVisibility));
        }
    }

    public Visibility FallbackIconVisibility => _iconSource is null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility BlockButtonVisibility => _canBlock ? Visibility.Visible : Visibility.Collapsed;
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

public sealed class HeroTimelineItem
{
    public required string Label { get; init; }
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required bool IsActive { get; init; }
    public Visibility ActiveDotVisibility => IsActive ? Visibility.Visible : Visibility.Collapsed;
    public Visibility HollowDotVisibility => IsActive ? Visibility.Collapsed : Visibility.Visible;
}

public sealed class FocusRuleItem
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string MetricText { get; init; }
    public required bool IsMet { get; init; }
    public Visibility CheckVisibility => IsMet ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PendingVisibility => IsMet ? Visibility.Collapsed : Visibility.Visible;
    public double RowOpacity => IsMet ? 1.0 : 0.58;
}

public sealed class FocusLetterTile : ObservableObject
{
    private bool _isArmed;

    public required int Index { get; init; }
    public required string Letter { get; init; }
    public required string Principle { get; init; }

    public bool IsArmed
    {
        get => _isArmed;
        set
        {
            if (SetProperty(ref _isArmed, value))
                RefreshTheme();
        }
    }

    public void RefreshTheme()
    {
        OnPropertyChanged(nameof(TileBackground));
        OnPropertyChanged(nameof(TileForeground));
        OnPropertyChanged(nameof(TileBorderBrush));
        OnPropertyChanged(nameof(PipOpacity));
    }

    private static bool IsDarkTheme() =>
        Application.Current.Resources.Count > 0 &&
        (App.CurrentApp?.MainWindowInstance?.Content is FrameworkElement fe
            ? fe.ActualTheme == ElementTheme.Dark
            : Application.Current.RequestedTheme == ApplicationTheme.Dark);

    private static Brush Lookup(string key)
    {
        var dictKey = IsDarkTheme() ? "Dark" : "Light";
        if (Application.Current.Resources.ThemeDictionaries.TryGetValue(dictKey, out var obj) &&
            obj is ResourceDictionary dict &&
            dict.TryGetValue(key, out var val) &&
            val is Brush brush)
        {
            return brush;
        }
        return new SolidColorBrush(Colors.Transparent);
    }

    public Brush TileBackground => _isArmed ? Lookup("HeroGradientBrush") : Lookup("SubtleSurfaceBrush");
    public Brush TileForeground => _isArmed ? Lookup("HeroForegroundBrush") : Lookup("PrimaryTextBrush");
    public Brush TileBorderBrush => _isArmed ? Lookup("HeroBorderBrush") : Lookup("CardBorderSolidBrush");
    public double PipOpacity => _isArmed ? 1.0 : 0.16;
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
        bool FocusActive,
        bool FocusPaused,
        string FocusRemainingText,
        List<AppUsageRecord> DailyApps,
        int PrevTotalSeconds,
        int UnlocksCount,
        List<SiteUsageRecord> Sites,
        IReadOnlyDictionary<string, string> PreResolvedSiteIcons,
        int BrowserTotalSeconds,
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

    private static readonly (string Quote, string Author)[] MotivationalQuotes =
    [
        ("Starve your distractions. Feed your focus.", "Deep Work Ethos"),
        ("You do not rise to the level of your goals. You fall to the level of your systems.", "James Clear"),
        ("Focus is a matter of deciding what things you are not going to do.", "John Carmack"),
        ("What we do today echoes in tomorrow's discipline. Protect the hour.", "Marcus Aurelius"),
        ("Clarity about what matters provides clarity about what does not.", "Cal Newport"),
        ("Concentrate every thought upon the work in hand. The sun's rays do not burn until brought to a focus.", "Alexander Graham Bell"),
        ("Your calm mind is the ultimate weapon against your challenges.", "Bryant McGill"),
        ("Where attention goes, energy flows and results compound.", "FocusGuard Studio"),
        ("Saying no to one extra tab protects ten minutes of real momentum.", "Deep Work Ethos"),
        ("Do less with total presence. Mastery loves stillness.", "Seneca"),
        ("Start the timer before you feel ready; motion creates focus.", "FocusGuard Studio"),
        ("Guard your attention like your life depends on it—because your days are built from it.", "Epictetus")
    ];

    private int _quoteIndex = Math.Abs(DateTime.Now.DayOfYear) % 12;
    private string _currentQuoteText = string.Empty;
    private string _currentQuoteAuthor = string.Empty;
    private string _quoteCounterText = "1 / 12";
    private string _activeLetterPrinciple = "F  •  Filter noise, protect one clear goal.";
    private double _focusChargePercent = 20;
    private string _focusChargeLabel = "Tap F·O·C·U·S tiles to lock in (1/5)";

    private DateOnly _selectedDate = DateOnly.FromDateTime(DateTime.Now);
    private string _selectedDayTitle = "Today's screen time";
    private string _selectedTotalText = "0s";
    private string _heroPrimaryNumber = "0";
    private string _heroPrimaryUnit = "s";
    private string _heroSecondaryNumber = string.Empty;
    private string _heroSecondaryUnit = string.Empty;
    private Visibility _heroSecondaryVisibility = Visibility.Collapsed;
    private string _shieldTagBanner = "ON STANDBY";
    private string _shieldTagDetail = "Focus inactive";
    private string _shieldDateMeta = "Live Windows Engine";
    private string _shieldSpecHeadline = "No foreground activity yet";
    private string _shieldSpecSubline = "Ready to track apps & websites";
    private Brush _shieldStatusDotBrush = new SolidColorBrush(Colors.Transparent);
    private string _focusCtaText = "Start Focus";
    private string _checklistSummaryText = "0 of 5 met";
    private double _ruleSeg0Opacity = 0.22;
    private double _ruleSeg1Opacity = 0.22;
    private double _ruleSeg2Opacity = 0.22;
    private double _ruleSeg3Opacity = 0.22;
    private double _ruleSeg4Opacity = 0.22;
    private FocusStreakStats? _cachedStreakStats;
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
    private string _topAppsSummaryText = "Active foreground time";
    private string _topSitesSummaryText = "Zero-extension browser detection";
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
    public ObservableCollection<FocusLetterTile> FocusLetters { get; } =
    [
        new() { Index = 0, Letter = "F", Principle = "F  •  Filter noise and protect one clear goal.", IsArmed = true },
        new() { Index = 1, Letter = "O", Principle = "O  •  Own the next block of uninterrupted time." },
        new() { Index = 2, Letter = "C", Principle = "C  •  Commit deeply before opening another tab." },
        new() { Index = 3, Letter = "U", Principle = "U  •  Unplug loops that trade depth for cheap dopamine." },
        new() { Index = 4, Letter = "S", Principle = "S  •  Stay steady until the session timer rings." },
    ];
    public ObservableCollection<HeroTimelineItem> HeroTimelineItems { get; } = [];
    public ObservableCollection<FocusRuleItem> ChecklistItems { get; } = [];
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
                OnPropertyChanged(nameof(SelectedDateOffset));
                OnPropertyChanged(nameof(CanSelectNextDay));
                OnPropertyChanged(nameof(IsViewingToday));
                Refresh();
            }
        }
    }

    public DateTimeOffset? SelectedDateOffset
    {
        get => new DateTimeOffset(_selectedDate.ToDateTime(TimeOnly.MinValue));
        set
        {
            if (value is { } dto)
            {
                var picked = DateOnly.FromDateTime(dto.DateTime);
                var today = DateOnly.FromDateTime(DateTime.Now);
                var minDay = today.AddDays(-365);
                if (picked > today) picked = today;
                if (picked < minDay) picked = minDay;
                SelectedDate = picked;
            }
        }
    }

    public DateTimeOffset MaxSelectableDate => new(DateOnly.FromDateTime(DateTime.Now).ToDateTime(TimeOnly.MinValue));
    public DateTimeOffset MinSelectableDate => new(DateOnly.FromDateTime(DateTime.Now).AddDays(-365).ToDateTime(TimeOnly.MinValue));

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

    public string TopAppsSummaryText
    {
        get => _topAppsSummaryText;
        private set => SetProperty(ref _topAppsSummaryText, value);
    }

    public string TopSitesSummaryText
    {
        get => _topSitesSummaryText;
        private set => SetProperty(ref _topSitesSummaryText, value);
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

    public string HeroPrimaryNumber
    {
        get => _heroPrimaryNumber;
        private set => SetProperty(ref _heroPrimaryNumber, value);
    }

    public string HeroPrimaryUnit
    {
        get => _heroPrimaryUnit;
        private set => SetProperty(ref _heroPrimaryUnit, value);
    }

    public string HeroSecondaryNumber
    {
        get => _heroSecondaryNumber;
        private set => SetProperty(ref _heroSecondaryNumber, value);
    }

    public string HeroSecondaryUnit
    {
        get => _heroSecondaryUnit;
        private set => SetProperty(ref _heroSecondaryUnit, value);
    }

    public Visibility HeroSecondaryVisibility
    {
        get => _heroSecondaryVisibility;
        private set => SetProperty(ref _heroSecondaryVisibility, value);
    }

    public string ShieldTagBanner
    {
        get => _shieldTagBanner;
        private set => SetProperty(ref _shieldTagBanner, value);
    }

    public string ShieldTagDetail
    {
        get => _shieldTagDetail;
        private set => SetProperty(ref _shieldTagDetail, value);
    }

    public string CurrentQuoteText { get => _currentQuoteText; private set => SetProperty(ref _currentQuoteText, value); }
    public string CurrentQuoteAuthor { get => _currentQuoteAuthor; private set => SetProperty(ref _currentQuoteAuthor, value); }
    public string QuoteCounterText { get => _quoteCounterText; private set => SetProperty(ref _quoteCounterText, value); }
    public string ActiveLetterPrinciple { get => _activeLetterPrinciple; private set => SetProperty(ref _activeLetterPrinciple, value); }
    public double FocusChargePercent { get => _focusChargePercent; private set => SetProperty(ref _focusChargePercent, value); }
    public string FocusChargeLabel { get => _focusChargeLabel; private set => SetProperty(ref _focusChargeLabel, value); }

    public string ShieldDateMeta
    {
        get => _shieldDateMeta;
        private set => SetProperty(ref _shieldDateMeta, value);
    }

    public string ShieldSpecHeadline
    {
        get => _shieldSpecHeadline;
        private set => SetProperty(ref _shieldSpecHeadline, value);
    }

    public string ShieldSpecSubline
    {
        get => _shieldSpecSubline;
        private set => SetProperty(ref _shieldSpecSubline, value);
    }

    public Brush ShieldStatusDotBrush
    {
        get => _shieldStatusDotBrush;
        private set => SetProperty(ref _shieldStatusDotBrush, value);
    }

    public string FocusCtaText
    {
        get => _focusCtaText;
        private set => SetProperty(ref _focusCtaText, value);
    }

    public string ChecklistSummaryText
    {
        get => _checklistSummaryText;
        private set => SetProperty(ref _checklistSummaryText, value);
    }

    public double RuleSeg0Opacity { get => _ruleSeg0Opacity; private set => SetProperty(ref _ruleSeg0Opacity, value); }
    public double RuleSeg1Opacity { get => _ruleSeg1Opacity; private set => SetProperty(ref _ruleSeg1Opacity, value); }
    public double RuleSeg2Opacity { get => _ruleSeg2Opacity; private set => SetProperty(ref _ruleSeg2Opacity, value); }
    public double RuleSeg3Opacity { get => _ruleSeg3Opacity; private set => SetProperty(ref _ruleSeg3Opacity, value); }
    public double RuleSeg4Opacity { get => _ruleSeg4Opacity; private set => SetProperty(ref _ruleSeg4Opacity, value); }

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
        _shieldStatusDotBrush = ResolveThemeBrush("SuccessBrush", services.Theme.IsDark);
        ApplyQuoteState();
        _ = RefreshAsync(includeCharts: true);
    }

    public void ToggleFocusLetter(int index)
    {
        if (index < 0 || index >= FocusLetters.Count) return;

        var tile = FocusLetters[index];
        tile.IsArmed = !tile.IsArmed;
        ActiveLetterPrinciple = tile.Principle;

        var armedCount = FocusLetters.Count(l => l.IsArmed);
        FocusChargePercent = armedCount * 20.0;
        FocusChargeLabel = armedCount switch
        {
            5 => "FOCUS LOCKED IN  •  ALL 5 LETTERS ARMED",
            0 => "Tap F·O·C·U·S tiles to lock in (0/5)",
            _ => $"Tap F·O·C·U·S tiles to lock in ({armedCount}/5)"
        };
    }

    public void NextMotivationalQuote()
    {
        _quoteIndex = (_quoteIndex + 1) % MotivationalQuotes.Length;
        ApplyQuoteState();
    }

    private void ApplyQuoteState()
    {
        var (quote, author) = MotivationalQuotes[_quoteIndex];
        CurrentQuoteText = quote;
        CurrentQuoteAuthor = $"— {author}";
        QuoteCounterText = $"{_quoteIndex + 1} / {MotivationalQuotes.Length}";
    }

    public void Dispose()
    {
        _isDisposed = true;
        _iconCache.Clear();
        WeeklySeries = [];
        CategorySeries = [];
        TopApps.Clear();
        TopSites.Clear();
        CategoryBreakdown.Clear();
        HourlySlots.Clear();
        StreakDays.Clear();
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
        var sites = _services.Tracker.GetSiteUsage(selectedDate);
        var preResolvedSiteIcons = PreResolveSiteIconPaths(sites);
        var browserTotalSeconds = dailyApps
            .Where(a => BrowserSiteTracker.IsBrowserProcess(a.ProcessName))
            .Sum(a => a.Seconds);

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

        var focusActive = _services.Focus.IsActive;
        var focusPaused = false;
        var focusRemaining = string.Empty;
        if (focusActive && _services.Focus.Current is { } session)
        {
            focusPaused = session.IsPaused;
            var rem = session.IsPaused
                ? TimeSpan.FromSeconds(Math.Max(0, session.PausedRemainingSeconds))
                : session.EndsAt - DateTimeOffset.Now;
            if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;
            focusRemaining = $"{(int)rem.TotalMinutes:00}:{rem.Seconds:00} left";
        }

        return new DashboardSnapshot(
            today,
            selectedDate,
            _services.Tracker.IsLocked,
            _services.Theme.IsDark,
            Math.Max(30, _services.Settings.DailyFocusGoalMinutes),
            _services.Breaks.EyeBreakStatusText,
            _services.Settings.EyeBreakEnabled,
            focusActive,
            focusPaused,
            focusRemaining,
            dailyApps,
            prevTotal,
            unlocks,
            sites,
            preResolvedSiteIcons,
            browserTotalSeconds,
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
        RefreshTopSites(s.Sites, s.PreResolvedSiteIcons, s.BlockedDomains, s.BrowserTotalSeconds);
        RefreshHourlyStrip(s.HourlyHours);

        foreach (var tile in FocusLetters)
            tile.RefreshTheme();

        if (s.WeeklyTotals is not null)
            RefreshWeeklyChart(s.Today, s.WeeklyTotals, s.IsDark);
        if (s.CategoryTotals is not null)
            RefreshCategories(s.CategoryTotals, selectedTotal, s.SelectedDate, s.IsDark);
        if (s.StreakStats is not null)
        {
            _cachedStreakStats = s.StreakStats;
            ApplyStreakStats(s.StreakStats, s.Today, s.IsDark);
        }

        RefreshEditorialBento(s, selectedTotal);
    }

    private void RefreshEditorialBento(DashboardSnapshot s, int selectedTotal)
    {
        // Split giant hero duration metric ("21 h 32 min" typography layout).
        if (selectedTotal >= 3600)
        {
            var hours = selectedTotal / 3600;
            var mins = (selectedTotal % 3600) / 60;
            HeroPrimaryNumber = hours.ToString();
            HeroPrimaryUnit = "h";
            HeroSecondaryNumber = mins.ToString("00");
            HeroSecondaryUnit = "min";
            HeroSecondaryVisibility = Visibility.Visible;
        }
        else if (selectedTotal >= 60)
        {
            var mins = selectedTotal / 60;
            var secs = selectedTotal % 60;
            HeroPrimaryNumber = mins.ToString();
            HeroPrimaryUnit = "m";
            HeroSecondaryNumber = secs.ToString("00");
            HeroSecondaryUnit = "sec";
            HeroSecondaryVisibility = Visibility.Visible;
        }
        else
        {
            HeroPrimaryNumber = selectedTotal.ToString();
            HeroPrimaryUnit = "s";
            HeroSecondaryNumber = string.Empty;
            HeroSecondaryUnit = string.Empty;
            HeroSecondaryVisibility = Visibility.Collapsed;
        }

        // Tactile left hang-tag telemetry.
        ShieldDateMeta = s.SelectedDate.ToString("ddd, MMM d");
        if (s.FocusActive)
        {
            ShieldTagBanner = s.FocusPaused ? "PAUSED" : "FOCUS ACTIVE";
            ShieldTagDetail = string.IsNullOrEmpty(s.FocusRemainingText) ? "Session running" : s.FocusRemainingText;
            ShieldStatusDotBrush = ResolveThemeBrush(s.FocusPaused ? "WarningBrush" : "SuccessBrush", s.IsDark);
            FocusCtaText = s.FocusPaused ? "Resume focus" : "Active session";
        }
        else
        {
            ShieldTagBanner = s.IsLocked ? "LOCKED" : "ON STANDBY";
            ShieldTagDetail = GoalProgressText;
            ShieldStatusDotBrush = ResolveThemeBrush(s.IsLocked ? "WarningBrush" : "SuccessBrush", s.IsDark);
            FocusCtaText = "Start Focus";
        }

        var topApp = s.DailyApps.FirstOrDefault();
        var topSite = s.Sites.FirstOrDefault();
        var topSiteName = topSite is not null ? BrowserSiteTracker.FormatDisplayName(topSite.Domain) : string.Empty;
        ShieldSpecHeadline = topApp is not null
            ? $"{topApp.FriendlyName} · {ScreenTimeDatabase.FormatDuration(topApp.Seconds)}"
            : "Waiting for app telemetry";
        ShieldSpecSubline = topSite is not null
            ? $"Top site: {topSiteName} ({FormatOpenCount(topSite.Visits)})"
            : FocusRatioText;

        // Top-right card 3-node timeline.
        var prodMins = (int)Math.Round(s.DailyApps.Where(a => a.Category is AppCategory.Productivity or AppCategory.Development).Sum(a => a.Seconds) / 60.0);
        HeroTimelineItems.Clear();
        HeroTimelineItems.Add(new HeroTimelineItem
        {
            Label = "Peak window",
            Title = PeakHourTitle.StartsWith("Peak window:", StringComparison.Ordinal) ? PeakHourTitle["Peak window:".Length..].Trim() : "Scanning hours",
            Subtitle = topApp is not null ? $"Most active: {topApp.FriendlyName}" : "No sessions logged yet",
            IsActive = false
        });
        HeroTimelineItems.Add(new HeroTimelineItem
        {
            Label = "Focus work",
            Title = s.FocusActive ? $"Session {ShieldTagDetail}" : $"{prodMins}m work & dev logged",
            Subtitle = $"{WorkDevPercentText} focus ratio today",
            IsActive = true
        });
        HeroTimelineItems.Add(new HeroTimelineItem
        {
            Label = "Top site",
            Title = topSite is not null ? topSiteName : "Zero-extension tracker",
            Subtitle = topSite is not null ? $"{ScreenTimeDatabase.FormatDuration(topSite.Seconds)} · {FormatOpenCount(topSite.Visits)}" : "Browse to log domains",
            IsActive = false
        });

        // Bottom-right ruled checklist card ("X of 5 met").
        var streakCompleted = _cachedStreakStats?.CompletedToday ?? false;
        var streakDays = _cachedStreakStats?.CurrentStreak ?? 0;
        var blockCount = s.BlockedDomains.Count;

        var rules = new List<FocusRuleItem>
        {
            new()
            {
                Title = "Foreground screen tracker",
                Subtitle = s.IsLocked ? "Workstation locked · paused safely" : "Polling active apps & browser tabs",
                MetricText = s.IsLocked ? "idle" : "live",
                IsMet = !s.IsLocked
            },
            new()
            {
                Title = "Focus vs distraction ratio",
                Subtitle = $"{WorkDevPercentText} work/dev · {DistractionPercentText} social/games",
                MetricText = WorkDevPercentText,
                IsMet = selectedTotal > 0 && WorkDevPercent >= 50
            },
            new()
            {
                Title = "Daily work target",
                Subtitle = GoalProgressText,
                MetricText = $"{WorkDevPercent:0}%",
                IsMet = s.DailyApps.Where(a => a.Category is AppCategory.Productivity or AppCategory.Development).Sum(a => a.Seconds) >= s.GoalMinutes * 60
            },
            new()
            {
                Title = "Daily focus streak",
                Subtitle = TodayStreakStatus,
                MetricText = $"{streakDays}d",
                IsMet = streakCompleted || s.FocusActive
            },
            new()
            {
                Title = "Break & domain shield",
                Subtitle = $"{s.EyeBreakStatusText} · {blockCount} blocked rule{(blockCount == 1 ? "" : "s")}",
                MetricText = s.EyeBreakEnabled ? "on" : "off",
                IsMet = s.EyeBreakEnabled
            }
        };

        ChecklistItems.Clear();
        foreach (var r in rules)
            ChecklistItems.Add(r);

        var metCount = rules.Count(r => r.IsMet);
        ChecklistSummaryText = $"{metCount} of {rules.Count} met";
        RuleSeg0Opacity = metCount >= 1 ? 0.96 : 0.22;
        RuleSeg1Opacity = metCount >= 2 ? 0.96 : 0.22;
        RuleSeg2Opacity = metCount >= 3 ? 0.96 : 0.22;
        RuleSeg3Opacity = metCount >= 4 ? 0.96 : 0.22;
        RuleSeg4Opacity = metCount >= 5 ? 0.96 : 0.22;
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

    private static Dictionary<string, string> PreResolveSiteIconPaths(List<SiteUsageRecord> rawSites)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var localFolder = ApplicationData.Current.LocalFolder.Path;
            var faviconDir = Path.Combine(localFolder, "favicons");
            var generatedDir = Path.Combine(localFolder, "generated_icons");

            foreach (var entry in rawSites)
            {
                var display = BrowserSiteTracker.FormatDisplayName(entry.Domain);
                var key = display.Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(key) || map.ContainsKey(key)) continue;

                var safeFile = string.Concat(key.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' ? ch : '_')) + ".png";
                var cachePath = Path.Combine(faviconDir, safeFile);
                if (File.Exists(cachePath))
                {
                    map[key] = cachePath;
                    continue;
                }

                try
                {
                    var fallback = FallbackIconGenerator.EnsureSiteFallbackIcon(display, generatedDir);
                    if (!string.IsNullOrEmpty(fallback))
                        map[key] = fallback;
                }
                catch { }
            }
        }
        catch { }

        return map;
    }

    /// <summary>Updates top sites list from pre-queried background snapshot.</summary>
    private void RefreshTopSites(
        List<SiteUsageRecord> rawSites,
        IReadOnlyDictionary<string, string> preResolvedIcons,
        HashSet<string> blocked,
        int browserTotalSeconds)
    {
        // Normalize & merge any legacy synthetic names (e.g. "new-tab & internal") into friendly display buckets ("Browser Tab").
        var merged = new Dictionary<string, SiteUsageRecord>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in rawSites)
        {
            var normalizedKey = BrowserSiteTracker.FormatDisplayName(entry.Domain);
            if (merged.TryGetValue(normalizedKey, out var cur))
            {
                merged[normalizedKey] = cur with
                {
                    Seconds = cur.Seconds + entry.Seconds,
                    Visits = Math.Max(1, cur.Visits) + Math.Max(1, entry.Visits)
                };
            }
            else
            {
                merged[normalizedKey] = entry with { Domain = normalizedKey };
            }
        }
        var sites = merged.Values.OrderByDescending(x => x.Seconds).ToList();

        if (sites.Count > 0 && browserTotalSeconds > 0)
        {
            var totalOpens = sites.Sum(s => Math.Max(1, s.Visits));
            TopSitesSummaryText = $"{sites.Count} site{(sites.Count == 1 ? "" : "s")} • {FormatOpenCount(totalOpens)} • Browser: {ScreenTimeDatabase.FormatDuration(browserTotalSeconds)}";
        }
        else if (browserTotalSeconds > 0)
        {
            TopSitesSummaryText = $"Browser total: {ScreenTimeDatabase.FormatDuration(browserTotalSeconds)}";
        }
        else
        {
            TopSitesSummaryText = "Zero-extension browser detection";
        }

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
                var canBlock = !BrowserSiteTracker.IsSyntheticSiteBucket(s.Domain);
                item.DisplayName = BrowserSiteTracker.FormatDisplayName(s.Domain);
                item.CategoryText = $"{s.Category}  •  {FormatOpenCount(s.Visits)}";
                item.DurationText = ScreenTimeDatabase.FormatDuration(s.Seconds);
                item.ProgressPercent = Math.Clamp(s.Seconds * 100.0 / maxSecs, 2, 100);
                item.CanBlock = canBlock;
                item.IsBlocked = canBlock && blocked.Contains(s.Domain);
                if (item.IconSource is null)
                    EnsureSiteIcon(item, preResolvedIcons);
            }
            return;
        }

        TopSites.Clear();
        foreach (var s in sites)
        {
            var canBlock = !BrowserSiteTracker.IsSyntheticSiteBucket(s.Domain);
            var item = new TopSiteItem
            {
                Domain = s.Domain,
                DisplayName = BrowserSiteTracker.FormatDisplayName(s.Domain),
                CategoryText = $"{s.Category}  •  {FormatOpenCount(s.Visits)}",
                DurationText = ScreenTimeDatabase.FormatDuration(s.Seconds),
                ProgressPercent = Math.Clamp(s.Seconds * 100.0 / maxSecs, 2, 100),
                CanBlock = canBlock,
                IsBlocked = canBlock && blocked.Contains(s.Domain)
            };
            EnsureSiteIcon(item, preResolvedIcons);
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

    private static string FormatOpenCount(int visits)
    {
        var count = Math.Max(1, visits);
        return $"{count} open{(count == 1 ? "" : "s")}";
    }

    private void RefreshTopApps(List<AppUsageRecord> dailyApps)
    {
        if (dailyApps.Count > 0)
        {
            var totalOpens = dailyApps.Sum(a => Math.Max(1, a.Visits));
            TopAppsSummaryText = $"{dailyApps.Count} app{(dailyApps.Count == 1 ? "" : "s")} • {FormatOpenCount(totalOpens)}";
        }
        else
        {
            TopAppsSummaryText = "Active foreground time";
        }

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
                item.CategoryText = $"{app.Category}  •  {FormatOpenCount(app.Visits)}";
                item.DurationText = ScreenTimeDatabase.FormatDuration(app.Seconds);
                item.ProgressPercent = Math.Clamp(app.Seconds * 100.0 / maxSecs, 2, 100);
                item.IconSource ??= ResolveAppIconSource(app);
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
                CategoryText = $"{app.Category}  •  {FormatOpenCount(app.Visits)}",
                DurationText = ScreenTimeDatabase.FormatDuration(app.Seconds),
                ProgressPercent = Math.Clamp(app.Seconds * 100.0 / maxSecs, 2, 100),
                IconSource = ResolveAppIconSource(app)
            });
        }
    }

    private ImageSource? ResolveAppIconSource(AppUsageRecord app)
    {
        var extracted = LoadIcon(app.IconPath);
        if (extracted is not null)
            return extracted;

        try
        {
            var generatedPath = FallbackIconGenerator.EnsureAppFallbackIcon(
                app.ProcessName, app.FriendlyName, app.Category, GetGeneratedIconCacheDir());
            return LoadIcon(generatedPath);
        }
        catch
        {
            return null;
        }
    }

    private static string GetGeneratedIconCacheDir() =>
        Path.Combine(ApplicationData.Current.LocalFolder.Path, "generated_icons");

    private void RefreshCategories(List<CategoryTotal> cats, int dayTotal, DateOnly selectedDate, bool isDark)
    {
        var sig = $"{selectedDate}|{dayTotal}|{isDark}|{string.Join(",", cats.Select(c => $"{(int)c.Category}:{c.TotalSeconds}"))}";
        if (sig == _lastCategorySignature)
            return;
        _lastCategorySignature = sig;

        HasCategories = cats.Count > 0 && dayTotal > 0;

        CategoryBreakdown.Clear();
        var pieList = new List<ISeries>();

        foreach (var cat in cats)
        {
            var sk = CategoryColors.GetValueOrDefault(cat.Category, new SKColor(168, 151, 139));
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

    private void EnsureSiteIcon(TopSiteItem item, IReadOnlyDictionary<string, string> preResolvedIcons)
    {
        var domain = item.Domain.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(domain)) return;

        var cacheDir = Path.Combine(ApplicationData.Current.LocalFolder.Path, "favicons");
        var safeFile = string.Concat(domain.Select(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' ? ch : '_')) + ".png";
        var cachePath = Path.Combine(cacheDir, safeFile);

        if (_iconCache.TryGetValue(cachePath, out var memCached) && memCached is not null)
        {
            item.IconSource = memCached;
            return;
        }

        if (preResolvedIcons.TryGetValue(domain, out var resolvedPath))
        {
            item.IconSource = LoadIcon(resolvedPath, skipExistsCheck: true);
            if (string.Equals(resolvedPath, cachePath, StringComparison.OrdinalIgnoreCase))
                return;
        }

        // Only query remote favicon services for real external domains.
        if (BrowserSiteTracker.IsSyntheticSiteBucket(domain) ||
            domain.StartsWith("localhost", StringComparison.Ordinal) ||
            domain.StartsWith("127.0.0.1", StringComparison.Ordinal) ||
            FailedFavicons.ContainsKey(domain))
        {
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

                if (File.Exists(cachePath))
                {
                    _dispatcher?.TryEnqueue(() =>
                    {
                        if (!_isDisposed)
                            item.IconSource = LoadIcon(cachePath, skipExistsCheck: true);
                    });
                    return;
                }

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
                    var tmpPath = cachePath + ".tmp";
                    await File.WriteAllBytesAsync(tmpPath, iconBytes).ConfigureAwait(false);
                    File.Move(tmpPath, cachePath, overwrite: true);
                    if (!_isDisposed)
                        _dispatcher?.TryEnqueue(() =>
                        {
                            if (!_isDisposed)
                                item.IconSource = LoadIcon(cachePath, skipExistsCheck: true);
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

    private ImageSource? LoadIcon(string iconPath, bool skipExistsCheck = false)
    {
        if (string.IsNullOrEmpty(iconPath))
            return null;

        if (_iconCache.TryGetValue(iconPath, out var cached))
            return cached;

        if (!skipExistsCheck && !File.Exists(iconPath))
            return null;

        try
        {
            if (_iconCache.Count > 120)
                _iconCache.Clear();

            var bmp = new BitmapImage
            {
                DecodePixelWidth = 40,
                UriSource = new Uri(iconPath)
            };
            _iconCache[iconPath] = bmp;
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
