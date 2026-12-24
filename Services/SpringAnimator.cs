using System.Diagnostics;
using System.Windows.Media;

namespace Veylit.Services;

/// <summary>
/// Spring physics preset defined by stiffness and damping coefficients (unit mass).
/// </summary>
public readonly record struct SpringPreset(double Stiffness, double Damping)
{
    public static readonly SpringPreset Grow = new(Stiffness: 305.0, Damping: 27.2);
    public static readonly SpringPreset Peek = new(Stiffness: 430.0, Damping: 35.5);
    public static readonly SpringPreset Shrink = new(Stiffness: 500.0, Damping: 42.5);
}

internal sealed class SpringChannel
{
    private const double PositionEpsilon = 0.05;
    private const double VelocityEpsilon = 0.4;

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; private set; }

    public SpringChannel(double initialValue)
    {
        Value = initialValue;
        Target = initialValue;
    }

    public void SetTarget(double target) => Target = target;

    public bool IsSettled =>
        Math.Abs(Value - Target) < PositionEpsilon &&
        Math.Abs(Velocity) < VelocityEpsilon;

    public void Step(double dt, double stiffness, double damping)
    {
        double displacement = Value - Target;
        double acceleration = -stiffness * displacement - damping * Velocity;
        Velocity += acceleration * dt;
        Value += Velocity * dt;
    }

    public void SnapToTarget()
    {
        Value = Target;
        Velocity = 0;
    }
}

/// <summary>
/// Interruptible 4-channel spring animator (Width, Height, CornerRadius, OffsetY)
/// powered by CompositionTarget.Rendering. Unsubscribes immediately once settled.
/// </summary>
public sealed class SpringAnimator : IDisposable
{
    private const double MaxFrameDt = 1.0 / 30.0;
    private const double MinFrameDt = 1.0 / 240.0;
    private const double MaxPhysicsSubStep = 1.0 / 240.0;

    private readonly SpringChannel _width;
    private readonly SpringChannel _height;
    private readonly SpringChannel _cornerRadius;
    private readonly SpringChannel _offsetY;
    private readonly Action<double, double, double, double> _onFrame;

    private SpringPreset _preset = SpringPreset.Grow;
    private bool _subscribed;
    private long _lastTimestamp;
    private TimeSpan _lastRenderingTime = TimeSpan.MinValue;

    public bool IsRunning => _subscribed;

    public SpringAnimator(
        double initialWidth,
        double initialHeight,
        double initialCornerRadius,
        double initialOffsetY,
        Action<double, double, double, double> onFrame)
    {
        _width = new SpringChannel(initialWidth);
        _height = new SpringChannel(initialHeight);
        _cornerRadius = new SpringChannel(initialCornerRadius);
        _offsetY = new SpringChannel(initialOffsetY);
        _onFrame = onFrame;
    }

    public void AnimateTo(double width, double height, double cornerRadius, double offsetY, SpringPreset preset)
    {
        _preset = preset;
        _width.SetTarget(width);
        _height.SetTarget(height);
        _cornerRadius.SetTarget(cornerRadius);
        _offsetY.SetTarget(offsetY);

        if (AllSettled())
        {
            SnapAndStop();
            return;
        }

        if (!_subscribed)
        {
            _lastTimestamp = Stopwatch.GetTimestamp();
            _lastRenderingTime = TimeSpan.MinValue;
            CompositionTarget.Rendering += OnRendering;
            _subscribed = true;
        }
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (e is RenderingEventArgs args)
        {
            if (args.RenderingTime == _lastRenderingTime)
            {
                return;
            }
            _lastRenderingTime = args.RenderingTime;
        }

        long now = Stopwatch.GetTimestamp();
        double dt = (double)(now - _lastTimestamp) / Stopwatch.Frequency;
        _lastTimestamp = now;
        dt = Math.Clamp(dt, MinFrameDt, MaxFrameDt);

        int steps = Math.Max(1, (int)Math.Ceiling(dt / MaxPhysicsSubStep));
        double subDt = dt / steps;

        for (int i = 0; i < steps; i++)
        {
            _width.Step(subDt, _preset.Stiffness, _preset.Damping);
            _height.Step(subDt, _preset.Stiffness, _preset.Damping);
            _cornerRadius.Step(subDt, _preset.Stiffness, _preset.Damping);
            _offsetY.Step(subDt, _preset.Stiffness, _preset.Damping);
        }

        if (AllSettled())
        {
            SnapAndStop();
            return;
        }

        _onFrame(
            Math.Max(1, _width.Value),
            Math.Max(1, _height.Value),
            Math.Max(0, _cornerRadius.Value),
            _offsetY.Value);
    }

    private bool AllSettled() =>
        _width.IsSettled && _height.IsSettled && _cornerRadius.IsSettled && _offsetY.IsSettled;

    private void SnapAndStop()
    {
        _width.SnapToTarget();
        _height.SnapToTarget();
        _cornerRadius.SnapToTarget();
        _offsetY.SnapToTarget();
        Unsubscribe();
        _onFrame(_width.Value, _height.Value, _cornerRadius.Value, _offsetY.Value);
    }

    private void Unsubscribe()
    {
        if (!_subscribed) return;
        CompositionTarget.Rendering -= OnRendering;
        _subscribed = false;
    }

    public void Dispose()
    {
        Unsubscribe();
    }
}
