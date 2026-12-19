using Avalonia;
using Avalonia.Controls;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// How something moves: stiffer is quicker, less damping overshoots more. The whole app shares these few, so
/// every surface feels made of the same material.
/// </summary>
internal sealed record Feel(double Stiffness, double Damping)
{
    /// <summary>Follows the hand closely and settles without a wobble.</summary>
    public static readonly Feel Responsive = new(380, 34);

    /// <summary>Makes room and comes home: quick, with the slightest give.</summary>
    public static readonly Feel Settling = new(300, 27);

    /// <summary>For things under a finger: there within a few frames, with a spring back when let go.</summary>
    public static readonly Feel Snappy = new(900, 24);

    /// <summary>For moments worth noticing: it overshoots, then rests.</summary>
    public static readonly Feel Playful = new(260, 15);
}

/// <summary>
/// One value pulled toward a target. Unlike a timed transition it can be redirected at any moment and keeps its
/// speed, which is what lets a surface answer the pointer instead of replaying a fixed animation.
/// </summary>
internal sealed class Spring(Feel feel, double value = 0, double precision = 0.001)
{
    private const double Step = 1 / 240.0;
    private const double LongestAdvance = 0.064;

    public double Value { get; private set; } = value;

    public double Velocity { get; private set; }

    public double Target { get; set; } = value;

    public bool IsSettled => Math.Abs(Target - Value) < precision && Math.Abs(Velocity) < precision * 10;

    /// <summary>Moves on by the time since the last frame. A long stall counts as a short one, so nothing leaps.</summary>
    public void Advance(TimeSpan elapsed)
    {
        for (var left = Math.Min(elapsed.TotalSeconds, LongestAdvance); left > 0; left -= Step)
        {
            var step = Math.Min(left, Step);
            Velocity += ((Target - Value) * feel.Stiffness - Velocity * feel.Damping) * step;
            Value += Velocity * step;
        }
        if (IsSettled)
            Jump(Target);
    }

    /// <summary>A knock: adds speed without changing where it will rest.</summary>
    public void Kick(double speed) => Velocity += speed;

    /// <summary>Goes straight to a value and rests there.</summary>
    public void Jump(double to) => (Value, Target, Velocity) = (to, to, 0);
}

/// <summary>
/// Runs a control's springs while any of them is moving, and not a frame longer. With motion reduced every spring
/// goes straight to its target, so what a person sees is the result without the movement.
/// </summary>
internal sealed class SpringDriver(Visual owner, Action apply, params Spring[] springs)
{
    private bool _running;
    private TimeSpan? _last;

    /// <summary>Call after changing a target.</summary>
    public void Wake()
    {
        if (_running)
            return;
        if (!Motion.IsEnabled || TopLevel.GetTopLevel(owner) is not { } top)
        {
            Finish();
            return;
        }
        (_running, _last) = (true, null);
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        if (!Motion.IsEnabled || TopLevel.GetTopLevel(owner) is not { } top)
        {
            _running = false;
            Finish();
            return;
        }

        var elapsed = _last is { } last ? now - last : TimeSpan.FromSeconds(1 / 60.0);
        _last = now;
        foreach (var spring in springs)
            spring.Advance(elapsed);
        apply();
        _running = springs.Any(spring => !spring.IsSettled);
        if (_running)
            top.RequestAnimationFrame(OnFrame);
    }

    private void Finish()
    {
        foreach (var spring in springs)
            spring.Jump(spring.Target);
        apply();
    }
}
