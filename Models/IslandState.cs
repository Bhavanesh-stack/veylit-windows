namespace Veylit.Models;

/// <summary>
/// Visual states of the Dynamic Island shell.
/// </summary>
public enum IslandMode
{
    Compact,
    Peek,
    Expanded
}

/// <summary>
/// Tabs available inside the expanded island card.
/// </summary>
public enum IslandTab
{
    Tasks,
    Links,
    EyeGrid,
    Focus,
    Phone
}

/// <summary>
/// All 8 hand-drawn mascot expressions.
/// </summary>
public enum MascotExpression
{
    Idle,
    Peek,
    TaskDone,
    DeepWork,
    Proud,
    Blink,
    Surprised,
    Sleepy
}

/// <summary>
/// Micro-animation played when a transient mascot reaction triggers.
/// </summary>
public enum MascotReactionKind
{
    None,
    Bounce,
    MicroShake,
    TinyPop,
    WinkVanish
}

/// <summary>
/// Unlockable mascot eye themes.
/// </summary>
public enum EyePack
{
    HandDrawnInk,
    MinimalGeometric,
    SharinganFocus
}

/// <summary>
/// Eye expression variants for completed days in the Eye Grid calendar.
/// </summary>
public enum MiniEyeMood
{
    Happy,
    Calm,
    Focused,
    Wink,
    Tired
}

/// <summary>
/// Configurable global summon/hide shortcut options.
/// </summary>
public enum SummonHotkeyOption
{
    CtrlShiftV,
    AltSpace,
    CtrlAltSpace,
    Disabled
}

/// <summary>
/// Curated neon accent color definition.
/// </summary>
public sealed record AccentPaletteItem(string Name, string Hex);

/// <summary>
/// Fixed window geometry and target pill dimensions for each state.
/// </summary>
public static class IslandMetrics
{
    public const double WindowWidth = 660;
    public const double WindowHeight = 295;
    public const double WindowTop = 0;

    public const double PillRestTopOffset = 0;
    public const double NotchTopEarRadius = 12;
    public const double EdgePeekVisibleHeight = 6;
    public const double EdgePeekTopOffset = -(CompactHeight - EdgePeekVisibleHeight); // -28

    public const double CompactWidth = 160;
    public const double CompactHeight = 34;
    public const double CompactCornerRadius = 16;

    public const double PeekWidth = 320;
    public const double PeekHeight = 44;
    public const double PeekCornerRadius = 21;

    public const double ExpandedWidth = 600;
    public const double ExpandedHeight = 210;
    public const double ExpandedCornerRadius = 26;

    public const int HoverEnterDelayMs = 120;
    public const int HoverExitDelayMs = 180;
    public const int EdgePeekDelayMs = 3000;
    public const int AccidentalHoverThresholdMs = 250;
    public const int AccidentalHoverSurpriseMs = 800;
    public const int ReactionDurationMs = 1600;
    public const int IdleBlinkIntervalMs = 4500;
    public const int IdleBlinkDurationMs = 140;
    public const int SleepyInactivityMinutes = 5;
    public const int PostCollapseHoverSuppressMs = 350;
    public const double DragThresholdDips = 12.0;

    public static readonly IReadOnlyList<AccentPaletteItem> AccentPalette =
    [
        new("Cyan", "#00D2FF"),
        new("Mint Neon", "#3EF8BD"),
        new("Electric Purple", "#AF4BD4"),
        new("Warm Amber", "#FFB020"),
        new("Coral", "#FF5E7E")
    ];

    public static (double Width, double Height, double CornerRadius) ForMode(IslandMode mode) => mode switch
    {
        IslandMode.Compact => (CompactWidth, CompactHeight, CompactCornerRadius),
        IslandMode.Peek => (PeekWidth, PeekHeight, PeekCornerRadius),
        IslandMode.Expanded => (ExpandedWidth, ExpandedHeight, ExpandedCornerRadius),
        _ => (CompactWidth, CompactHeight, CompactCornerRadius)
    };
}
