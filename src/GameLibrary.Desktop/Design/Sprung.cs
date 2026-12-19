using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// Values that move on the shared springs instead of timed transitions, so a fade can be turned around halfway and
/// keeps its speed, as everything else in the app does. With motion reduced they arrive at once.
/// </summary>
internal static class Sprung
{
    /// <summary>For a binding: the opacity a control is pulled toward.</summary>
    public static readonly AttachedProperty<double> OpacityGoalProperty =
        AvaloniaProperty.RegisterAttached<Control, Control, double>("OpacityGoal", double.NaN);

    private static readonly ConditionalWeakTable<Control, Dictionary<AvaloniaProperty, Value>> Values = [];

    static Sprung()
    {
        OpacityGoalProperty.Changed.AddClassHandler<Control>((control, e) =>
        {
            if (e.NewValue is double goal && !double.IsNaN(goal)) control.Toward(Visual.OpacityProperty, goal);
        });
    }

    /// <summary>Pulls a property toward a value. The default feel settles without a wobble, as a fade should.</summary>
    public static void Toward(this Control control, StyledProperty<double> property, double goal, Feel? feel = null)
        => For(control, property, feel).Toward(goal);

    /// <summary>Puts a property at a value at once, as when a control starts over.</summary>
    public static void Jump(this Control control, StyledProperty<double> property, double value)
        => For(control, property, null).Jump(value);

    /// <summary>Where a property is headed, for tests.</summary>
    internal static double GoalOf(Control control, StyledProperty<double> property)
        => Values.TryGetValue(control, out var values) && values.TryGetValue(property, out var value) ? value.Goal : control.GetValue(property);

    private static Value For(Control control, StyledProperty<double> property, Feel? feel)
    {
        var values = Values.GetValue(control, _ => []);
        if (!values.TryGetValue(property, out var value))
            values[property] = value = new Value(control, property, feel ?? Feel.Settling);
        return value;
    }

    private sealed class Value
    {
        private readonly Spring _spring;
        private readonly SpringDriver _driver;

        public Value(Control owner, StyledProperty<double> property, Feel feel)
        {
            _spring = new Spring(feel, owner.GetValue(property));
            _driver = new SpringDriver(owner, () => owner.SetValue(property, _spring.Value), _spring);
        }

        public double Goal => _spring.Target;

        public void Toward(double goal)
        {
            _spring.Target = goal;
            _driver.Wake();
        }

        public void Jump(double value)
        {
            _spring.Jump(value);
            _driver.Wake();
        }
    }

    /// <summary>A shadow partway between two: how high a card is lifted, from 0 resting to 1 lifted.</summary>
    public static BoxShadows Between(BoxShadows rest, BoxShadows lifted, double lift)
    {
        var (a, b) = (rest[0], lifted[0]);
        double Mix(double from, double to) => from + (to - from) * lift;
        byte Channel(byte from, byte to) => (byte)Math.Clamp(Math.Round(Mix(from, to)), 0, 255);
        return new BoxShadows(new BoxShadow
        {
            OffsetX = Mix(a.OffsetX, b.OffsetX),
            OffsetY = Mix(a.OffsetY, b.OffsetY),
            Blur = Math.Max(0, Mix(a.Blur, b.Blur)),
            Spread = Mix(a.Spread, b.Spread),
            Color = Color.FromArgb(Channel(a.Color.A, b.Color.A), Channel(a.Color.R, b.Color.R), Channel(a.Color.G, b.Color.G), Channel(a.Color.B, b.Color.B)),
        });
    }
}
