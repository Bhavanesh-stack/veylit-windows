using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Veylit.Controls;

/// <summary>
/// Attached micro-animations (bouncy press, pop-in entrance, check pop, shake, pulse).
/// Everything is finite except Pulse, which runs only while visible, and all of it
/// is skipped when Windows "Animation effects" is turned off.
/// </summary>
public static class Fx
{
    private static bool Enabled => SystemParameters.ClientAreaAnimation;

    public static readonly DependencyProperty BouncyProperty = Register("Bouncy", false, OnBouncyChanged);
    public static readonly DependencyProperty EntranceProperty = Register("Entrance", false, OnEntranceChanged);
    public static readonly DependencyProperty StaggerProperty = Register("Stagger", 0, null);
    public static readonly DependencyProperty CheckPopProperty = Register("CheckPop", false, OnCheckPopChanged);
    public static readonly DependencyProperty ShakeNonceProperty = Register("ShakeNonce", 0, OnShakeChanged);
    public static readonly DependencyProperty PulseProperty = Register("Pulse", false, OnPulseChanged);

    public static void SetBouncy(DependencyObject d, bool v) => d.SetValue(BouncyProperty, v);
    public static bool GetBouncy(DependencyObject d) => (bool)d.GetValue(BouncyProperty);
    public static void SetEntrance(DependencyObject d, bool v) => d.SetValue(EntranceProperty, v);
    public static bool GetEntrance(DependencyObject d) => (bool)d.GetValue(EntranceProperty);
    public static void SetStagger(DependencyObject d, int v) => d.SetValue(StaggerProperty, v);
    public static int GetStagger(DependencyObject d) => (int)d.GetValue(StaggerProperty);
    public static void SetCheckPop(DependencyObject d, bool v) => d.SetValue(CheckPopProperty, v);
    public static bool GetCheckPop(DependencyObject d) => (bool)d.GetValue(CheckPopProperty);
    public static void SetShakeNonce(DependencyObject d, int v) => d.SetValue(ShakeNonceProperty, v);
    public static int GetShakeNonce(DependencyObject d) => (int)d.GetValue(ShakeNonceProperty);
    public static void SetPulse(DependencyObject d, bool v) => d.SetValue(PulseProperty, v);
    public static bool GetPulse(DependencyObject d) => (bool)d.GetValue(PulseProperty);

    private static DependencyProperty Register<T>(string name, T defaultValue, PropertyChangedCallback? changed) =>
        DependencyProperty.RegisterAttached(name, typeof(T), typeof(Fx), new PropertyMetadata(defaultValue, changed));

    private sealed record Rig(ScaleTransform Scale, TranslateTransform Shift);

    private static readonly DependencyProperty RigProperty =
        DependencyProperty.RegisterAttached("Rig", typeof(Rig), typeof(Fx));

    private static Rig GetRig(FrameworkElement element)
    {
        if (element.GetValue(RigProperty) is Rig existing) return existing;

        var rig = new Rig(new ScaleTransform(), new TranslateTransform());
        var group = new TransformGroup();
        group.Children.Add(rig.Scale);
        group.Children.Add(rig.Shift);
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        element.RenderTransform = group;
        element.SetValue(RigProperty, rig);
        return rig;
    }

    private static void ScaleTo(FrameworkElement element, double to, int ms, IEasingFunction ease)
    {
        if (!Enabled) return;
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
        var rig = GetRig(element);
        rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    // --- Bouncy buttons: grow on hover, squish on press, spring back on release ---

    private static void OnBouncyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;

        element.MouseEnter += (_, _) => ScaleTo(element, 1.14, 260, new BackEase { Amplitude = 0.9, EasingMode = EasingMode.EaseOut });
        element.MouseLeave += (_, _) => ScaleTo(element, 1.0, 200, new QuadraticEase());
        element.PreviewMouseLeftButtonDown += (_, _) => ScaleTo(element, 0.82, 80, new QuadraticEase());
        element.PreviewMouseLeftButtonUp += (_, _) => ScaleTo(
            element,
            element.IsMouseOver ? 1.14 : 1.0,
            420,
            new ElasticEase { Oscillations = 2, Springiness = 4, EasingMode = EasingMode.EaseOut });
    }

    // --- Entrance: fade + slide up + pop, optionally staggered by list position ---

    private static void OnEntranceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is FrameworkElement element && e.NewValue is true)
        {
            element.Loaded += (_, _) => PlayEntrance(element);
        }
    }

    private static void PlayEntrance(FrameworkElement element)
    {
        if (!Enabled) return;

        int delay = Math.Min(IndexInList(element) * GetStagger(element), 360);
        TimeSpan start = TimeSpan.FromMilliseconds(delay);
        TimeSpan end = TimeSpan.FromMilliseconds(delay + 320);
        var back = new BackEase { Amplitude = 0.7, EasingMode = EasingMode.EaseOut };

        DoubleAnimationUsingKeyFrames Frames(double from, double to, IEasingFunction? ease)
        {
            var frames = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            frames.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            frames.KeyFrames.Add(new LinearDoubleKeyFrame(from, KeyTime.FromTimeSpan(start)));
            frames.KeyFrames.Add(new EasingDoubleKeyFrame(to, KeyTime.FromTimeSpan(end), ease));
            return frames;
        }

        var rig = GetRig(element);
        element.BeginAnimation(UIElement.OpacityProperty, Frames(0, element.Opacity, null));
        rig.Shift.BeginAnimation(TranslateTransform.YProperty, Frames(10, 0, back));
        rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, Frames(0.9, 1, back));
        rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, Frames(0.9, 1, back));
    }

    private static int IndexInList(DependencyObject element)
    {
        DependencyObject? node = element;
        while (node is not null)
        {
            DependencyObject? parent = VisualTreeHelper.GetParent(node);
            if (node is UIElement && parent is Panel panel && panel.IsItemsHost)
            {
                return Math.Max(0, panel.Children.IndexOf((UIElement)node));
            }
            node = parent;
        }
        return 0;
    }

    // --- Checkbox pop ---

    private static void OnCheckPopChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ToggleButton box || e.NewValue is not true) return;

        // Click (not Checked) so restoring saved ticks on load stays still.
        box.Click += (_, _) =>
        {
            if (!Enabled || box.IsChecked != true) return;
            var pop = new DoubleAnimation(1.7, 1.0, TimeSpan.FromMilliseconds(550))
            {
                EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 5, EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            var rig = GetRig(box);
            rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
        };
    }

    // --- "Nope" shake for rejected input ---

    private static void OnShakeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // Only react to a live increment, not to the binding's initial value.
        if (d is not FrameworkElement element || !element.IsLoaded || !Enabled) return;
        if ((int)e.NewValue <= (int)e.OldValue) return;

        var shake = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        double[] offsets = [-9, 8, -6, 4, -2, 0];
        for (int i = 0; i < offsets.Length; i++)
        {
            shake.KeyFrames.Add(new LinearDoubleKeyFrame(offsets[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55 * (i + 1)))));
        }
        GetRig(element).Shift.BeginAnimation(TranslateTransform.XProperty, shake);
    }

    // --- Heartbeat pulse, only while visible ---

    private static void OnPulseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;

        element.IsVisibleChanged += (_, _) => UpdatePulse(element);
        element.Loaded += (_, _) => UpdatePulse(element);
        element.Unloaded += (_, _) => StopPulse(element);
    }

    private static void UpdatePulse(FrameworkElement element)
    {
        if (!element.IsVisible || !Enabled)
        {
            StopPulse(element);
            return;
        }

        var beat = new DoubleAnimation(1.0, 1.6, TimeSpan.FromMilliseconds(420))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase()
        };
        var rig = GetRig(element);
        rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, beat);
        rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, beat);
    }

    private static void StopPulse(FrameworkElement element)
    {
        if (element.GetValue(RigProperty) is not Rig rig) return;
        rig.Scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        rig.Scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
    }
}
