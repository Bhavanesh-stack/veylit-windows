using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Veylit.Models;

namespace Veylit.Controls;

/// <summary>
/// Multi-pack vector mascot face rendering all 8 expressions (Idle, Peek, TaskDone,
/// DeepWork, Proud, Blink, Surprised, Sleepy) with cursor-reactive Peek pupils and
/// finite reaction animations that settle to 0% idle CPU.
/// </summary>
public partial class MascotFace : UserControl
{
    private static readonly Brush DefaultInkBrush = CreateFrozenInkBrush();

    public static readonly DependencyProperty ExpressionProperty =
        DependencyProperty.Register(
            nameof(Expression),
            typeof(MascotExpression),
            typeof(MascotFace),
            new PropertyMetadata(MascotExpression.Idle, OnExpressionChanged));

    public static readonly DependencyProperty EyePackProperty =
        DependencyProperty.Register(
            nameof(EyePack),
            typeof(EyePack),
            typeof(MascotFace),
            new PropertyMetadata(EyePack.HandDrawnInk, OnEyePackChanged));

    public static readonly DependencyProperty StrokeBrushProperty =
        DependencyProperty.Register(
            nameof(StrokeBrush),
            typeof(Brush),
            typeof(MascotFace),
            new PropertyMetadata(DefaultInkBrush));

    public static readonly DependencyProperty PeekLookXProperty =
        DependencyProperty.Register(
            nameof(PeekLookX),
            typeof(double),
            typeof(MascotFace),
            new PropertyMetadata(0.0, OnPeekLookChanged));

    public static readonly DependencyProperty PeekLookYProperty =
        DependencyProperty.Register(
            nameof(PeekLookY),
            typeof(double),
            typeof(MascotFace),
            new PropertyMetadata(0.0, OnPeekLookChanged));

    public static readonly DependencyProperty ReactionNonceProperty =
        DependencyProperty.Register(
            nameof(ReactionNonce),
            typeof(int),
            typeof(MascotFace),
            new PropertyMetadata(0, OnReactionTriggered));

    public static readonly DependencyProperty ReactionKindProperty =
        DependencyProperty.Register(
            nameof(ReactionKind),
            typeof(MascotReactionKind),
            typeof(MascotFace),
            new PropertyMetadata(MascotReactionKind.None));

    private readonly Dictionary<MascotExpression, Canvas> _handDrawnGroups;

    public MascotFace()
    {
        InitializeComponent();

        _handDrawnGroups = new Dictionary<MascotExpression, Canvas>
        {
            [MascotExpression.Idle] = IdleGroup,
            [MascotExpression.Peek] = PeekGroup,
            [MascotExpression.TaskDone] = TaskDoneGroup,
            [MascotExpression.DeepWork] = DeepWorkGroup,
            [MascotExpression.Proud] = ProudGroup,
            [MascotExpression.Blink] = BlinkGroup,
            [MascotExpression.Surprised] = SurprisedGroup,
            [MascotExpression.Sleepy] = SleepyGroup
        };

        ApplyEyePack(EyePack);
        ApplyExpressionVisuals(Expression, animate: false);
    }

    public MascotExpression Expression
    {
        get => (MascotExpression)GetValue(ExpressionProperty);
        set => SetValue(ExpressionProperty, value);
    }

    public EyePack EyePack
    {
        get => (EyePack)GetValue(EyePackProperty);
        set => SetValue(EyePackProperty, value);
    }

    public Brush StrokeBrush
    {
        get => (Brush)GetValue(StrokeBrushProperty);
        set => SetValue(StrokeBrushProperty, value);
    }

    public double PeekLookX
    {
        get => (double)GetValue(PeekLookXProperty);
        set => SetValue(PeekLookXProperty, value);
    }

    public double PeekLookY
    {
        get => (double)GetValue(PeekLookYProperty);
        set => SetValue(PeekLookYProperty, value);
    }

    public int ReactionNonce
    {
        get => (int)GetValue(ReactionNonceProperty);
        set => SetValue(ReactionNonceProperty, value);
    }

    public MascotReactionKind ReactionKind
    {
        get => (MascotReactionKind)GetValue(ReactionKindProperty);
        set => SetValue(ReactionKindProperty, value);
    }

    private static Brush CreateFrozenInkBrush()
    {
        var brush = new SolidColorBrush(Color.FromRgb(0xF2, 0xEF, 0xE7));
        brush.Freeze();
        return brush;
    }

    private static void OnExpressionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MascotFace face && e.NewValue is MascotExpression next)
        {
            face.ApplyExpressionVisuals(next, animate: face.IsLoaded);
        }
    }

    private static void OnEyePackChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MascotFace face && e.NewValue is EyePack pack)
        {
            face.ApplyEyePack(pack);
            face.ApplyExpressionVisuals(face.Expression, animate: false);
        }
    }

    private static void OnPeekLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MascotFace face)
        {
            face.UpdatePeekPupilOffset();
        }
    }

    private static void OnReactionTriggered(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MascotFace face && face.IsVisible && (int)e.NewValue > 0)
        {
            switch (face.ReactionKind)
            {
                case MascotReactionKind.Bounce:
                    face.PlayBounce();
                    break;
                case MascotReactionKind.MicroShake:
                    face.PlayMicroShake();
                    break;
                case MascotReactionKind.TinyPop:
                    face.PlayTinyPop();
                    break;
                case MascotReactionKind.WinkVanish:
                    face.PlayWinkVanish();
                    break;
            }
        }
    }

    private void ApplyEyePack(EyePack pack)
    {
        HandDrawnPackHost.Visibility = pack == EyePack.HandDrawnInk ? Visibility.Visible : Visibility.Collapsed;
        MinimalPackHost.Visibility = pack == EyePack.MinimalGeometric ? Visibility.Visible : Visibility.Collapsed;
        SharinganPackHost.Visibility = pack == EyePack.SharinganFocus ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdatePeekPupilOffset()
    {
        double clampedX = Math.Clamp(PeekLookX, -2.0, 2.0);
        double clampedY = Math.Clamp(PeekLookY, -2.0, 2.0);
        PeekPupilTranslate.X = clampedX;
        PeekPupilTranslate.Y = clampedY;

        if (Expression == MascotExpression.Peek && EyePack == EyePack.MinimalGeometric)
        {
            MinPupilOffset.BeginAnimation(TranslateTransform.XProperty, null);
            MinPupilOffset.BeginAnimation(TranslateTransform.YProperty, null);
            MinPupilOffset.X = clampedX * 1.1;
            MinPupilOffset.Y = clampedY * 1.1;
        }
    }

    private void ApplyExpressionVisuals(MascotExpression target, bool animate)
    {
        foreach (var (expr, group) in _handDrawnGroups)
        {
            group.Visibility = expr == target ? Visibility.Visible : Visibility.Collapsed;
        }

        // MinimalGeometric & SharinganFocus adjustments per expression
        (double px, double py, double ly, double ry) = target switch
        {
            MascotExpression.Peek => (Math.Clamp(PeekLookX, -2, 2), Math.Clamp(PeekLookY, -2, 2), 1.0, 1.0),
            MascotExpression.TaskDone => (0.0, -1.2, 0.72, 0.72),
            MascotExpression.DeepWork => (0.0, 0.4, 0.76, 0.76),
            MascotExpression.Proud => (0.8, 0.0, 0.75, 0.16),
            MascotExpression.Blink => (0.0, 0.0, 0.12, 0.12),
            MascotExpression.Surprised => (0.0, 0.0, 1.18, 1.18),
            MascotExpression.Sleepy => (0.0, 1.2, 0.38, 0.38),
            _ => (0.0, 0.0, 1.0, 1.0)
        };

        double sharinganY = target == MascotExpression.Blink ? 0.12 : (target == MascotExpression.Sleepy ? 0.45 : 1.0);

        var duration = TimeSpan.FromMilliseconds(animate ? 110 : 0);
        if (!animate)
        {
            MinPupilOffset.X = px;
            MinPupilOffset.Y = py;
            MinLeftEyeScale.ScaleY = ly;
            MinRightEyeScale.ScaleY = ry;
            SharinganBlinkScale.ScaleY = sharinganY;
        }
        else
        {
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            MinPupilOffset.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(px, duration) { EasingFunction = ease });
            MinPupilOffset.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(py, duration) { EasingFunction = ease });
            MinLeftEyeScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(ly, duration) { EasingFunction = ease });
            MinRightEyeScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(ry, duration) { EasingFunction = ease });
            SharinganBlinkScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(sharinganY, duration) { EasingFunction = ease });
        }
    }

    public void PlayBounce()
    {
        var yAnim = new DoubleAnimationUsingKeyFrames();
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-4.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240)), new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.16, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.96, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(240))));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));

        BounceTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    /// <summary>
    /// Subtle 2px horizontal micro-shake for loud volume Surprised reactions.
    /// </summary>
    public void PlayMicroShake()
    {
        var xAnim = new DoubleAnimationUsingKeyFrames();
        xAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        xAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-2.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55))));
        xAnim.KeyFrames.Add(new EasingDoubleKeyFrame(2.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(115))));
        xAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-1.4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(175))));
        xAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230))));
        xAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280))));
        BounceTranslate.BeginAnimation(TranslateTransform.XProperty, xAnim);
    }

    /// <summary>
    /// Tiny vertical pop for mid-range volume reactions.
    /// </summary>
    public void PlayTinyPop()
    {
        var yAnim = new DoubleAnimationUsingKeyFrames();
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-2.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.09, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220))));

        BounceTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    /// <summary>
    /// Quick 300ms wink / vanish dip animation when Privacy Mode toggles.
    /// </summary>
    public void PlayWinkVanish()
    {
        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.82, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        var opacityAnim = new DoubleAnimationUsingKeyFrames();
        opacityAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        opacityAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.32, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
        opacityAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));

        BounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
        FaceRoot.BeginAnimation(OpacityProperty, opacityAnim);
    }
}
