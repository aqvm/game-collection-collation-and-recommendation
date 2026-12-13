using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Controls;

/// <summary>
/// Makes a surface behave like a card in the hand: it leans toward the pointer, lifts a little, catches light where
/// the pointer is, and gives when pressed. With motion reduced only the light remains, and it keeps still.
/// </summary>
internal sealed class Tilt
{
    private const double Degrees = 7;
    private const double LiftedBy = 5;
    private const double PressedTo = 0.93;
    private const double Depth = 900;

    private readonly Control _surface;
    private readonly MatrixTransform _transform = new();
    private readonly RadialGradientBrush _light;
    private readonly Spring _x = new(Feel.Responsive);
    private readonly Spring _y = new(Feel.Responsive);
    private readonly Spring _lift = new(Feel.Settling);
    private readonly Spring _press = new(Feel.Snappy, 1);
    private readonly Spring _appear = new(Feel.Playful, 1);
    private readonly Spring _awayX = new(Feel.Settling, precision: 0.1);
    private readonly Spring _awayY = new(Feel.Settling, precision: 0.1);
    private int _deal;
    private bool _dealing;
    private readonly SpringDriver _driver;

    public Tilt(Control surface, CornerRadius corners)
    {
        _surface = surface;
        _surface.RenderTransform = _transform;
        _light = new RadialGradientBrush
        {
            RadiusX = new RelativeScalar(0.75, RelativeUnit.Relative),
            RadiusY = new RelativeScalar(0.75, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(62, 255, 255, 255), 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) },
        };
        Light = new Border { Background = _light, CornerRadius = corners, IsHitTestVisible = false, Opacity = 0 };
        _driver = new SpringDriver(surface, Show, _x, _y, _lift, _press, _appear, _awayX, _awayY);

        surface.PointerEntered += (_, e) => Follow(e);
        surface.PointerMoved += (_, e) => Follow(e);
        surface.PointerExited += (_, _) => Rest();
        surface.PointerCaptureLost += (_, _) => Press(false);
        surface.AddHandler(InputElement.PointerPressedEvent, (_, _) => Press(true), handledEventsToo: true);
        surface.AddHandler(InputElement.PointerReleasedEvent, (_, _) => Press(false), handledEventsToo: true);
        surface.DetachedFromVisualTree += (_, _) =>
        {
            Still();
            Rest();
        };
    }

    /// <summary>The light on the surface, to be placed above whatever should shine.</summary>
    public Border Light { get; }

    /// <summary>How far the surface leans, for tests.</summary>
    internal Vector Lean => new(_x.Value, _y.Value);

    /// <summary>How far the surface is drawn from where it belongs, while it is on its way there.</summary>
    internal Vector Away => new(_awayX.Value, _awayY.Value);

    /// <summary>Something landed on it or chose it: it swells and settles.</summary>
    public void Knock(double strength = 1)
    {
        if (!Motion.IsEnabled)
            return;
        _press.Kick(2.6 * strength);
        _driver.Wake();
    }

    /// <summary>Starts where the surface used to be and glides to where it belongs.</summary>
    public void GlideFrom(Vector away)
    {
        Still();
        if (!Motion.IsEnabled)
            return;
        Leave(away);
        Show();
        _driver.Wake();
    }

    /// <summary>Comes into being after a moment, optionally from somewhere else, like a card being dealt.</summary>
    public void Deal(TimeSpan delay, Vector from = default)
    {
        Still();
        if (!Motion.IsEnabled)
            return;
        var deal = _deal;
        _appear.Jump(0);
        Show();
        DispatcherTimer.RunOnce(() =>
        {
            if (deal != _deal)
                return;
            _appear.Target = 1;
            Leave(from);
            Show();
            _driver.Wake();
        }, delay);
    }

    /// <summary>Ends any journey at once, because the surface now stands for something else.</summary>
    public void Still()
    {
        _deal++;
        _appear.Jump(1);
        _awayX.Jump(0);
        _awayY.Jump(0);
        Show();
    }

    private void Leave(Vector away)
    {
        _awayX.Jump(away.X);
        _awayY.Jump(away.Y);
        (_awayX.Target, _awayY.Target) = (0, 0);
    }

    private void Follow(PointerEventArgs e)
    {
        // Measured in the parent, which does not lean. Measured on the surface, leaning would move the pointer.
        if (_surface.GetVisualParent() is not { } parent || _surface.Bounds is not { Width: > 0, Height: > 0 } bounds)
            return;
        if (Motion.IsEnabled)
        {
            var at = e.GetPosition(parent) - bounds.TopLeft;
            _x.Target = Math.Clamp(at.X / bounds.Width * 2 - 1, -1, 1);
            _y.Target = Math.Clamp(at.Y / bounds.Height * 2 - 1, -1, 1);
        }
        _lift.Target = 1;
        _driver.Wake();
    }

    private void Press(bool pressed)
    {
        if (_press.Target < 1 == pressed)
            return;
        _press.Target = pressed && Motion.IsEnabled ? PressedTo : 1;
        // Even a click shorter than a frame is felt.
        if (Motion.IsEnabled)
            _press.Kick(pressed ? -1.6 : 1.4);
        _driver.Wake();
    }

    private void Rest()
    {
        (_x.Target, _y.Target, _lift.Target, _press.Target) = (0, 0, 0, 1);
        _driver.Wake();
    }

    private void Show()
    {
        Light.Opacity = Math.Clamp(_lift.Value, 0, 1);
        var at = new RelativePoint(0.5 + _x.Value / 2, 0.5 + _y.Value / 2, RelativeUnit.Relative);
        (_light.Center, _light.GradientOrigin) = (at, at);
        // Opacity is left alone unless a deal is under way, because others may fade the surface too.
        if (_appear.Value != 1 || _dealing)
            _surface.Opacity = Math.Clamp(_appear.Value * 2, 0, 1);
        _dealing = _appear.Value != 1;
        var size = _press.Value * (0.7 + 0.3 * _appear.Value);
        _transform.Matrix = Motion.IsEnabled
            ? Matrix.CreateScale(size, size)
                * new Rotate3DTransform(-_y.Value * Degrees, _x.Value * Degrees, 0, 0, 0, 0, Depth).Value
                * Matrix.CreateTranslation(_awayX.Value, _awayY.Value - LiftedBy * _lift.Value)
            : Matrix.Identity;
    }
}
