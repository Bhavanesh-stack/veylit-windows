using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Veylit.Models;

namespace Veylit.Controls;

/// <summary>
/// Sprite-sheet mascot face powered by cropped white-on-transparent frames from assets/face.jpg.
/// Supports subtle cursor look shifts and finite spring/bounce reaction animations (zero idle CPU).
/// </summary>
public partial class MascotFace : UserControl
{
    public static readonly DependencyProperty SpriteSourceProperty =
        DependencyProperty.Register(
            nameof(SpriteSource),
            typeof(BitmapSource),
            typeof(MascotFace),
            new PropertyMetadata(null));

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
            new PropertyMetadata(EyePack.HandDrawnInk));

    public static readonly DependencyProperty StrokeBrushProperty =
        DependencyProperty.Register(
            nameof(StrokeBrush),
            typeof(Brush),
            typeof(MascotFace),
            new PropertyMetadata(Brushes.White));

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

    public MascotFace()
    {
        InitializeComponent();
    }

    public BitmapSource? SpriteSource
    {
        get => (BitmapSource?)GetValue(SpriteSourceProperty);
        set => SetValue(SpriteSourceProperty, value);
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

    private static void OnExpressionChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MascotFace face && e.NewValue is MascotExpression next)
        {
            if (next != MascotExpression.Peek)
            {
                face.PeekShiftTransform.X = 0;
                face.PeekShiftTransform.Y = 0;
            }
            else
            {
                face.UpdatePeekShift();
            }
        }
    }

    private static void OnPeekLookChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is MascotFace face && face.Expression == MascotExpression.Peek)
        {
            face.UpdatePeekShift();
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

    private void UpdatePeekShift()
    {
        PeekShiftTransform.X = Math.Clamp(PeekLookX * 0.85, -1.8, 1.8);
        PeekShiftTransform.Y = Math.Clamp(PeekLookY * 0.85, -1.6, 1.6);
    }

    public void PlayBounce()
    {
        var yAnim = new DoubleAnimationUsingKeyFrames();
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-4.2, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230)), new QuadraticEase { EasingMode = EasingMode.EaseInOut }));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(340)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        DoubleAnimationUsingKeyFrames Track(params (int Ms, double Value)[] frames)
        {
            var track = new DoubleAnimationUsingKeyFrames();
            foreach (var (ms, value) in frames)
            {
                track.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), new SineEase()));
            }
            return track;
        }

        BounceTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, Track((0, 1), (110, 0.86), (230, 1.22), (340, 0.95), (450, 1)));
        BounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, Track((0, 1), (110, 1.24), (230, 0.80), (340, 1.07), (450, 1)));
        BounceRotate.BeginAnimation(RotateTransform.AngleProperty, Track((0, 0), (110, -14), (230, 11), (340, -6), (450, 0)));
    }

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

    public void PlayTinyPop()
    {
        var yAnim = new DoubleAnimationUsingKeyFrames();
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-2.4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        yAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));

        var scaleAnim = new DoubleAnimationUsingKeyFrames();
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(90))));
        scaleAnim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220))));

        BounceTranslate.BeginAnimation(TranslateTransform.YProperty, yAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        BounceScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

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
