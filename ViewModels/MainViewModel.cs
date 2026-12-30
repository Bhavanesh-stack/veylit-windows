using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Veylit.Models;
using Veylit.Services;

namespace Veylit.ViewModels;

public sealed class IslandTabViewModel : ObservableObject
{
    private bool _isSelected;

    public required IslandTab Tab { get; init; }
    public required string Title { get; init; }
    public required string IconData { get; init; }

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

    /// <summary>yyyy-MM-dd the task was ticked, so unticking can give the point back.</summary>
    public string? CompletedOn { get; set; }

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
    private string _title = string.Empty;
    private string _domain = string.Empty;
    private bool _isEditing;
    private string _editingTitle = string.Empty;

    public required string Url { get; init; }
    public required string Monogram { get; init; }
    public string AccentHex { get; init; } = "#FF38BDF8";
    public required Brush AccentBrush { get; init; }
    public bool HasCustomTitle { get; set; }

    public required string Title
    {
        get => _title;
        set
        {
            if (SetProperty(ref _title, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public required string Domain
    {
        get => _domain;
        set
        {
            if (SetProperty(ref _domain, value))
            {
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public bool IsEditing
    {
        get => _isEditing;
        set => SetProperty(ref _isEditing, value);
    }

    public string EditingTitle
    {
        get => _editingTitle;
        set => SetProperty(ref _editingTitle, value);
    }

    public string ToolTipText => string.IsNullOrWhiteSpace(Domain)
        ? $"{Title}\n{Url}"
        : $"{Title}\n{Domain} • {Url}";
}

public sealed class EyeGridDayViewModel : ObservableObject
{
    // Deepened rich hues so white-on-transparent sprite faces pop clearly
    private static readonly Brush[] MoodTileBrushes =
    [
        CreateFrozenBrush(0xE8, 0x6A, 0x17), // Happy (Warm Orange)
        CreateFrozenBrush(0xD4, 0x92, 0x0A), // Calm (Rich Gold)
        CreateFrozenBrush(0x0D, 0x94, 0x88), // Focused (Teal)
        CreateFrozenBrush(0xDB, 0x4C, 0x95), // Wink (Rose Pink)
        CreateFrozenBrush(0x25, 0x63, 0xEB)  // Tired (Cobalt Blue)
    ];

    private MiniEyeMood? _mood;
    private int _tasksDoneCount;
    private int? _faceIndex;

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
                OnPropertyChanged(nameof(ToolTipText));
            }
        }
    }

    public int? FaceIndex
    {
        get => _faceIndex;
        set
        {
            if (SetProperty(ref _faceIndex, value))
            {
                OnPropertyChanged(nameof(FaceSprite));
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
    public BitmapSource? FaceSprite => _faceIndex.HasValue ? FaceSpriteService.GetFace(_faceIndex.Value) : null;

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
    private readonly AntigravityBridgeService _antigravityBridge;
    private readonly MediaSessionService _mediaService;
    private readonly PhoneLinkService _phoneLinkService;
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

    // Mascot State Machine & Sprite Engine
    private MascotExpression _mascotExpression = MascotExpression.Idle;
    private MascotExpression? _transientExpression;
    private int? _transientFaceIndex;
    private int _currentFaceIndex;
    private BitmapSource? _mascotSprite;
    private MascotReactionKind _mascotReactionKind = MascotReactionKind.None;
    private int _mascotReactionNonce;
    private double _peekLookX;
    private double _peekLookY;
    private bool _isSleepyIdle;
    private bool _isGlowPulsing;
    private List<TaskLogItem>? _loadedTasks;
    private List<LinkItem>? _loadedLinks;
    private bool _needsInitialSeedSave;

    private double _pillWidth = IslandMetrics.CompactWidth;
    private double _pillHeight = IslandMetrics.CompactHeight;
    private double _pillCornerRadiusValue = IslandMetrics.CompactCornerRadius;
    private double _pillOffsetY = IslandMetrics.PillRestTopOffset;

    private bool _isIslandVisible = true;
    private bool _isHiddenByFullscreen;
    private bool _isEdgePeeked;
    private bool _isDragging;
    private bool _expandedByCall;
    private int _celebrationNonce;
    private int _linkRejectNonce;
    private bool _isPrivacyMode;
    private bool _micWasMutedBeforePrivacy;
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

    // Tasks & Links Inputs
    private string _newTaskTitle = string.Empty;
    private string _newLinkTitle = string.Empty;
    private string _newLinkUrl = string.Empty;
    private int _tasksRemainingCount;
    private string _taskProgressText = string.Empty;
    private string _peekSummaryText = string.Empty;

    // Eye Grid Calendar
    private DateTime _calendarDay = DateTime.Today;
    private DateTime _displayedMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private int _eyeGridRowCount = 5;
    private int _trackedDays;
    private int _streakDays;

    // Focus Timer
    private int _focusRemainingSeconds = DefaultFocusDurationSeconds;
    private bool _isFocusRunning;
    private DateTime _focusEndsAtUtc;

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
    public ICommand AddLinkCommand { get; }
    public ICommand BeginEditLinkCommand { get; }
    public ICommand ToggleFocusCommand { get; }
    public ICommand ResetFocusCommand { get; }
    public ICommand CycleAccentColorCommand { get; }
    public ICommand CycleEyePackCommand { get; }
    public ICommand ToggleHandwritingCommand { get; }
    public ICommand TogglePrivacyModeCommand { get; }
    public ICommand ShuffleMascotCommand { get; }
    public ICommand PrevMonthCommand { get; }
    public ICommand NextMonthCommand { get; }
    public ICommand MediaPlayPauseCommand { get; }
    public ICommand MediaPreviousCommand { get; }
    public ICommand MediaNextCommand { get; }
    public ICommand OpenPhoneLinkCommand { get; }
    public ICommand DismissIncomingCallCommand { get; }
    public ICommand ClearPhoneNotificationsCommand { get; }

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
            new()
            {
                Tab = IslandTab.Tasks,
                Title = "Tasks",
                IconData = "M 3.5,5.5 L 5.0,7.0 L 7.8,4.0 M 10,5.5 L 15,5.5 M 3.5,10.5 L 5.0,12.0 L 7.8,9.0 M 10,10.5 L 15,10.5 M 3.5,15.5 L 5.0,17.0 L 7.8,14.0 M 10,15.5 L 15,15.5",
                IsSelected = _selectedTab == IslandTab.Tasks
            },
            new()
            {
                Tab = IslandTab.Links,
                Title = "Links",
                IconData = "M 8.2,11.8 A 3.2,3.2 0 0 1 8.2,7.2 L 10.2,5.2 A 3.2,3.2 0 0 1 14.8,9.8 L 13.5,11.0 M 11.8,8.2 A 3.2,3.2 0 0 1 11.8,12.8 L 9.8,14.8 A 3.2,3.2 0 0 1 5.2,10.2 L 6.5,9.0",
                IsSelected = _selectedTab == IslandTab.Links
            },
            new()
            {
                Tab = IslandTab.EyeGrid,
                Title = "Eye Grid",
                IconData = "M 4,5.5 C 4,4.7 4.7,4 5.5,4 L 14.5,4 C 15.3,4 16,4.7 16,5.5 L 16,14.5 C 16,15.3 15.3,16 14.5,16 L 5.5,16 C 4.7,16 4,15.3 4,14.5 Z M 4,8.2 L 16,8.2 M 8.0,8.2 L 8.0,16 M 12.0,8.2 L 12.0,16",
                IsSelected = _selectedTab == IslandTab.EyeGrid
            },
            new()
            {
                Tab = IslandTab.Focus,
                Title = "Focus",
                IconData = "M 10,4.5 A 5.8,5.8 0 1 1 9.99,4.5 Z M 10,6.8 L 10,10.4 L 12.6,12.0 M 8.2,2.8 L 11.8,2.8",
                IsSelected = _selectedTab == IslandTab.Focus
            },
            new()
            {
                Tab = IslandTab.Phone,
                Title = "Phone",
                IconData = "M 6.5,3.2 C 6.5,2.7 6.9,2.3 7.4,2.3 L 12.6,2.3 C 13.1,2.3 13.5,2.7 13.5,3.2 L 13.5,15.8 C 13.5,16.3 13.1,16.7 12.6,16.7 L 7.4,16.7 C 6.9,16.7 6.5,16.3 6.5,15.8 Z M 9.0,14.6 L 11.0,14.6",
                IsSelected = _selectedTab == IslandTab.Phone
            }
        };

        Tasks = new ObservableCollection<TaskItemViewModel>();
        LoadPersistedTasksOrSeed();

        Links = new ObservableCollection<LinkItemViewModel>();
        LoadPersistedLinksOrSeed();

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
            if (param is LinkItemViewModel link) RemoveLink(link);
        });
        AddLinkCommand = new RelayCommand(AddLinkFromInputs);
        BeginEditLinkCommand = new RelayCommand(param =>
        {
            if (param is LinkItemViewModel link) BeginEditLink(link);
        });
        ToggleFocusCommand = new RelayCommand(ToggleFocus);
        ResetFocusCommand = new RelayCommand(ResetFocus);
        CycleAccentColorCommand = new RelayCommand(CycleAccentColor);
        CycleEyePackCommand = new RelayCommand(CycleEyePack);
        ToggleHandwritingCommand = new RelayCommand(ToggleHandwritingFont);
        TogglePrivacyModeCommand = new RelayCommand(TogglePrivacyMode);
        ShuffleMascotCommand = new RelayCommand(ShuffleMascotFace);
        _mediaService = new MediaSessionService(Application.Current.Dispatcher);
        _mediaService.MediaStateChanged += OnMediaStateChanged;
        _mediaService.TimelineTicked += OnMediaTimelineTicked;

        _phoneLinkService = new PhoneLinkService(Application.Current.Dispatcher);
        _phoneLinkService.StateChanged += OnPhoneLinkStateChanged;
        _phoneLinkService.IncomingCallDetected += OnIncomingCallDetected;

        PrevMonthCommand = new RelayCommand(GoPrevMonth);
        NextMonthCommand = new RelayCommand(GoNextMonth, () => CanGoNextMonth);
        MediaPlayPauseCommand = new RelayCommand(() => _ = _mediaService.TogglePlayPauseAsync());
        MediaPreviousCommand = new RelayCommand(() => _ = _mediaService.PreviousAsync());
        MediaNextCommand = new RelayCommand(() => _ = _mediaService.NextAsync());
        OpenPhoneLinkCommand = new RelayCommand(() => PhoneLinkService.OpenPhoneLinkApp());
        DismissIncomingCallCommand = new RelayCommand(() => _phoneLinkService.DismissIncomingCall());
        ClearPhoneNotificationsCommand = new RelayCommand(() => _phoneLinkService.ClearNotifications());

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

        _antigravityBridge = new AntigravityBridgeService(Application.Current.Dispatcher);
        _antigravityBridge.StateChanged += OnAntigravityStateChanged;
        _antigravityBridge.ProjectCompletedAllSteps += OnAntigravityProjectCompletedAllSteps;
        _antigravityBridge.PhoneWebhookReceived += p => _phoneLinkService.InjectWebhookNotification(p);

        RefreshTaskDerivedState();
        ResolveMascotState();
        ScheduleEdgePeekIfEligible();

        if (_needsInitialSeedSave)
        {
            SaveSettings();
            _needsInitialSeedSave = false;
        }
    }

    public async Task InitializeServicesAsync()
    {
        await Task.WhenAll(
            _mediaService.InitializeAsync(),
            _phoneLinkService.InitializeAsync());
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

    public BitmapSource? MascotSprite
    {
        get => _mascotSprite;
        private set => SetProperty(ref _mascotSprite, value);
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
        private set
        {
            if (SetProperty(ref _pillWidth, value))
            {
                OnPropertyChanged(nameof(NotchOuterWidth));
            }
        }
    }

    public double NotchEarRadius => IslandMetrics.NotchTopEarRadius;
    public double NotchOuterWidth => _pillWidth + (IslandMetrics.NotchTopEarRadius * 2.0);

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

    // --- One-shot UI effects ---

    public int CelebrationNonce
    {
        get => _celebrationNonce;
        private set => SetProperty(ref _celebrationNonce, value);
    }

    public int LinkRejectNonce
    {
        get => _linkRejectNonce;
        private set => SetProperty(ref _linkRejectNonce, value);
    }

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

    public string NewLinkTitle
    {
        get => _newLinkTitle;
        set => SetProperty(ref _newLinkTitle, value);
    }

    public string NewLinkUrl
    {
        get => _newLinkUrl;
        set => SetProperty(ref _newLinkUrl, value);
    }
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

    // --- Antigravity Live Status Bridge Properties ---

    public ObservableCollection<AntigravityProjectStatus> AntigravityProjects => _antigravityBridge.Projects;
    public bool HasAntigravityProjects => _antigravityBridge.Projects.Count > 0;
    public bool IsAntigravityLoading => _antigravityBridge.Projects.Any(p => p.IsLoading);

    public AntigravityProjectStatus? ActiveAntigravityProject =>
        _antigravityBridge.Projects.FirstOrDefault(p => p.IsLoading && p.TotalSteps > 0)
        ?? _antigravityBridge.Projects.FirstOrDefault(p => p.IsLoading)
        ?? _antigravityBridge.Projects.FirstOrDefault(p => p.TotalSteps > 0)
        ?? _antigravityBridge.Projects.FirstOrDefault();

    public string AntigravityCompactRatioText
    {
        get
        {
            var active = ActiveAntigravityProject;
            if (active is null) return string.Empty;
            return active.TotalSteps > 0 ? active.StepRatioText : "LIVE";
        }
    }

    // --- Live Media Player (WinRT SMTC) Properties ---

    public bool HasMediaSession => _mediaService.HasSession;
    public bool IsMediaPlaying => _mediaService.IsPlaying;
    public string MediaTrackTitle => _mediaService.TrackTitle;
    public string MediaArtistName => _mediaService.ArtistName;
    public BitmapSource? MediaAlbumArt => _mediaService.AlbumArt;
    public bool HasMediaAlbumArt => _mediaService.AlbumArt is not null;
    public string MediaPlayPauseGlyph => _mediaService.IsPlaying ? "\uE769" : "\uE768";
    public bool ShowCompactEqualizer => _mediaService.IsPlaying && !IsAntigravityLoading && !HasIncomingCall;
    public string MediaElapsedText => _mediaService.ElapsedText;
    public string MediaRemainingText => _mediaService.RemainingText;
    public double MediaPlaybackProgress => _mediaService.PlaybackProgress;
    public bool CanSeekMedia => _mediaService.CanSeek;
    public bool IsMediaLiveStream => _mediaService.IsLiveStream;

    public void BeginMediaScrub() => _mediaService.BeginScrubbing();
    public void PreviewMediaScrub(double progressRatio) => _mediaService.PreviewScrub(progressRatio);
    public void CommitMediaScrub(double progressRatio) => _ = _mediaService.CommitScrubAsync(progressRatio);

    // --- Phone Link (Calls & Notifications) Properties ---

    public ObservableCollection<PhoneNotificationItem> PhoneNotifications => _phoneLinkService.Notifications;
    public bool HasPhoneNotifications => _phoneLinkService.Notifications.Count > 0;
    public bool IsPhoneAccessAllowed => _phoneLinkService.IsAccessAllowed;
    public string PhoneStatusMessage => _phoneLinkService.StatusMessage;
    public bool HasIncomingCall => _phoneLinkService.HasIncomingCall;
    public string IncomingCallerName => _phoneLinkService.CallerName;
    public string IncomingCallSubtitle => _phoneLinkService.CallSubtitle;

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
        _expandedByCall = false; // the user is here now, so leave the card open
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
        _expandedByCall = false;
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
        if (SelectedTab == tab) return;

        SelectedTab = tab;
        foreach (var item in Tabs)
        {
            item.IsSelected = item.Tab == tab;
        }
        ResolveMascotState();
        SaveSettings();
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
        if (enabled)
        {
            _micWasMutedBeforePrivacy = _hardwareMonitor.GetMicrophoneMute();
            _hardwareMonitor.SetMicrophoneMute(true);
        }
        else
        {
            _hardwareMonitor.SetMicrophoneMute(_micWasMutedBeforePrivacy);
        }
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
        int? faceIndex = mood.HasValue
            ? (day.Mood == mood && day.FaceIndex.HasValue
                ? day.FaceIndex
                : FaceSpriteService.PickForMood(mood.Value, Environment.TickCount))
            : null;

        day.Mood = mood;
        day.FaceIndex = faceIndex;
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
                TasksDone = tasksDone,
                FaceIndex = faceIndex
            };
        }

        RecomputeEyeGridStats();
        SaveSettings();
    }

    private void LogTodayCompletion(MiniEyeMood defaultMood, bool incrementTaskCount)
    {
        RefreshCalendarIfDayChanged();
        string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
        if (!_eyeGridEntries.TryGetValue(todayKey, out EyeGridLogEntry? entry))
        {
            entry = new EyeGridLogEntry
            {
                Mood = defaultMood,
                TasksDone = 0,
                FaceIndex = FaceSpriteService.PickForMood(defaultMood, Environment.TickCount)
            };
            _eyeGridEntries[todayKey] = entry;
        }
        else if (!entry.Mood.HasValue)
        {
            entry.Mood = defaultMood;
            entry.FaceIndex = FaceSpriteService.PickForMood(defaultMood, Environment.TickCount);
        }
        else if (!entry.FaceIndex.HasValue)
        {
            entry.FaceIndex = FaceSpriteService.PickForMood(entry.Mood.Value, Environment.TickCount);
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
                cell.FaceIndex = entry.FaceIndex;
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
            TriggerTransient(MascotExpression.Blink, IslandMetrics.ReactionDurationMs, MascotReactionKind.None, pulseGlow: true, revealFromEdgePeek: true, randomizePool: true);
        }
        else if (percent >= 75)
        {
            TriggerTransient(MascotExpression.Surprised, IslandMetrics.ReactionDurationMs, MascotReactionKind.MicroShake, pulseGlow: true, revealFromEdgePeek: true, randomizePool: true);
        }
        else
        {
            TriggerTransient(MascotExpression.Peek, IslandMetrics.ReactionDurationMs, MascotReactionKind.TinyPop, pulseGlow: true, revealFromEdgePeek: true, randomizePool: true);
        }
    }

    private void ReactToBrightness(int percent)
    {
        if (!IsEffectivelyVisible) return;

        if (percent >= 80)
        {
            TriggerTransient(MascotExpression.DeepWork, IslandMetrics.ReactionDurationMs, MascotReactionKind.None, pulseGlow: true, revealFromEdgePeek: true, randomizePool: true);
        }
        else if (percent <= 25)
        {
            TriggerTransient(MascotExpression.Sleepy, IslandMetrics.ReactionDurationMs, MascotReactionKind.None, pulseGlow: true, revealFromEdgePeek: true, randomizePool: true);
        }
        else
        {
            TriggerTransient(MascotExpression.Peek, IslandMetrics.ReactionDurationMs, MascotReactionKind.TinyPop, pulseGlow: true, revealFromEdgePeek: true, randomizePool: true);
        }
    }

    // --- Mascot Click-to-Cycle ---

    public void ShuffleMascotFace()
    {
        RecordInteraction();
        int nextFace = FaceSpriteService.PickRandomAnyIndex(_currentFaceIndex);
        TriggerTransient(
            MascotExpression.TaskDone,
            2400,
            MascotReactionKind.Bounce,
            pulseGlow: false,
            fixedFaceIndex: nextFace);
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
        SaveSettings();
    }

    private void RemoveTask(TaskItemViewModel task)
    {
        RecordInteraction();
        task.CompletionToggled -= OnTaskCompletionToggled;
        Tasks.Remove(task);
        RefreshTaskDerivedState();
        ResolveMascotState();
        SaveSettings();
    }

    private void OnTaskCompletionToggled(TaskItemViewModel task, bool completed)
    {
        RecordInteraction();
        RefreshTaskDerivedState();
        if (completed)
        {
            task.CompletedOn = DateTime.Today.ToString("yyyy-MM-dd");
            LogTodayCompletion(MiniEyeMood.Happy, incrementTaskCount: true);
            CelebrationNonce++;
            var expr = TasksRemainingCount == 0 ? MascotExpression.Proud : MascotExpression.TaskDone;
            TriggerTransient(expr, 1750, MascotReactionKind.Bounce, pulseGlow: true, randomizePool: true);
        }
        else
        {
            UndoTodayCompletion(task);
            ResolveMascotState();
            SaveSettings();
        }
    }

    private void UndoTodayCompletion(TaskItemViewModel task)
    {
        RefreshCalendarIfDayChanged();
        string todayKey = DateTime.Today.ToString("yyyy-MM-dd");
        if (task.CompletedOn == todayKey &&
            _eyeGridEntries.TryGetValue(todayKey, out EyeGridLogEntry? entry) &&
            entry.TasksDone > 0)
        {
            entry.TasksDone--;
            foreach (var cell in EyeGridDays)
            {
                if (cell.DateKey == todayKey) cell.TasksDoneCount = entry.TasksDone;
            }
        }
        task.CompletedOn = null;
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
        UpdatePeekSummaryText(nextPending);
    }

    private void UpdatePeekSummaryText(TaskItemViewModel? nextPending = null)
    {
        nextPending ??= Tasks.FirstOrDefault(t => !t.IsCompleted);

        if (_phoneLinkService.HasIncomingCall)
        {
            PeekSummaryText = $"Incoming call • {_phoneLinkService.CallerName}";
            return;
        }

        if (ActiveAntigravityProject is { } ag && (ag.IsLoading || ag.TotalSteps > 0))
        {
            if (ag.IsLoading)
            {
                PeekSummaryText = ag.TotalSteps > 0
                    ? $"{ag.ProjectName} • {ag.CurrentAction} ({ag.CompletedSteps}/{ag.TotalSteps})"
                    : $"{ag.ProjectName} • {ag.CurrentAction}";
            }
            else
            {
                PeekSummaryText = $"{ag.ProjectName} • {ag.CompletedSteps}/{ag.TotalSteps} steps";
            }
            return;
        }

        if (_mediaService.IsPlaying)
        {
            PeekSummaryText = string.IsNullOrWhiteSpace(_mediaService.ArtistName)
                ? _mediaService.TrackTitle
                : $"{_mediaService.TrackTitle} — {_mediaService.ArtistName}";
            return;
        }

        PeekSummaryText = nextPending is not null
            ? (string.IsNullOrEmpty(nextPending.TimeLabel)
                ? $"Next: {nextPending.Title}"
                : $"Next: {nextPending.Title} • {nextPending.TimeLabel}")
            : "All caught up • Zero tasks left";
    }

    private void OnAntigravityStateChanged()
    {
        OnPropertyChanged(nameof(HasAntigravityProjects));
        OnPropertyChanged(nameof(IsAntigravityLoading));
        OnPropertyChanged(nameof(ActiveAntigravityProject));
        OnPropertyChanged(nameof(AntigravityCompactRatioText));
        OnPropertyChanged(nameof(ShowCompactEqualizer));
        UpdatePeekSummaryText();
        ResolveMascotState();
    }

    private void OnAntigravityProjectCompletedAllSteps(AntigravityProjectStatus project)
    {
        TriggerTransient(
            MascotExpression.TaskDone,
            2100,
            MascotReactionKind.Bounce,
            pulseGlow: true,
            revealFromEdgePeek: true,
            randomizePool: true);
    }

    private void OnMediaStateChanged()
    {
        OnPropertyChanged(nameof(HasMediaSession));
        OnPropertyChanged(nameof(IsMediaPlaying));
        OnPropertyChanged(nameof(MediaTrackTitle));
        OnPropertyChanged(nameof(MediaArtistName));
        OnPropertyChanged(nameof(MediaAlbumArt));
        OnPropertyChanged(nameof(HasMediaAlbumArt));
        OnPropertyChanged(nameof(MediaPlayPauseGlyph));
        OnPropertyChanged(nameof(ShowCompactEqualizer));
        OnMediaTimelineTicked();
        UpdatePeekSummaryText();
    }

    private void OnMediaTimelineTicked()
    {
        OnPropertyChanged(nameof(MediaElapsedText));
        OnPropertyChanged(nameof(MediaRemainingText));
        OnPropertyChanged(nameof(MediaPlaybackProgress));
        OnPropertyChanged(nameof(CanSeekMedia));
        OnPropertyChanged(nameof(IsMediaLiveStream));
    }

    private void OnPhoneLinkStateChanged()
    {
        if (_expandedByCall && !_phoneLinkService.HasIncomingCall)
        {
            Collapse(restoreFocus: false);
        }

        OnPropertyChanged(nameof(HasPhoneNotifications));
        OnPropertyChanged(nameof(IsPhoneAccessAllowed));
        OnPropertyChanged(nameof(PhoneStatusMessage));
        OnPropertyChanged(nameof(HasIncomingCall));
        OnPropertyChanged(nameof(IncomingCallerName));
        OnPropertyChanged(nameof(IncomingCallSubtitle));
        OnPropertyChanged(nameof(ShowCompactEqualizer));
        UpdatePeekSummaryText();
    }

    private void OnIncomingCallDetected(string callerName)
    {
        RecordInteraction();
        _hoverEnterTimer.Stop();
        _hoverExitTimer.Stop();
        _edgePeekTimer.Stop();
        IsEdgePeeked = false;

        if (!IsIslandVisible)
        {
            IsIslandVisible = true;
            EffectiveVisibilityChanged?.Invoke(IsEffectivelyVisible);
        }

        // Deliberately no ExpandedRequested: a call must not steal focus from what the user is typing in.
        if (_mode != IslandMode.Expanded && !_isHiddenByFullscreen)
        {
            TransitionTo(IslandMode.Expanded, SpringPreset.Grow);
            _expandedByCall = true;
        }

        TriggerTransient(
            MascotExpression.Surprised,
            2400,
            MascotReactionKind.Bounce,
            pulseGlow: true,
            revealFromEdgePeek: true,
            randomizePool: true);
    }

    // --- Link Vault Actions ---

    public void AddLinkFromInputs()
    {
        if (TryAddUrlOrText(_newLinkUrl, _newLinkTitle))
        {
            NewLinkTitle = string.Empty;
            NewLinkUrl = string.Empty;
        }
        else
        {
            LinkRejectNonce++;
        }
    }

    public void AddDroppedFiles(IEnumerable<string> paths)
    {
        RecordInteraction();
        bool added = false;
        foreach (string path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            string name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar));
            if (string.IsNullOrEmpty(name)) name = path;

            string ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
            string mono = ext.Length >= 2 ? ext[..2] : (name.Length >= 2 ? name[..2].ToUpperInvariant() : "FL");

            Links.Insert(0, new LinkItemViewModel
            {
                Url = path,
                Title = LinkMetadataService.TruncateTitle(name, 34),
                Domain = string.IsNullOrEmpty(ext) ? "Local Folder" : $"{ext} File",
                Monogram = mono,
                AccentHex = "#FF38BDF8",
                AccentBrush = LinkAccentBrushes[4],
                HasCustomTitle = true
            });
            added = true;
        }

        if (added)
        {
            SaveSettings();
            TriggerTransient(MascotExpression.TaskDone, 1400, MascotReactionKind.TinyPop, pulseGlow: true, randomizePool: true);
        }
    }

    public bool TryAddUrlOrText(string rawText, string? customTitle = null)
    {
        RecordInteraction();
        if (string.IsNullOrWhiteSpace(rawText)) return false;

        string candidate = rawText.Trim().Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        string? resolvedCustomTitle = string.IsNullOrWhiteSpace(customTitle) ? null : customTitle.Trim();

        // Support "Purpose | URL" shorthand when typed or pasted in a single input box.
        if (resolvedCustomTitle is null)
        {
            int pipeIndex = candidate.IndexOf('|');
            if (pipeIndex > 0 && pipeIndex < candidate.Length - 1)
            {
                string left = candidate[..pipeIndex].Trim();
                string right = candidate[(pipeIndex + 1)..].Trim();
                if (!string.IsNullOrEmpty(left) && !string.IsNullOrEmpty(right))
                {
                    resolvedCustomTitle = left;
                    candidate = right;
                }
            }
        }

        if (File.Exists(candidate) || Directory.Exists(candidate))
        {
            AddDroppedFiles([candidate]);
            if (resolvedCustomTitle is not null && Links.Count > 0)
            {
                Links[0].Title = LinkMetadataService.TruncateTitle(resolvedCustomTitle, 34);
                Links[0].HasCustomTitle = true;
                SaveSettings();
            }
            return true;
        }

        // Allow bare domain/path inputs such as "github.com/user/repo".
        if (!candidate.Contains("://", StringComparison.Ordinal) &&
            !candidate.Contains(' ') &&
            candidate.Contains('.'))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        string domain = LinkMetadataService.ExtractDomain(uri);
        bool hasCustom = !string.IsNullOrWhiteSpace(resolvedCustomTitle);
        string initialTitle = hasCustom
            ? LinkMetadataService.TruncateTitle(resolvedCustomTitle!, 34)
            : LinkMetadataService.BuildTemporarySlugTitle(uri);
        string mono = LinkMetadataService.BuildMonogram(domain);

        var link = new LinkItemViewModel
        {
            Url = uri.ToString(),
            Title = initialTitle,
            Domain = domain,
            Monogram = mono,
            AccentHex = "#FF2DD4BF",
            AccentBrush = LinkAccentBrushes[2],
            HasCustomTitle = hasCustom
        };

        Links.Insert(0, link);
        SaveSettings();
        TriggerTransient(MascotExpression.TaskDone, 1400, MascotReactionKind.TinyPop, pulseGlow: true, randomizePool: true);

        if (!hasCustom)
        {
            _ = FetchAndApplyLinkTitleAsync(link);
        }

        return true;
    }

    private async Task FetchAndApplyLinkTitleAsync(LinkItemViewModel link)
    {
        var dispatcher = Application.Current?.Dispatcher;
        try
        {
            string? fetchedTitle = await LinkMetadataService.FetchPageTitleAsync(link.Url).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(fetchedTitle) || dispatcher is null) return;

            await dispatcher.InvokeAsync(() =>
            {
                if (!Links.Contains(link) || link.HasCustomTitle || link.IsEditing)
                {
                    return;
                }

                link.Title = fetchedTitle;
                SaveSettings();
            });
        }
        catch
        {
            // Keep clean slug fallback silently.
        }
    }

    public void BeginEditLink(LinkItemViewModel link)
    {
        RecordInteraction();
        foreach (var item in Links)
        {
            if (item != link && item.IsEditing)
            {
                item.IsEditing = false;
            }
        }

        link.EditingTitle = link.Title;
        link.IsEditing = true;
    }

    public void CommitLinkEdit(LinkItemViewModel link)
    {
        if (!link.IsEditing) return;

        string trimmed = link.EditingTitle.Trim();
        link.IsEditing = false;

        if (!string.IsNullOrEmpty(trimmed))
        {
            link.Title = LinkMetadataService.TruncateTitle(trimmed, 36);
            link.HasCustomTitle = true;
            SaveSettings();
        }
    }

    public void CancelLinkEdit(LinkItemViewModel link)
    {
        if (!link.IsEditing) return;
        link.IsEditing = false;
        link.EditingTitle = link.Title;
    }

    private void RemoveLink(LinkItemViewModel link)
    {
        RecordInteraction();
        if (Links.Remove(link))
        {
            SaveSettings();
        }
    }

    private static void LaunchLink(LinkItemViewModel item)
    {
        if (item.IsEditing) return;
        try
        {
            Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true });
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
            _focusEndsAtUtc = DateTime.UtcNow.AddSeconds(_focusRemainingSeconds);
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
            _focusRemainingSeconds = (int)Math.Max(0, Math.Ceiling((_focusEndsAtUtc - DateTime.UtcNow).TotalSeconds));
            OnPropertyChanged(nameof(FocusTimeText));
            OnPropertyChanged(nameof(FocusProgress));
        }

        if (_focusRemainingSeconds <= 0)
        {
            _focusTimer.Stop();
            IsFocusRunning = false;
            LogTodayCompletion(MiniEyeMood.Focused, incrementTaskCount: false);
            CelebrationNonce++;
            TriggerTransient(MascotExpression.Proud, 1700, MascotReactionKind.Bounce, pulseGlow: true, revealFromEdgePeek: true);
        }
    }

    // --- Priority State Machine & Edge-Peek Scheduling ---

    private void TriggerTransient(
        MascotExpression expression,
        int durationMs,
        MascotReactionKind reaction,
        bool pulseGlow,
        bool revealFromEdgePeek = false,
        bool randomizePool = false,
        int? fixedFaceIndex = null)
    {
        if (revealFromEdgePeek && _isEdgePeeked)
        {
            IsEdgePeeked = false;
            AnimateCurrentState(SpringPreset.Peek);
        }

        _transientExpression = expression;
        _transientFaceIndex = fixedFaceIndex ?? FaceSpriteService.PickIndexForExpression(expression, randomize: randomizePool);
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
        _transientFaceIndex = null;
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
        else if (_isFocusRunning || IsAntigravityLoading || (_mode == IslandMode.Expanded && _selectedTab == IslandTab.Focus))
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

        bool expressionChanged = _mascotExpression != resolved;
        MascotExpression = resolved;

        int nextFaceIndex = _transientExpression.HasValue && _transientFaceIndex.HasValue
            ? _transientFaceIndex.Value
            : (expressionChanged || _mascotSprite is null
                ? FaceSpriteService.PickIndexForExpression(resolved, randomize: false)
                : _currentFaceIndex);

        if (_mascotSprite is null || nextFaceIndex != _currentFaceIndex)
        {
            _currentFaceIndex = nextFaceIndex;
            MascotSprite = FaceSpriteService.GetFace(nextFaceIndex);
        }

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
        if (nextMode == IslandMode.Expanded) RefreshCalendarIfDayChanged();
        Mode = nextMode;
        _mediaService.SetExpandedVisible(nextMode == IslandMode.Expanded && IsEffectivelyVisible);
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
        _selectedTab = data.SelectedTab;
        _loadedTasks = data.Tasks;
        _loadedLinks = data.Links;
        _needsInitialSeedSave = data.Tasks is null || data.Links is null;
    }

    public void FlushSave() => SaveSettings();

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
            SelectedTab = _selectedTab,
            LaunchAtStartup = existing.LaunchAtStartup,
            Tasks = Tasks.Select(t => new TaskLogItem
            {
                Title = t.Title,
                TimeLabel = t.TimeLabel,
                IsCompleted = t.IsCompleted,
                CompletedOn = t.CompletedOn
            }).ToList(),
            Links = Links.Select(l => new LinkItem
            {
                Url = l.Url,
                Title = l.Title,
                Domain = l.Domain,
                Monogram = l.Monogram,
                AccentHex = l.AccentHex
            }).ToList(),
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

    // --- Seed & Restoration Data ---

    private void LoadPersistedTasksOrSeed()
    {
        if (_loadedTasks is not null)
        {
            foreach (var saved in _loadedTasks)
            {
                var item = new TaskItemViewModel
                {
                    Title = saved.Title,
                    TimeLabel = saved.TimeLabel,
                    IsCompleted = saved.IsCompleted,
                    CompletedOn = saved.CompletedOn
                };
                item.CompletionToggled += OnTaskCompletionToggled;
                Tasks.Add(item);
            }
            return;
        }

        SeedInitialTasks();
    }

    private void LoadPersistedLinksOrSeed()
    {
        if (_loadedLinks is not null)
        {
            foreach (var saved in _loadedLinks)
            {
                string url = saved.Url;
                string domain = saved.Domain;
                if (string.IsNullOrWhiteSpace(domain) && Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
                {
                    domain = LinkMetadataService.ExtractDomain(uri);
                }

                string title = string.IsNullOrWhiteSpace(saved.Title)
                    ? (Uri.TryCreate(url, UriKind.Absolute, out Uri? u) ? LinkMetadataService.BuildTemporarySlugTitle(u) : domain)
                    : saved.Title;

                string mono = string.IsNullOrWhiteSpace(saved.Monogram)
                    ? LinkMetadataService.BuildMonogram(domain)
                    : saved.Monogram;

                Links.Add(new LinkItemViewModel
                {
                    Url = url,
                    Title = title,
                    Domain = domain,
                    Monogram = mono,
                    AccentHex = saved.AccentHex,
                    AccentBrush = CreateFrozenBrushFromHex(saved.AccentHex, LinkAccentBrushes[4]),
                    HasCustomTitle = true
                });
            }
            return;
        }

        SeedInitialLinks();
    }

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
            Url = "https://github.com",
            Title = "GitHub Repositories",
            Domain = "github.com",
            Monogram = "GH",
            AccentHex = "#FFE2E8F0",
            AccentBrush = CreateFrozenBrush(0xE2, 0xE8, 0xF0),
            HasCustomTitle = true
        });
        Links.Add(new LinkItemViewModel
        {
            Url = "https://www.figma.com",
            Title = "Figma Design Workspace",
            Domain = "figma.com",
            Monogram = "FG",
            AccentHex = "#FFF472B6",
            AccentBrush = CreateFrozenBrush(0xF4, 0x72, 0xB6),
            HasCustomTitle = true
        });
        Links.Add(new LinkItemViewModel
        {
            Url = "https://learn.microsoft.com",
            Title = "Microsoft Learn Docs",
            Domain = "learn.microsoft.com",
            Monogram = "DC",
            AccentHex = "#FF00D2FF",
            AccentBrush = CreateFrozenBrush(0x00, 0xD2, 0xFF),
            HasCustomTitle = true
        });
        Links.Add(new LinkItemViewModel
        {
            Url = "https://open.spotify.com",
            Title = "Spotify Web Player",
            Domain = "open.spotify.com",
            Monogram = "SP",
            AccentHex = "#FF2DD4BF",
            AccentBrush = CreateFrozenBrush(0x2D, 0xD4, 0xBF),
            HasCustomTitle = true
        });
    }

    private void RefreshCalendarIfDayChanged()
    {
        DateTime today = DateTime.Today;
        if (_calendarDay == today) return;

        // Follow the new month only if the user was looking at the then-current one.
        if (_displayedMonth == new DateTime(_calendarDay.Year, _calendarDay.Month, 1))
        {
            _displayedMonth = new DateTime(today.Year, today.Month, 1);
        }

        BuildMonthlyEyeGrid();
        RecomputeEyeGridStats();
        OnPropertyChanged(nameof(DisplayedMonthText));
        OnPropertyChanged(nameof(CanGoNextMonth));
        (NextMonthCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private void BuildMonthlyEyeGrid()
    {
        _calendarDay = DateTime.Today;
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
            int? faceIdx = saved?.Mood is { } savedMood
                ? saved.FaceIndex ?? FaceSpriteService.PickForMood(savedMood, day)
                : null;

            EyeGridDays.Add(new EyeGridDayViewModel
            {
                Date = cellDate,
                DateKey = key,
                IsCurrentMonth = true,
                IsToday = cellDate == today,
                IsFuture = cellDate > today,
                Mood = saved?.Mood,
                FaceIndex = faceIdx,
                TasksDoneCount = saved?.TasksDone ?? 0
            });
        }

        while (EyeGridDays.Count < totalCells)
        {
            EyeGridDays.Add(new EyeGridDayViewModel { IsCurrentMonth = false });
        }
    }

    private static Brush CreateFrozenBrushFromHex(string hex, Brush fallback)
    {
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
        catch
        {
            return fallback;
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
        _phoneLinkService.StateChanged -= OnPhoneLinkStateChanged;
        _phoneLinkService.IncomingCallDetected -= OnIncomingCallDetected;
        _phoneLinkService.Dispose();
        _mediaService.MediaStateChanged -= OnMediaStateChanged;
        _mediaService.TimelineTicked -= OnMediaTimelineTicked;
        _mediaService.Dispose();
        _antigravityBridge.StateChanged -= OnAntigravityStateChanged;
        _antigravityBridge.ProjectCompletedAllSteps -= OnAntigravityProjectCompletedAllSteps;
        _antigravityBridge.Dispose();
        if (_isPrivacyMode) _hardwareMonitor.SetMicrophoneMute(_micWasMutedBeforePrivacy);
        _hardwareMonitor.Dispose();
        _spring.Dispose();
    }
}
