using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Veylit.Controls;

/// <summary>
/// One-shot confetti burst, fired each time <see cref="BurstNonce"/> goes up.
/// Pieces remove themselves when they land, so it costs nothing while idle.
/// </summary>
public sealed class ConfettiLayer : Canvas
{
    private const int Pieces = 48;

    private static readonly Brush[] Palette = CreateBrushes("#00D2FF", "#3EF8BD", "#AF4BD4", "#FFB020", "#FF5E7E", "#FFF2EFE7");

    public static readonly DependencyProperty BurstNonceProperty =
        DependencyProperty.Register(
            nameof(BurstNonce),
            typeof(int),
            typeof(ConfettiLayer),
            new PropertyMetadata(0, OnBurstNonceChanged));

    public ConfettiLayer()
    {
        IsHitTestVisible = false;
    }

    public int BurstNonce
    {
        get => (int)GetValue(BurstNonceProperty);
        set => SetValue(BurstNonceProperty, value);
    }

    private static void OnBurstNonceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ConfettiLayer layer && layer.IsLoaded && (int)e.NewValue > (int)e.OldValue)
        {
            layer.Burst();
        }
    }

    private void Burst()
    {
        if (!SystemParameters.ClientAreaAnimation || ActualWidth <= 0) return;

        for (int i = 0; i < Pieces; i++)
        {
            var piece = new Rectangle
            {
                Width = 4 + Random.Shared.Next(4),
                Height = 3 + Random.Shared.Next(5),
                RadiusX = 1.5,
                RadiusY = 1.5,
                Fill = Palette[Random.Shared.Next(Palette.Length)],
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            var spin = new RotateTransform();
            piece.RenderTransform = spin;
            Children.Add(piece);

            double startX = ActualWidth * 0.5;
            double startY = ActualHeight * 0.6;
            double endX = startX + ((Random.Shared.NextDouble() - 0.5) * ActualWidth * 0.95);
            double peakY = startY - 40 - Random.Shared.Next(Math.Max(1, (int)(ActualHeight * 0.55)));
            var life = TimeSpan.FromMilliseconds(900 + Random.Shared.Next(500));

            var fall = new DoubleAnimationUsingKeyFrames();
            fall.KeyFrames.Add(new DiscreteDoubleKeyFrame(startY, KeyTime.FromPercent(0)));
            fall.KeyFrames.Add(new EasingDoubleKeyFrame(peakY, KeyTime.FromPercent(0.38), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            fall.KeyFrames.Add(new EasingDoubleKeyFrame(ActualHeight + 12, KeyTime.FromPercent(1), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
            fall.Duration = life;

            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(250)) { BeginTime = life - TimeSpan.FromMilliseconds(250) };
            fall.Completed += (_, _) => Children.Remove(piece);

            piece.BeginAnimation(LeftProperty, new DoubleAnimation(startX, endX, life));
            piece.BeginAnimation(TopProperty, fall);
            piece.BeginAnimation(OpacityProperty, fade);
            spin.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, Random.Shared.Next(-720, 720), life));
        }
    }

    private static Brush[] CreateBrushes(params string[] hexes) => hexes.Select(hex =>
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return (Brush)brush;
    }).ToArray();
}
