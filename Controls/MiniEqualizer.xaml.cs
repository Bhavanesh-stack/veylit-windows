using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Veylit.Controls;

/// <summary>
/// Lightweight 18x14 4-bar audio equalizer. Staggers ScaleY animations strictly while IsPlaying
/// and visible; stops all storyboards and settles bars to 0.2 minimal dots when paused (0% idle CPU).
/// </summary>
public partial class MiniEqualizer : UserControl
{
    private static readonly Brush DefaultBarBrush = CreateDefaultBrush();

    public static readonly DependencyProperty IsPlayingProperty =
        DependencyProperty.Register(
            nameof(IsPlaying),
            typeof(bool),
            typeof(MiniEqualizer),
            new PropertyMetadata(false, OnStateChanged));

    public static readonly DependencyProperty BarBrushProperty =
        DependencyProperty.Register(
            nameof(BarBrush),
            typeof(Brush),
            typeof(MiniEqualizer),
            new PropertyMetadata(DefaultBarBrush));

    private bool _isAnimating;

    public MiniEqualizer()
    {
        InitializeComponent();
        IsVisibleChanged += (_, _) => UpdateAnimationState();
        Loaded += (_, _) => UpdateAnimationState();
        Unloaded += (_, _) => StopAnimations();
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    private static Brush CreateDefaultBrush()
    {
        var brush = new SolidColorBrush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    private static void OnStateChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MiniEqualizer eq)
        {
            eq.UpdateAnimationState();
        }
    }

    private void UpdateAnimationState()
    {
        bool shouldAnimate = IsPlaying && IsVisible;
        if (shouldAnimate && !_isAnimating)
        {
            StartAnimations();
        }
        else if (!shouldAnimate && _isAnimating)
        {
            StopAnimations();
        }
        else if (!shouldAnimate)
        {
            SetFlatDots();
        }
    }

    private void StartAnimations()
    {
        _isAnimating = true;
        Bar1Scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateBarAnimation(0.25, 0.95, 380));
        Bar2Scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateBarAnimation(1.00, 0.28, 520));
        Bar3Scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateBarAnimation(0.32, 0.92, 430));
        Bar4Scale.BeginAnimation(ScaleTransform.ScaleYProperty, CreateBarAnimation(0.88, 0.25, 590));
    }

    private void StopAnimations()
    {
        _isAnimating = false;
        Bar1Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Bar2Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Bar3Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Bar4Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        SetFlatDots();
    }

    private void SetFlatDots()
    {
        Bar1Scale.ScaleY = 0.2;
        Bar2Scale.ScaleY = 0.2;
        Bar3Scale.ScaleY = 0.2;
        Bar4Scale.ScaleY = 0.2;
    }

    private static DoubleAnimation CreateBarAnimation(double from, double to, int durationMs) => new()
    {
        From = from,
        To = to,
        Duration = TimeSpan.FromMilliseconds(durationMs),
        AutoReverse = true,
        RepeatBehavior = RepeatBehavior.Forever
    };
}
