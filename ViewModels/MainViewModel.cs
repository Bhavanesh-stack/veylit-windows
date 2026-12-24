using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Veylit.Models;
using Veylit.Services;

namespace Veylit.ViewModels;

public sealed class IslandTabViewModel : ObservableObject
{
    private bool _isSelected;

    public required IslandTab Tab { get; init; }
    public required string Title { get; init; }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class TaskItemViewModel : ObservableObject
{
    private bool _isCompleted;
    private string _title = string.Empty;
    private string _timeLabel = string.Empty;

    public event Action<TaskItemViewModel, bool>? CompletionToggled;

    public required string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public string TimeLabel
    {
        get => _timeLabel;
        set => SetProperty(ref _timeLabel, value);
    }

    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (SetProperty(ref _isCompleted, value))
            {
                CompletionToggled?.Invoke(this, value);
            }
        }
    }
}

public sealed class LinkItemViewModel : ObservableObject
{
    public required string Title { get; init; }
    public required string Subtitle { get; init; }
    public required string Target { get; init; }
    public required string Monogram { get; init; }
    public required Brush AccentBrush { get; init; }
}

public sealed class EyeGridDayViewModel : ObservableObject
{
    private static readonly string[] EyePathLookup =
    [
        "M 2.2,5.8 Q 4.5,2.2 6.8,5.8 M 9.2,5.8 Q 11.5,2.2 13.8,5.8",
        "M 2.2,4.4 L 6.8,4.4 M 4.5,4.7 A 1.35,1.35 0 1 1 4.49,4.69 M 9.2,4.4 L 13.8,4.4 M 11.5,4.7 A 1.35,1.35 0 1 1 11.49,4.69",
        "M 2.2,3.2 L 6.6,4.5 M 9.4,4.5 L 13.8,3.2 M 4.5,5.6 A 1.25,1.25 0 1 1 4.49,5.59 M 11.5,5.6 A 1.25,1.25 0 1 1 11.49,5.59",
        "M 4.5,3.8 A 1.5,1.7 0 1 1 4.49,3.79 M 9.2,5.4 Q 11.5,3.2 13.8,5.4",
        "M 2.4,4.2 Q 4.5,6.4 6.6,4.2 M 9.4,4.2 Q 11.5,6.4 13.6,4.2"
    ];

    private static readonly Brush[] MoodTileBrushes =
    [
        CreateFrozenBrush(0xFB, 0x92, 0x3C),
        CreateFrozenBrush(0xFA, 0xCC, 0x15),
        CreateFrozenBrush(0x2D, 0xD4, 0xBF),
        CreateFrozenBrush(0xF4, 0x72, 0xB6),
        CreateFrozenBrush(0x38, 0xBD, 0xF8)
    ];

    private MiniEyeMood? _mood;
    private int _tasksDoneCount;

    public DateTime Date { get; init; }
    public string DateKey { get; init; } = string.Empty;
    public bool IsCurrentMonth { get; init; }
    public bool IsToday { get; init; }
    public bool IsFuture { get; init; }

    public bool CanInteract => IsCurrentMonth && !IsFuture;
    public bool ShowEmptyDot => IsCurrentMonth && !_mood.HasValue;
    public bool HasMood => IsCurrentMonth && _mood.HasValue;
    public double CellOpacity => IsFuture ? 0.35 : 1.0;

    public MiniEyeMood? Mood
    {
        get => _mood;
        set
        {
            if (SetProperty(ref _mood, value))
            {
                OnPropertyChanged(nameof(HasMood));
                OnPropertyChanged(nameof(ShowEmptyDot));
                OnPropertyChanged(nameof(TileBrush));
                OnPropertyChanged(nameof(EyePathData));
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public int TasksDoneCount
    {
        get => _tasksDoneCount;
        set
        {
            if (SetProperty(ref _tasksDoneCount, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public Brush TileBrush => _mood.HasValue ? MoodTileBrushes[(int)_mood.Value] : Brushes.Transparent;
    public string EyePathData => _mood.HasValue ? EyePathLookup[(int)_mood.Value] : string.Empty;

    public string ToolTipText
    {
        get
        {
            if (!IsCurrentMonth) return string.Empty;
            string dateLabel = Date.ToString("MMM d");
            if (IsFuture) return $"{dateLabel} • Upcoming";
            string moodLabel = _mood.HasValue ? _mood.Value.ToString() : "Empty";
            string taskLabel = _tasksDoneCount == 1 ? "1 task" : $"{_tasksDoneCount} tasks";
            return $"{dateLabel} • {moodLabel} • {taskLabel}";
        }
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>
/// Central state-machine and mascot priority ViewModel for Veylit.
/// Coordinates Compact/Peek/Expanded states, Edge-Peek auto-hide, horizontal drag position,
/// fullscreen hide, global summon hotkey, 8 mascot expressions, and real Eye Grid history.
/// </summary>
public sealed class MainViewModel : ObservableObject, IDisposable
{
    private const int DefaultFocusDurationSeconds = 25 * 60;

    private static readonly Brush[] LinkAccentBrushes =
    [
        CreateFrozenBrush(0xFB, 0x92, 0x3C),
        CreateFrozenBrush(0xFA, 0xCC, 0x15),
        CreateFrozenBrush(0x2D, 0xD4, 0xBF),
        CreateFrozenBrush(0xF4, 0x72, 0xB6),
        CreateFrozenBrush(0x38, 0xBD, 0xF8)
    ];

    private static readonly FontFamily DefaultTaskFontFamily = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily HandwritingTaskFontFamily = ResolveHandwritingFontFamily();

    private readonly SpringAnimator _spring;
    private readonly SystemHardwareMonitor _hardwareMonitor;
    private readonly DispatcherTimer _hoverEnterTimer;
    private readonly DispatcherTimer _hoverExitTimer;
    private readonly DispatcherTimer _edgePeekTimer;
    private readonly DispatcherTimer _transientTimer;
    private readonly DispatcherTimer _glowPulseTimer;
    private readonly DispatcherTimer _idleBlinkTimer;
    private readonly DispatcherTimer _inactivityTimer;
    private readonly DispatcherTimer _focusTimer;

    private IslandMode _mode = IslandMode.Compact;
    private IslandTab _selectedTab = IslandTab.Tasks;

    // Mascot State Machine
    private MascotExpression _mascotExpression = MascotExpression.Idle;
    private MascotExpression? _transientExpression;
    private MascotReactionKind _mascotReactionKind = MascotReactionKind.None;
    private int _mascotReactionNonce;
    private double _peekLookX;
    private double _peekLookY;
    private bool _isSleepyIdle;
    private bool _isGlowPulsing;

    private double _pillWidth = IslandMetrics.CompactWidth;
    private double _pillHeight = IslandMetrics.CompactHeight;
    private double _pillCornerRadiusValue = IslandMetrics.CompactCornerRadius;
    private double _pillOffsetY = IslandMetrics.PillRestTopOffset;

    private bool _isIslandVisible = true;
    private bool _isHiddenByFullscreen;
    private bool _isEdgePeeked;
    private bool _isDragging;
    private bool _isPrivacyMode;
    private DateTime _hoverEnteredAtUtc = DateTime.MinValue;
    private DateTime _suppressHoverUntilUtc = DateTime.MinValue;

    // Persisted Settings & Calendar Entries
    private int _accentIndex;
    private EyePack _selectedEyePack = EyePack.HandDrawnInk;
    private bool _unlockAllEyePacks;
    private bool _useHandwritingFont;
    private bool _autoHideEdgePeek = true;
    private double _windowLeftOffset;
    private SummonHotkeyOption _summonHotkey = SummonHotkeyOption.CtrlShiftV;
    private Dictionary<string, EyeGridLogEntry> _eyeGridEntries = new(StringComparer.Ordinal);

    // Tasks
    private string _newTaskTitle = string.Empty;
    private int _tasksRemainingCount;
    private string _taskProgressText = string.Empty;
    private string _peekSummaryText = string.Empty;

    // Eye Grid Calendar
    private DateTime _displayedMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private int _eyeGridRowCount = 5;
    private int _trackedDays;
    private int _streakDays;

    // Focus Timer
    private int _focusRemainingSeconds = DefaultFocusDurationSeconds;
    private bool _isFocusRunning;

    public ObservableCollection<IslandTabViewModel> Tabs { get; }
    public ObservableCollection<TaskItemViewModel> Tasks { get; }
    public ObservableCollection<LinkItemViewModel> Links { get; }
    public ObservableCollection<EyeGridDayViewModel> EyeGridDays { get; }

    public ICommand SelectTabCommand { get; }
    public ICommand CollapseCommand { get; }
    public ICommand AddTaskCommand { get; }
    public ICommand ToggleTaskCommand { get; }
    public ICommand RemoveTaskCommand { get; }
    public ICommand OpenLinkCommand { get; }
    public ICommand RemoveLinkCommand { get; }
    public ICommand ToggleFocusCommand { get; }
    public ICommand ResetFocusCommand { get; }
    public ICommand CycleAccentColorCommand { get; }
    public ICommand CycleEyePackCommand { get; }
    public ICommand ToggleHandwritingCommand { get; }
    public ICommand TogglePrivacyModeCommand { get; }
    public ICommand PrevMonthCommand { get; }
    public ICommand NextMonthCommand { get; }

    public Brush GrainOverlayBrush => GrainOverlayService.Brush;

    public event Action<bool>? EffectiveVisibilityChanged;
    public event Action<bool>? ScreenSharePrivacyChanged;
    public event Action<string>? AccentHexChanged;
    public event Action<SummonHotkeyOption>? SummonHotkeyChanged;
    public event Action? PositionResetRequested;
    public event Action? ExpandedRequested;
    public event Action<bool>? CollapsedRequested;

    public MainViewModel()
    {
        LoadPersistedSettings();

        Tabs = new ObservableCollection<IslandTabViewModel>
        {
            new() { Tab = IslandTab.Tasks, Title = "Tasks", IsSelected = true },
            new() { Tab = IslandTab.Links, Title = "Links" },
            new() { Tab = IslandTab.EyeGrid, Title = "Eye Grid" },
            new() { Tab = IslandTab.Focus, Title = "Focus" }
        };

        Tasks = new ObservableCollection<TaskItemViewModel>();
        SeedInitialTasks();

        Links = new ObservableCollection<LinkItemViewModel>();
        SeedInitialLinks();

        EyeGridDays = new ObservableCollection<EyeGridDayViewModel>();
        BuildMonthlyEyeGrid();
        RecomputeEyeGridStats();

        SelectTabCommand = new RelayCommand(param =>
        {
            if (param is IslandTab tab) SelectTab(tab);
        });
        CollapseCommand = new RelayCommand(() => Collapse(restoreFocus: true));
        AddTaskCommand = new RelayCommand(AddTaskFromInput);
        ToggleTaskCommand = new RelayCommand(param =>
        {
            if (param is TaskItemViewModel task) task.IsCompleted = !task.IsCompleted;
        });
        RemoveTaskCommand = new RelayCommand(param =>
        {
            if (param is TaskItemViewModel task) RemoveTask(task);
        });
        OpenLinkCommand = new RelayCommand(param =>
        {
            if (param is LinkItemViewModel link) LaunchLink(link);
        });
        RemoveLinkCommand = new RelayCommand(param =>
        {
            if (param is LinkItemViewModel link) Links.Remove(link);
        });
        ToggleFocusCommand = new RelayCommand(ToggleFocus);
        ResetFocusCommand = new RelayCommand(ResetFocus);
        CycleAccentColorCommand = new RelayCommand(CycleAccentColor);
        CycleEyePackCommand = new RelayCommand(CycleEyePack);
        ToggleHandwritingCommand = new RelayCommand(ToggleHandwritingFont);
        TogglePrivacyModeCommand = new RelayCommand(TogglePrivacyMode);
        PrevMonthCommand = new RelayCommand(GoPrevMonth);
        NextMonthCommand = new RelayCommand(GoNextMonth, () => CanGoNextMonth);

        _spring = new SpringAnimator(
            IslandMetrics.CompactWidth,
            IslandMetrics.CompactHeight,
            IslandMetrics.CompactCornerRadius,
            IslandMetrics.PillRestTopOffset,
            OnSpringFrame);

        _hoverEnterTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(IslandMetrics.HoverEnterDelayMs)
        };
        _hoverEnterTimer.Tick += OnHoverEnterTimerTick;

        _hoverExitTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(IslandMetrics.HoverExitDelayMs)
        };
        _hoverExitTimer.Tick += OnHoverExitTimerTick;

        _edgePeekTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(IslandMetrics.EdgePeekDelayMs)
        };
        _edgePeekTimer.Tick += OnEdgePeekTimerTick;

        _transientTimer = new DispatcherTimer(DispatcherPriority.Input);
        _transientTimer.Tick += OnTransientTimerTick;

        _glowPulseTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(IslandMetrics.ReactionDurationMs)
        };
        _glowPulseTimer.Tick += OnGlowPulseTimerTick;

        _idleBlinkTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(IslandMetrics.IdleBlinkIntervalMs)
        };
        _idleBlinkTimer.Tick += OnIdleBlinkTimerTick;

        _inactivityTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(IslandMetrics.SleepyInactivityMinutes)
        };
        _inactivityTimer.Tick += OnInactivityTimerTick;
        _inactivityTimer.Start();

        _focusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _focusTimer.Tick += OnFocusTimerTick;

        _hardwareMonitor = new SystemHardwareMonitor(Application.Current.Dispatcher);
        _hardwareMonitor.VolumeChanged += OnSystemVolumeChanged;
        _hardwareMonitor.BrightnessChanged += OnSystemBrightnessChanged;

        RefreshTaskDerivedState();
        ResolveMascotState();
        ScheduleEdgePeekIfEligible();
    }

    // --- Mode & Geometry Properties ---

    public IslandMode Mode
    {
        get => _mode;
        private set
        {
            if (SetProperty(ref _mode, value))
            {
                OnPropertyChanged(nameof(IsCompact));
                OnPropertyChanged(nameof(IsPeek));
                OnPropertyChanged(nameof(IsExpanded));
                OnPropertyChanged(nameof(ShowBottomGlow));
            }
        }
    }

    public bool IsCompact => _mode == IslandMode.Compact;
    public bool IsPeek => _mode == IslandMode.Peek;
    public bool IsExpanded => _mode == IslandMode.Expanded;
    public bool ShowBottomGlow => _mode is IslandMode.Peek or IslandMode.Expanded || _isGlowPulsing || _isEdgePeeked;

    public bool IsGlowPulsing
    {
        get => _isGlowPulsing;
        private set
        {
            if (SetProperty(ref _isGlowPulsing, value))
            {
                OnPropertyChanged(nameof(ShowBottomGlow));
            }
        }
    }

    public bool IsEdgePeeked
    {
        get => _isEdgePeeked;
        private set
        {
            if (SetProperty(ref _isEdgePeeked, value))
            {
                OnPropertyChanged(nameof(ShowBottomGlow));
            }
        }
    }

    public bool AutoHideEdgePeek
    {
        get => _autoHideEdgePeek;
        private set => SetProperty(ref _autoHideEdgePeek, value);
    }

    public double WindowLeftOffset
    {
        get => _windowLeftOffset;
        private set => SetProperty(ref _windowLeftOffset, value);
    }

    public SummonHotkeyOption SummonHotkey
    {
        get => _summonHotkey;
        private set => SetProperty(ref _summonHotkey, value);
    }

    public IslandTab SelectedTab
    {
        get => _selectedTab;
        private set
        {
            if (SetProperty(ref _selectedTab, value))
            {
                OnPropertyChanged(nameof(IsTasksTabActive));
                OnPropertyChanged(nameof(IsLinksTabActive));
                OnPropertyChanged(nameof(IsEyeGridTabActive));
                OnPropertyChanged(nameof(IsFocusTabActive));
            }
        }
    }

    public bool IsTasksTabActive => _selectedTab == IslandTab.Tasks;
    public bool IsLinksTabActive => _selectedTab == IslandTab.Links;
    public bool IsEyeGridTabActive => _selectedTab == IslandTab.EyeGrid;
    public bool IsFocusTabActive => _selectedTab == IslandTab.Focus;

    // --- Mascot State Properties ---

    public MascotExpression MascotExpression
    {
        get => _mascotExpression;
        private set => SetProperty(ref _mascotExpression, value);
    }

    public MascotReactionKind MascotReactionKind
    {
        get => _mascotReactionKind;
        private set => SetProperty(ref _mascotReactionKind, value);
    }

    public int MascotReactionNonce
    {
        get => _mascotReactionNonce;
        private set => SetProperty(ref _mascotReactionNonce, value);
    }

    public double PeekLookX
    {
        get => _peekLookX;
        private set => SetProperty(ref _peekLookX, value);
    }

    public double PeekLookY
    {
        get => _peekLookY;
        private set => SetProperty(ref _peekLookY, value);
    }

    public EyePack SelectedEyePack
    {
        get => _selectedEyePack;
        private set
        {
            if (SetProperty(ref _selectedEyePack, value))
            {
                OnPropertyChanged(nameof(EffectiveEyePack));
                OnPropertyChanged(nameof(EyePackDisplayName));
            }
        }
    }

    public bool UnlockAllEyePacks
    {
        get => _unlockAllEyePacks;
        private set
        {
            if (SetProperty(ref _unlockAllEyePacks, value))
            {
                OnPropertyChanged(nameof(IsSharinganUnlocked));
                OnPropertyChanged(nameof(EffectiveEyePack));
                OnPropertyChanged(nameof(EyePackDisplayName));
            }
        }
    }

    public bool IsSharinganUnlocked => _streakDays >= 7 || _unlockAllEyePacks;

    public EyePack EffectiveEyePack
    {
        get
        {
            if (_selectedEyePack == EyePack.SharinganFocus && IsSharinganUnlocked)
            {
                return EyePack.SharinganFocus;
            }

            if (IsSharinganUnlocked && (_isFocusRunning || (_mode == IslandMode.Expanded && _selectedTab == IslandTab.Focus)))
            {
                return EyePack.SharinganFocus;
            }

            return _selectedEyePack == EyePack.SharinganFocus ? EyePack.HandDrawnInk : _selectedEyePack;
        }
    }

    public string EyePackDisplayName => EffectiveEyePack switch
    {
        EyePack.MinimalGeometric => "Minimal",
        EyePack.SharinganFocus => "Sharingan",
        _ => "Ink"
    };

    public double PillWidth
    {
        get => _pillWidth;
        private set => SetProperty(ref _pillWidth, value);
    }

    public double PillHeight
    {
        get => _pillHeight;
        private set => SetProperty(ref _pillHeight, value);
    }

    public CornerRadius PillCornerRadius => new(_pillCornerRadiusValue);

    public double PillOffsetY
    {
        get => _pillOffsetY;
        private set => SetProperty(ref _pillOffsetY, value);
    }

    // --- Accent Palette Properties ---

    public string SelectedAccentHex => IslandMetrics.AccentPalette[_accentIndex].Hex;
    public string AccentTooltipText => "Cycle Neon Accent";

    // --- Tasks & Handwriting Font Properties ---

    public string NewTaskTitle
    {
        get => _newTaskTitle;
        set => SetProperty(ref _newTaskTitle, value);
    }

    public int TasksRemainingCount
    {
        get => _tasksRemainingCount;
        private set => SetProperty(ref _tasksRemainingCount, value);
    }

    public string TaskProgressText
    {
        get => _taskProgressText;
        private set => SetProperty(ref _taskProgressText, value);
    }

    public string PeekSummaryText
    {
        get => _peekSummaryText;
        private set => SetProperty(ref _peekSummaryText, value);
    }

    public bool UseHandwritingFont
    {
        get => _useHandwritingFont;
        private set
        {
            if (SetProperty(ref _useHandwritingFont, value))
            {
                OnPropertyChanged(nameof(TaskFontFamily));
                OnPropertyChanged(nameof(TaskFontSize));
                OnPropertyChanged(nameof(TaskLineHeight));
            }
        }
    }

    public FontFamily TaskFontFamily => _useHandwritingFont ? HandwritingTaskFontFamily : DefaultTaskFontFamily;
    public double TaskFontSize => _useHandwritingFont ? 12.5 : 12.0;
    public double TaskLineHeight => _useHandwritingFont ? 20.0 : 16.0;

    // --- Eye Grid Calendar Properties ---

    public string DisplayedMonthText => _displayedMonth.ToString("MMM yyyy");

    public bool CanGoNextMonth =>
        _displayedMonth < new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

    public int EyeGridRowCount
    {
        get => _eyeGridRowCount;
        private set
        {
            if (SetProperty(ref _eyeGridRowCount, value))
            {
                OnPropertyChanged(nameof(EyeGridTileSize));
                OnPropertyChanged(nameof(EyeGridTileRadius));
            }
        }
    }

    public double EyeGridTileSize => _eyeGridRowCount >= 6 ? 20.0 : 24.0;
    public CornerRadius EyeGridTileRadius => new(_eyeGridRowCount >= 6 ? 5.0 : 6.0);

    public string EyeGridStatsText =>
        $"{_trackedDays} {(_trackedDays == 1 ? "Day" : "Days")} Tracked • Streak: {_streakDays}d";

    // --- Focus Properties ---

    public string FocusTimeText
    {
        get
        {
            int mins = _focusRemainingSeconds / 60;
            int secs = _focusRemainingSeconds % 60;
            return $"{mins:D2}:{secs:D2}";
        }
    }

    public bool IsFocusRunning
    {
        get => _isFocusRunning;
        private set
        {
            if (SetProperty(ref _isFocusRunning, value))
            {
                OnPropertyChanged(nameof(FocusToggleGlyph));
                OnPropertyChanged(nameof(FocusStatusLabel));
                OnPropertyChanged(nameof(EffectiveEyePack));
                OnPropertyChanged(nameof(EyePackDisplayName));
            }
        }
    }

    public string FocusToggleGlyph => _isFocusRunning ? "\uE769" : "\uE768";
    public string FocusStatusLabel => _isFocusRunning ? "Deep work active" : "Ready for 25m sprint";

    public double FocusProgress =>
        Math.Clamp(1.0 - ((double)_focusRemainingSeconds / DefaultFocusDurationSeconds), 0.0, 1.0);

    // --- Visibility & Privacy Properties ---

    public bool IsIslandVisible
    {
        get => _isIslandVisible;
        private set
        {
            if (SetProperty(ref _isIslandVisible, value))
            {
                OnPropertyChanged(nameof(IsEffectivelyVisible));
            }
        }
    }

    public bool IsHiddenByFullscreen
    {
        get => _isHiddenByFullscreen;
        private set
        {
            if (SetProperty(ref _isHiddenByFullscreen, value))
            {
                OnPropertyChanged(nameof(IsEffectivelyVisible));
            }
        }
    }

    public bool IsEffectivelyVisible => _isIslandVisible && !_isHiddenByFullscreen;

    public bool IsPrivacyMode
    {
        get => _isPrivacyMode;
        private set
        {
            if (SetProperty(ref _isPrivacyMode, value))
            {
                OnPropertyChanged(nameof(PrivacyTooltipText));
            }
        }
    }

    public string PrivacyTooltipText => _isPrivacyMode
        ? "Privacy ON (Mic muted · Hidden from screen share · Ctrl+Shift+H)"
        : "Privacy Mode (Mute mic & hide from screen share · Ctrl+Shift+H)";

    public bool IsAnimating => _spring.IsRunning;

    // --- Pointer, Drag, Edge-Peek & Hotkey State Machine ---

    public void RecordInteraction()
    {
        bool wasSleepy = _isSleepyIdle;
        _isSleepyIdle = false;
        _inactivityTimer.Stop();
        _inactivityTimer.Start();

        if (wasSleepy)
        {
            ResolveMascotState();
        }
    }

    public void SetDragging(bool dragging)
    {
        _isDragging = dragging;
        if (dragging)
        {
            _hoverEnterTimer.Stop();
            _hoverExitTimer.Stop();
            _edgePeekTimer.Stop();
            if (_isEdgePeeked)
            {
                IsEdgePeeked = false;
                AnimateCurrentState();
            }
        }
        else
        {
            ScheduleEdgePeekIfEligible();
        }
    }

    public void CommitWindowLeftOffset(double offsetDips)
    {
        WindowLeftOffset = Math.Round(offsetDips);
        SaveSettings();
    }

    public void ResetPosition()
    {
        RecordInteraction();
        WindowLeftOffset = 0;
        SaveSettings();
        PositionResetRequested?.Invoke();
    }

    public void SetAutoHideEdgePeek(bool enabled)
    {
        RecordInteraction();
        AutoHideEdgePeek = enabled;
        SaveSettings();

        if (!enabled && _isEdgePeeked)
        {
            IsEdgePeeked = false;
            AnimateCurrentState(SpringPreset.Peek);
        }
        else
        {
            ScheduleEdgePeekIfEligible();
        }
    }

    public void SetSummonHotkey(SummonHotkeyOption option, bool persist = true)
    {
        SummonHotkey = option;
        if (persist) SaveSettings();
        SummonHotkeyChanged?.Invoke(option);
    }

    public void UpdateSummonHotkeyFromFallback(SummonHotkeyOption actualRegisteredOption)
    {
        if (_summonHotkey != actualRegisteredOption)
        {
            SummonHotkey = actualRegisteredOption;
            SaveSettings();
        }
    }

    public void SetFullscreenHidden(bool fullscreenActive)
    {
        if (_isHiddenByFullscreen == fullscreenActive) return;
        if (fullscreenActive && _mode == IslandMode.Expanded)
        {
            Collapse(restoreFocus: false);
        }

        IsHiddenByFullscreen = fullscreenActive;
        EffectiveVisibilityChanged?.Invoke(IsEffectivelyVisible);
    }

    public void HandleSummonHotkey()
    {
        RecordInteraction();

        if (_mode == IslandMode.Expanded)
        {
            Collapse(restoreFocus: true, immediateEdgePeek: _autoHideEdgePeek);
            return;
        }

        // Wake from hidden, fullscreen-hidden, Edge-Peek, or Compact
        bool wasVisible = IsEffectivelyVisible;
        _isHiddenByFullscreen = false;
        _isIslandVisible = true;
        OnPropertyChanged(nameof(IsIslandVisible));
        OnPropertyChanged(nameof(IsHiddenByFullscreen));
        OnPropertyChanged(nameof(IsEffectivelyVisible));
        if (!wasVisible)
        {
            EffectiveVisibilityChanged?.Invoke(true);
        }

        _edgePeekTimer.Stop();
        _hoverEnterTimer.Stop();
        _hoverExitTimer.Stop();
        IsEdgePeeked = false;

        TransitionTo(IslandMode.Expanded, SpringPreset.Grow);
        ExpandedRequested?.Invoke();
        TriggerTransient(MascotExpression.Peek, 650, MascotReactionKind.TinyPop, pulseGlow: false);
    }

    public void OnPillMouseEnter()
    {
        RecordInteraction();
        _hoverExitTimer.Stop();
        _edgePeekTimer.Stop();
        _hoverEnteredAtUtc = DateTime.UtcNow;

        if (!IsEffectivelyVisible || _isDragging)
        {
            return;
        }

        if (_isEdgePeeked)
        {
            IsEdgePeeked = false;
            TransitionTo(IslandMode.Peek, SpringPreset.Peek);
            return;
        }

        if (_mode != IslandMode.Compact || DateTime.UtcNow < _suppressHoverUntilUtc)
        {
            return;
        }

        _hoverEnterTimer.Stop();
        _hoverEnterTimer.Start();
    }

    public void OnPillMouseMove(Point positionInsidePill, double pillWidth, double pillHeight)
    {
        if (pillWidth <= 0 || pillHeight <= 0) return;
        double nx = ((positionInsidePill.X / pillWidth) - 0.5) * 2.0;
        double ny = ((positionInsidePill.Y / pillHeight) - 0.5) * 2.0;
        PeekLookX = Math.Clamp(nx * 2.0, -2.0, 2.0);
        PeekLookY = Math.Clamp(ny * 1.6, -1.6, 1.6);
    }

    public void OnPillMouseLeave()
    {
        _hoverEnterTimer.Stop();
        PeekLookX = 0;
        PeekLookY = 0;

        if (_hoverEnteredAtUtc != DateTime.MinValue && _mode != IslandMode.Expanded && !_isDragging)
        {
            double dwellMs = (DateTime.UtcNow - _hoverEnteredAtUtc).TotalMilliseconds;
            _hoverEnteredAtUtc = DateTime.MinValue;
            if (dwellMs < IslandMetrics.AccidentalHoverThresholdMs)
            {
                TriggerTransient(
                    MascotExpression.Surprised,
                    IslandMetrics.AccidentalHoverSurpriseMs,
                    MascotReactionKind.TinyPop,
                    pulseGlow: false);
            }
        }

        if (_mode == IslandMode.Peek)
        {
            _hoverExitTimer.Stop();
            _hoverExitTimer.Start();
        }
        else if (_mode == IslandMode.Compact)
        {
            ScheduleEdgePeekIfEligible();
        }
    }

    public void OnPillMouseWheel(int wheelDelta)
    {
        RecordInteraction();
        if (_mode == IslandMode.Expanded) return;

        float step = wheelDelta > 0 ? 0.04f : -0.04f;
        var result = _hardwareMonitor.AdjustVolume(step);
        if (result is { } vol)
        {
            ReactToVolume(vol.Percent, vol.Muted);
        }
    }

    public void OnPillClick()
    {
        RecordInteraction();
        _hoverEnterTimer.Stop();
        _hoverExitTimer.Stop();
        _edgePeekTimer.Stop();
        _hoverEnteredAtUtc = DateTime.MinValue;
        IsEdgePeeked = false;

        if (_mode != IslandMode.Expanded)
        {
            TransitionTo(IslandMode.Expanded, SpringPreset.Grow);
            ExpandedRequested?.Invoke();
        }
    }

    public void Collapse(bool restoreFocus, bool immediateEdgePeek = false)
    {
        _hoverEnterTimer.Stop();
        _hoverExitTimer.Stop();
        _edgePeekTimer.Stop();
        _hoverEnteredAtUtc = DateTime.MinValue;
        PeekLookX = 0;
        PeekLookY = 0;

        if (_mode == IslandMode.Compact && !(immediateEdgePeek && !_isEdgePeeked))
        {
            return;
        }

        _suppressHoverUntilUtc = DateTime.UtcNow.AddMilliseconds(IslandMetrics.PostCollapseHoverSuppressMs);
        IsEdgePeeked = immediateEdgePeek && _autoHideEdgePeek;
        TransitionTo(IslandMode.Compact, SpringPreset.Shrink);
        CollapsedRequested?.Invoke(restoreFocus);
    }

    public void SelectTab(IslandTab tab)
    {
        RecordInteraction();
        SelectedTab = tab;
        foreach (var item in Tabs)
        {
            item.IsSelected = item.Tab == tab;
        }
        ResolveMascotState();
    }

    public void ToggleVisibility() => SetVisibility(!IsIslandVisible);

    public void SetVisibility(bool visible)
    {
        if (IsIslandVisible == visible) return;

        if (!visible)
        {
            Collapse(restoreFocus: false);
        }
        else
        {
            IsEdgePeeked = false;
        }

        IsIslandVisible = visible;
        EffectiveVisibilityChanged?.Invoke(IsEffectivelyVisible);
        ResolveMascotState();
        ScheduleEdgePeekIfEligible();
    }

    // --- Privacy / Vanish Mode ---

    public void TogglePrivacyMode() => SetPrivacyMode(!IsPrivacyMode);

    public void SetPrivacyMode(bool enabled)
    {
        RecordInteraction();
        if (IsPrivacyMode == enabled) return;

        IsPrivacyMode = enabled;
        _hardwareMonitor.SetMicrophoneMute(enabled);
        ScreenSharePrivacyChanged?.Invoke(enabled);
        TriggerTransient(MascotExpression.Proud, 900, MascotReactionKind.WinkVanish, pulseGlow: false);
    }

    // --- Accent Palette & Settings ---

    public void CycleAccentColor()
    {
        RecordInteraction();
        _accentIndex = (_accentIndex + 1) % IslandMetrics.AccentPalette.Count;
        OnPropertyChanged(nameof(SelectedAccentHex));
        AccentHexChanged?.Invoke(SelectedAccentHex);
        SaveSettings();
    }

    public void SelectEyePack(EyePack pack)
    {
        if (pack == EyePack.SharinganFocus && !IsSharinganUnlocked) return;
        SelectedEyePack = pack;
        SaveSettings();
        ResolveMascotState();
    }

    public void CycleEyePack()
    {
        RecordInteraction();
        EyePack next = SelectedEyePack switch
        {
            EyePack.HandDrawnInk => EyePack.MinimalGeometric,
            EyePack.MinimalGeometric => IsSharinganUnlocked ? EyePack.SharinganFocus : EyePack.HandDrawnInk,
            EyePack.SharinganFocus => EyePack.HandDrawnInk,
            _ => EyePack.HandDrawnInk
        };
        SelectEyePack(next);
    }

    public void SetUnlockAllEyePacks(bool unlocked)
    {
        UnlockAllEyePacks = unlocked;
        if (!unlocked && SelectedEyePack == EyePack.SharinganFocus && !IsSharinganUnlocked)
        {
            SelectedEyePack = EyePack.HandDrawnInk;
        }
        SaveSettings();
        ResolveMascotState();
    }

    public void ToggleHandwritingFont()
    {
        RecordInteraction();
        UseHandwritingFont = !UseHandwritingFont;
        SaveSettings();
    }

    // --- Eye Grid Calendar Interactions ---

    public void CycleEyeGridDayMood(EyeGridDayViewModel day)
    {
        if (!day.CanInteract) return;
        RecordInteraction();

        MiniEyeMood? nextMood = day.Mood switch
        {
            null => MiniEyeMood.Happy,
            MiniEyeMood.Happy => MiniEyeMood.Calm,
            MiniEyeMood.Calm => MiniEyeMood.Focused,
            MiniEyeMood.Focused => MiniEyeMood.Wink,
            MiniEyeMood.Wink => MiniEyeMood.Tired,
            MiniEyeMood.Tired => null,
            _ => null
        };

        ApplyDayEntry(day, nextMood, day.TasksDoneCount);
    }

    public void ClearEyeGridDay(EyeGridDayViewModel day)
    {
        if (!day.CanInteract) return;
        RecordInteraction();
        ApplyDayEntry(day, null, day.TasksDoneCount);
    }

    private void ApplyDayEntry(EyeGridDayViewModel day, MiniEyeMood? mood, int tasksDone)
    {
        day.Mood = mood;
        day.TasksDoneCount = tasksDone;

        if (!mood.HasValue && tasksDone <= 0)
        {
            _eyeGridEntries.Remove(day.DateKey);
        }
        else
        {
            _eyeGridEntries[day.DateKey] = new EyeGridLogEntry
            {
                Mood = mood,
                TasksDone = tasksDone
            };
        }

        RecomputeEyeGridStats();
        SaveSettings();
    }

    private void LogTodayCompletion(MiniEyeMood defaultMood, bool incrementTaskCount)
    {
        string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
        if (!_eyeGridEntries.TryGetValue(todayKey, out EyeGridLogEntry? entry))
        {
            entry = new EyeGridLogEntry { Mood = defaultMood, TasksDone = 0 };
            _eyeGridEntries[todayKey] = entry;
        }
        else if (!entry.Mood.HasValue)
        {
            entry.Mood = defaultMood;
        }

        if (incrementTaskCount)
        {
            entry.TasksDone++;
        }

        foreach (var cell in EyeGridDays)
        {
            if (cell.IsToday)
            {
                cell.Mood = entry.Mood;
                cell.TasksDoneCount = entry.TasksDone;
                break;
            }
        }

        RecomputeEyeGridStats();
        SaveSettings();
    }

    private void GoPrevMonth()
    {
        RecordInteraction();
        _displayedMonth = _displayedMonth.AddMonths(-1);
        OnPropertyChanged(nameof(DisplayedMonthText));
        OnPropertyChanged(nameof(CanGoNextMonth));
        (NextMonthCommand as RelayCommand)?.RaiseCanExecuteChanged();
        BuildMonthlyEyeGrid();
    }

    private void GoNextMonth()
    {
        if (!CanGoNextMonth) return;
        RecordInteraction();
        _displayedMonth = _displayedMonth.AddMonths(1);
        OnPropertyChanged(nameof(DisplayedMonthText));
        OnPropertyChanged(nameof(CanGoNextMonth));
        (NextMonthCommand as RelayCommand)?.RaiseCanExecuteChanged();
        BuildMonthlyEyeGrid();
    }

    private void RecomputeEyeGridStats()
    {
        int tracked = 0;
        foreach (var entry in _eyeGridEntries.Values)
        {
            if (entry.Mood.HasValue)
            {
                tracked++;
            }
        }
        _trackedDays = tracked;

        int streak = 0;
        DateTime cursor = DateTime.Today;
        if (!HasLoggedMood(cursor))
        {
            cursor = cursor.AddDays(-1);
        }

        while (HasLoggedMood(cursor))
        {
            streak++;
            cursor = cursor.AddDays(-1);
        }

        _streakDays = streak;
        OnPropertyChanged(nameof(EyeGridStatsText));
        OnPropertyChanged(nameof(IsSharinganUnlocked));
        OnPropertyChanged(nameof(EffectiveEyePack));
        OnPropertyChanged(nameof(EyePackDisplayName));
    }

    private bool HasLoggedMood(DateTime date)
    {
        string key = date.ToString("yyyy-MM-dd");
        return _eyeGridEntries.TryGetValue(key, out var entry) && entry.Mood.HasValue;
    }

    // --- Expressive Volume & Brightness Reactions ---

    private void OnSystemVolumeChanged(int percent, bool muted) => ReactToVolume(percent, muted);
    private void OnSystemBrightnessChanged(int percent) => ReactToBrightness(percent);

    private void ReactToVolume(int percent, bool muted)
    {
        if (!IsEffectivelyVisible) return;

        if (muted || percent <= 0)
        {
            TriggerTransient(MascotExpression.Blink, IslandMetrics.ReactionDurationMs, MascotReactionKind.None, pulseGlow: true, revealFromEdgePeek: true);
        }
        else if (percent >= 75)
        {
            TriggerTransient(MascotExpression.Surprised, IslandMetrics.ReactionDurationMs, MascotReactionKind.MicroShake, pulseGlow: true, revealFromEdgePeek: true);
        }
        else
        {
            TriggerTransient(MascotExpression.Peek, IslandMetrics.ReactionDurationMs, MascotReactionKind.TinyPop, pulseGlow: true, revealFromEdgePeek: true);
        }
    }

    private void ReactToBrightness(int percent)
    {
        if (!IsEffectivelyVisible) return;

        if (percent >= 80)
        {
            TriggerTransient(MascotExpression.DeepWork, IslandMetrics.ReactionDurationMs, MascotReactionKind.None, pulseGlow: true, revealFromEdgePeek: true);
        }
        else if (percent <= 25)
        {
            TriggerTransient(MascotExpression.Sleepy, IslandMetrics.ReactionDurationMs, MascotReactionKind.None, pulseGlow: true, revealFromEdgePeek: true);
        }
        else
        {
            TriggerTransient(MascotExpression.Peek, IslandMetrics.ReactionDurationMs, MascotReactionKind.TinyPop, pulseGlow: true, revealFromEdgePeek: true);
        }
    }

    // --- Tasks Actions ---

    public void AddTaskFromInput()
    {
        RecordInteraction();
        string trimmed = NewTaskTitle.Trim();
        if (string.IsNullOrEmpty(trimmed)) return;

        var task = new TaskItemViewModel
        {
            Title = trimmed,
            TimeLabel = DateTime.Now.ToString("HH:mm"),
            IsCompleted = false
        };
        task.CompletionToggled += OnTaskCompletionToggled;
        Tasks.Add(task);

        NewTaskTitle = string.Empty;
        RefreshTaskDerivedState();
        ResolveMascotState();
    }

    private void RemoveTask(TaskItemViewModel task)
    {
        RecordInteraction();
        task.CompletionToggled -= OnTaskCompletionToggled;
        Tasks.Remove(task);
        RefreshTaskDerivedState();
        ResolveMascotState();
    }

    private void OnTaskCompletionToggled(TaskItemViewModel task, bool completed)
    {
        RecordInteraction();
        RefreshTaskDerivedState();
        if (completed)
        {
            LogTodayCompletion(MiniEyeMood.Happy, incrementTaskCount: true);
            var expr = TasksRemainingCount == 0 ? MascotExpression.Proud : MascotExpression.TaskDone;
            TriggerTransient(expr, 1700, MascotReactionKind.Bounce, pulseGlow: true);
        }
        else
        {
            ResolveMascotState();
        }
    }

    private void RefreshTaskDerivedState()
    {
        int total = Tasks.Count;
        int done = 0;
        TaskItemViewModel? nextPending = null;

        foreach (var t in Tasks)
        {
            if (t.IsCompleted)
            {
                done++;
            }
            else if (nextPending is null)
            {
                nextPending = t;
            }
        }

        TasksRemainingCount = total - done;
        TaskProgressText = $"{done} of {total} done";
        PeekSummaryText = nextPending is not null
            ? (string.IsNullOrEmpty(nextPending.TimeLabel)
                ? $"Next: {nextPending.Title}"
                : $"Next: {nextPending.Title} • {nextPending.TimeLabel}")
            : "All caught up • Zero tasks left";
    }

    // --- Link Vault Actions ---

    public void AddDroppedFiles(IEnumerable<string> paths)
    {
        RecordInteraction();
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(name)) name = path;

            string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            string mono = ext.Length >= 2 ? ext[..2] : (name.Length >= 2 ? name[..2].ToUpperInvariant() : "FL");

            Links.Insert(0, new LinkItemViewModel
            {
                Title = name,
                Subtitle = string.IsNullOrEmpty(ext) ? "Folder" : $"{ext} file",
                Target = path,
                Monogram = mono,
                AccentBrush = LinkAccentBrushes[4]
            });
        }
    }

    public bool TryAddUrlOrText(string rawText)
    {
        RecordInteraction();
        if (string.IsNullOrWhiteSpace(rawText)) return false;

        string candidate = rawText.Trim().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            if (File.Exists(candidate) || Directory.Exists(candidate))
            {
                AddDroppedFiles([candidate]);
                return true;
            }
            return false;
        }

        string host = uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
            ? uri.Host[4..]
            : uri.Host;
        string title = host.Split('.')[0];
        if (title.Length > 0)
        {
            title = char.ToUpperInvariant(title[0]) + title[1..];
        }
        string mono = title.Length >= 2 ? title[..2].ToUpperInvariant() : "LN";

        Links.Insert(0, new LinkItemViewModel
        {
            Title = string.IsNullOrEmpty(title) ? host : title,
            Subtitle = host,
            Target = uri.ToString(),
            Monogram = mono,
            AccentBrush = LinkAccentBrushes[2]
        });
        return true;
    }

    private static void LaunchLink(LinkItemViewModel item)
    {
        try
        {
            Process.Start(new ProcessStartInfo(item.Target) { UseShellExecute = true });
        }
        catch { }
    }

    // --- Focus Timer Actions ---

    private void ToggleFocus()
    {
        RecordInteraction();
        if (IsFocusRunning)
        {
            _focusTimer.Stop();
            IsFocusRunning = false;
        }
        else
        {
            if (_focusRemainingSeconds <= 0)
            {
                _focusRemainingSeconds = DefaultFocusDurationSeconds;
                OnPropertyChanged(nameof(FocusTimeText));
                OnPropertyChanged(nameof(FocusProgress));
            }
            IsFocusRunning = true;
            _focusTimer.Start();
        }
        ResolveMascotState();
    }

    private void ResetFocus()
    {
        RecordInteraction();
        _focusTimer.Stop();
        IsFocusRunning = false;
        _focusRemainingSeconds = DefaultFocusDurationSeconds;
        OnPropertyChanged(nameof(FocusTimeText));
        OnPropertyChanged(nameof(FocusProgress));
        ResolveMascotState();
    }

    private void OnFocusTimerTick(object? sender, EventArgs e)
    {
        if (_focusRemainingSeconds > 0)
        {
            _focusRemainingSeconds--;
            OnPropertyChanged(nameof(FocusTimeText));
            OnPropertyChanged(nameof(FocusProgress));
        }

        if (_focusRemainingSeconds <= 0)
        {
            _focusTimer.Stop();
            IsFocusRunning = false;
            LogTodayCompletion(MiniEyeMood.Focused, incrementTaskCount: false);
            TriggerTransient(MascotExpression.Proud, 1700, MascotReactionKind.Bounce, pulseGlow: true, revealFromEdgePeek: true);
        }
    }

    // --- Priority State Machine & Edge-Peek Scheduling ---

    private void TriggerTransient(
        MascotExpression expression,
        int durationMs,
        MascotReactionKind reaction,
        bool pulseGlow,
        bool revealFromEdgePeek = false)
    {
        if (revealFromEdgePeek && _isEdgePeeked)
        {
            IsEdgePeeked = false;
            AnimateCurrentState(SpringPreset.Peek);
        }

        _transientExpression = expression;
        _transientTimer.Stop();
        _transientTimer.Interval = TimeSpan.FromMilliseconds(durationMs);
        _transientTimer.Start();

        if (pulseGlow)
        {
            IsGlowPulsing = true;
            _glowPulseTimer.Stop();
            _glowPulseTimer.Start();
        }

        if (reaction != MascotReactionKind.None)
        {
            MascotReactionKind = reaction;
            MascotReactionNonce++;
        }

        ResolveMascotState();
    }

    private void OnTransientTimerTick(object? sender, EventArgs e)
    {
        _transientTimer.Stop();
        _transientExpression = null;
        ResolveMascotState();
        ScheduleEdgePeekIfEligible();
    }

    private void OnGlowPulseTimerTick(object? sender, EventArgs e)
    {
        _glowPulseTimer.Stop();
        IsGlowPulsing = false;
    }

    private void OnIdleBlinkTimerTick(object? sender, EventArgs e)
    {
        if (!IsEffectivelyVisible || _transientExpression.HasValue || _isSleepyIdle || _isEdgePeeked)
        {
            return;
        }

        if (_mode == IslandMode.Compact && !_isFocusRunning)
        {
            TriggerTransient(
                MascotExpression.Blink,
                IslandMetrics.IdleBlinkDurationMs,
                MascotReactionKind.None,
                pulseGlow: false);
        }
    }

    private void OnInactivityTimerTick(object? sender, EventArgs e)
    {
        _inactivityTimer.Stop();
        if (!_isFocusRunning && _mode == IslandMode.Compact)
        {
            _isSleepyIdle = true;
            ResolveMascotState();
        }
    }

    private void ScheduleEdgePeekIfEligible()
    {
        _edgePeekTimer.Stop();
        if (_autoHideEdgePeek &&
            _mode == IslandMode.Compact &&
            !_isEdgePeeked &&
            !_isDragging &&
            !_transientExpression.HasValue &&
            IsEffectivelyVisible)
        {
            _edgePeekTimer.Start();
        }
    }

    private void OnEdgePeekTimerTick(object? sender, EventArgs e)
    {
        _edgePeekTimer.Stop();
        if (_autoHideEdgePeek &&
            _mode == IslandMode.Compact &&
            !_isDragging &&
            !_transientExpression.HasValue &&
            IsEffectivelyVisible)
        {
            IsEdgePeeked = true;
            AnimateCurrentState(SpringPreset.Shrink);
            ResolveMascotState();
        }
    }

    private void ResolveMascotState()
    {
        OnPropertyChanged(nameof(EffectiveEyePack));
        OnPropertyChanged(nameof(EyePackDisplayName));

        MascotExpression resolved;
        if (_transientExpression.HasValue)
        {
            resolved = _transientExpression.Value;
        }
        else if (_isFocusRunning || (_mode == IslandMode.Expanded && _selectedTab == IslandTab.Focus))
        {
            resolved = MascotExpression.DeepWork;
        }
        else if (_mode == IslandMode.Peek)
        {
            resolved = MascotExpression.Peek;
        }
        else if (_isSleepyIdle)
        {
            resolved = MascotExpression.Sleepy;
        }
        else if (TasksRemainingCount == 0 && Tasks.Count > 0)
        {
            resolved = MascotExpression.Proud;
        }
        else
        {
            resolved = MascotExpression.Idle;
        }

        MascotExpression = resolved;

        bool shouldRunIdleBlink = IsEffectivelyVisible && !_transientExpression.HasValue && !_isSleepyIdle && !_isEdgePeeked && resolved == MascotExpression.Idle;
        if (shouldRunIdleBlink && !_idleBlinkTimer.IsEnabled)
        {
            _idleBlinkTimer.Start();
        }
        else if (!shouldRunIdleBlink && _idleBlinkTimer.IsEnabled)
        {
            _idleBlinkTimer.Stop();
        }
    }

    // --- Spring & Hover Internals ---

    private void OnHoverEnterTimerTick(object? sender, EventArgs e)
    {
        _hoverEnterTimer.Stop();
        if (_mode == IslandMode.Compact && IsEffectivelyVisible && !_isDragging && DateTime.UtcNow >= _suppressHoverUntilUtc)
        {
            IsEdgePeeked = false;
            TransitionTo(IslandMode.Peek, SpringPreset.Peek);
        }
    }

    private void OnHoverExitTimerTick(object? sender, EventArgs e)
    {
        _hoverExitTimer.Stop();
        if (_mode == IslandMode.Peek && !_isDragging)
        {
            TransitionTo(IslandMode.Compact, SpringPreset.Shrink);
            ScheduleEdgePeekIfEligible();
        }
    }

    private void TransitionTo(IslandMode nextMode, SpringPreset preset)
    {
        Mode = nextMode;
        if (nextMode != IslandMode.Compact)
        {
            IsEdgePeeked = false;
            _edgePeekTimer.Stop();
        }
        ResolveMascotState();
        AnimateCurrentState(preset);
        ScheduleEdgePeekIfEligible();
    }

    private void AnimateCurrentState(SpringPreset? presetOverride = null)
    {
        var (w, h, r) = IslandMetrics.ForMode(_mode);
        double y = (_mode == IslandMode.Compact && _isEdgePeeked)
            ? IslandMetrics.EdgePeekTopOffset
            : IslandMetrics.PillRestTopOffset;

        _spring.AnimateTo(w, h, r, y, presetOverride ?? SpringPreset.Peek);
    }

    private void OnSpringFrame(double width, double height, double cornerRadius, double offsetY)
    {
        PillWidth = width;
        PillHeight = height;
        PillOffsetY = offsetY;
        if (Math.Abs(_pillCornerRadiusValue - cornerRadius) > 0.01)
        {
            _pillCornerRadiusValue = cornerRadius;
            OnPropertyChanged(nameof(PillCornerRadius));
        }
    }

    // --- Persistence & Helpers ---

    private void LoadPersistedSettings()
    {
        var data = StorageService.Load();
        _accentIndex = 0;
        for (int i = 0; i < IslandMetrics.AccentPalette.Count; i++)
        {
            if (string.Equals(IslandMetrics.AccentPalette[i].Hex, data.SelectedAccentHex, StringComparison.OrdinalIgnoreCase))
            {
                _accentIndex = i;
                break;
            }
        }

        _eyeGridEntries = data.EyeGridEntries ?? new Dictionary<string, EyeGridLogEntry>(StringComparer.Ordinal);
        _unlockAllEyePacks = data.UnlockAllEyePacks;
        _selectedEyePack = data.SelectedEyePack;
        _useHandwritingFont = data.UseHandwritingFont;
        _autoHideEdgePeek = data.AutoHideEdgePeek;
        _windowLeftOffset = data.WindowLeftOffset;
        _summonHotkey = data.SummonHotkey;
    }

    private void SaveSettings()
    {
        var existing = StorageService.Load();
        StorageService.Save(new VeylitStorageData
        {
            SelectedAccentHex = SelectedAccentHex,
            SelectedEyePack = _selectedEyePack,
            UnlockAllEyePacks = _unlockAllEyePacks,
            UseHandwritingFont = _useHandwritingFont,
            AutoHideEdgePeek = _autoHideEdgePeek,
            WindowLeftOffset = _windowLeftOffset,
            SummonHotkey = _summonHotkey,
            LaunchAtStartup = existing.LaunchAtStartup,
            EyeGridEntries = _eyeGridEntries
        });
    }

    private static FontFamily ResolveHandwritingFontFamily()
    {
        string[] candidates = ["Segoe Print", "Gabriola", "Comic Sans MS"];
        var installed = Fonts.SystemFontFamilies.Select(f => f.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string name in candidates)
        {
            if (installed.Contains(name))
            {
                return new FontFamily(name);
            }
        }

        return DefaultTaskFontFamily;
    }

    // --- Seed Data ---

    private void SeedInitialTasks()
    {
        (string title, string time, bool done)[] initial =
        [
            ("Sync morning design notes", "09:30", true),
            ("Review pull requests", "12:45", false),
            ("Polish mascot spring curve", "15:00", false),
            ("Verify Intel UHD idle power", "17:30", false)
        ];

        foreach (var (title, time, done) in initial)
        {
            var item = new TaskItemViewModel
            {
                Title = title,
                TimeLabel = time,
                IsCompleted = done
            };
            item.CompletionToggled += OnTaskCompletionToggled;
            Tasks.Add(item);
        }
    }

    private void SeedInitialLinks()
    {
        Links.Add(new LinkItemViewModel
        {
            Title = "GitHub",
            Subtitle = "github.com",
            Target = "https://github.com",
            Monogram = "GH",
            AccentBrush = CreateFrozenBrush(0xE2, 0xE8, 0xF0)
        });
        Links.Add(new LinkItemViewModel
        {
            Title = "Figma",
            Subtitle = "figma.com",
            Target = "https://www.figma.com",
            Monogram = "FG",
            AccentBrush = CreateFrozenBrush(0xF4, 0x72, 0xB6)
        });
        Links.Add(new LinkItemViewModel
        {
            Title = "Docs",
            Subtitle = "learn.microsoft.com",
            Target = "https://learn.microsoft.com",
            Monogram = "DC",
            AccentBrush = CreateFrozenBrush(0x00, 0xD2, 0xFF)
        });
        Links.Add(new LinkItemViewModel
        {
            Title = "Spotify",
            Subtitle = "open.spotify.com",
            Target = "https://open.spotify.com",
            Monogram = "SP",
            AccentBrush = CreateFrozenBrush(0x2D, 0xD4, 0xBF)
        });
    }

    private void BuildMonthlyEyeGrid()
    {
        EyeGridDays.Clear();

        DateTime today = DateTime.Today;
        DateTime firstOfMonth = new(_displayedMonth.Year, _displayedMonth.Month, 1);
        int daysInMonth = DateTime.DaysInMonth(_displayedMonth.Year, _displayedMonth.Month);
        int leadingEmpty = ((int)firstOfMonth.DayOfWeek + 6) % 7;

        int rows = (leadingEmpty + daysInMonth) > 35 ? 6 : 5;
        EyeGridRowCount = rows;
        int totalCells = rows * 7;

        for (int i = 0; i < leadingEmpty; i++)
        {
            EyeGridDays.Add(new EyeGridDayViewModel { IsCurrentMonth = false });
        }

        for (int day = 1; day <= daysInMonth; day++)
        {
            DateTime cellDate = new(_displayedMonth.Year, _displayedMonth.Month, day);
            string key = cellDate.ToString("yyyy-MM-dd");
            _eyeGridEntries.TryGetValue(key, out EyeGridLogEntry? saved);

            EyeGridDays.Add(new EyeGridDayViewModel
            {
                Date = cellDate,
                DateKey = key,
                IsCurrentMonth = true,
                IsToday = cellDate == today,
                IsFuture = cellDate > today,
                Mood = saved?.Mood,
                TasksDoneCount = saved?.TasksDone ?? 0
            });
        }

        while (EyeGridDays.Count < totalCells)
        {
            EyeGridDays.Add(new EyeGridDayViewModel { IsCurrentMonth = false });
        }
    }

    private static Brush CreateFrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    public void Dispose()
    {
        _hoverEnterTimer.Stop();
        _hoverExitTimer.Stop();
        _edgePeekTimer.Stop();
        _transientTimer.Stop();
        _glowPulseTimer.Stop();
        _idleBlinkTimer.Stop();
        _inactivityTimer.Stop();
        _focusTimer.Stop();
        _hardwareMonitor.Dispose();
        _spring.Dispose();
    }
}
