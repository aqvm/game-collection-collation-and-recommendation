using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

/// <summary>
/// Gives everything that can be pressed a body: it rises to meet the pointer, dips where it is pressed, springs back
/// and throws off light. It is installed once for whole kinds of control, so a new button has it without asking.
/// Only what is drawn moves. The control itself stays put, so a press near the edge never slips off.
/// </summary>
internal static class Touch
{
    /// <summary>The colour of what flies off, for controls that stand for something with a colour of its own.</summary>
    public static readonly AttachedProperty<Color?> ColorProperty = AvaloniaProperty.RegisterAttached<Control, Control, Color?>("Color");

    /// <summary>For a part of a pressable control that has its own way of being held, such as a drag handle.</summary>
    public static readonly AttachedProperty<bool> IsStillProperty = AvaloniaProperty.RegisterAttached<Control, Control, bool>("IsStill");

    private static readonly ConditionalWeakTable<Control, TouchBody> Bodies = [];
    private static readonly TimeSpan CarriesOn = TimeSpan.FromSeconds(0.6);
    private static (string Name, long At)? _lastClick;
    private static bool _installed;

    public static void Install()
    {
        if (_installed)
            return;
        _installed = true;

        var song = new HoverSong();
        InputElement.PointerMovedEvent.AddClassHandler<TopLevel>((_, e) =>
            song.Move(e.Source as Visual, e.GetPosition(null), e.GetCurrentPoint(null).Properties.IsLeftButtonPressed), RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.PointerExitedEvent.AddClassHandler<TopLevel>((_, _) => song.Enter(null));

        InputElement.PointerEnteredEvent.AddClassHandler<Button>((button, _) => For(button)?.Hover(true));
        InputElement.PointerExitedEvent.AddClassHandler<Button>((button, _) => For(button)?.Hover(false));
        InputElement.PointerPressedEvent.AddClassHandler<Button>((button, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsLeftButtonPressed)
                For(button)?.Press(e.GetPosition(button));
        }, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<Button>((button, _) => For(button)?.Release(), handledEventsToo: true);
        InputElement.PointerCaptureLostEvent.AddClassHandler<Button>((button, _) => For(button)?.Release(), handledEventsToo: true);
        Button.ClickEvent.AddClassHandler<Button>(OnClick, handledEventsToo: true);
        Control.LoadedEvent.AddClassHandler<Button>(OnLoaded);

        // Holding Space on a focused button presses it down, as a finger would; letting go clicks.
        InputElement.KeyDownEvent.AddClassHandler<Button>((button, e) =>
        {
            if (e.Key == Key.Space && button.IsEffectivelyEnabled && For(button) is { } body)
                body.Press(button.Bounds.WithX(0).WithY(0).Center);
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.KeyUpEvent.AddClassHandler<Button>((button, e) =>
        {
            if (e.Key == Key.Space) For(button)?.Release();
        }, handledEventsToo: true);

        InputElement.PointerEnteredEvent.AddClassHandler<ListBoxItem>((item, _) => For(item)?.Hover(true));
        InputElement.PointerPressedEvent.AddClassHandler<ListBoxItem>(OnItemPressed, handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<ListBoxItem>((item, _) => For(item)?.Release(), handledEventsToo: true);
        InputElement.PointerExitedEvent.AddClassHandler<ListBoxItem>((item, _) =>
        {
            if (For(item) is not { } body) return;
            body.Release();
            body.Hover(false);
        });
        InputElement.PointerCaptureLostEvent.AddClassHandler<ListBoxItem>((item, _) => For(item)?.Release(), handledEventsToo: true);
        ComboBox.IsDropDownOpenProperty.Changed.AddClassHandler<ComboBox>((box, e) =>
        {
            if (e.NewValue is true)
            {
                Sound.Play(Cue.Menu);
                For(box)?.Knock(0.5);
            }
        });

        InputElement.PointerEnteredEvent.AddClassHandler<Slider>((slider, _) => SliderTouch.For(slider).Hover(true));
        InputElement.PointerExitedEvent.AddClassHandler<Slider>((slider, _) => SliderTouch.For(slider).Hover(false));
        InputElement.PointerPressedEvent.AddClassHandler<Slider>((slider, _) => SliderTouch.For(slider).Hold(true), handledEventsToo: true);
        InputElement.PointerReleasedEvent.AddClassHandler<Slider>((slider, _) => SliderTouch.For(slider).Hold(false), handledEventsToo: true);
        InputElement.PointerCaptureLostEvent.AddClassHandler<Slider>((slider, _) => SliderTouch.For(slider).Hold(false), handledEventsToo: true);
        RangeBase.ValueProperty.Changed.AddClassHandler<Slider>((slider, e) => SliderTouch.For(slider).Moved((double)e.OldValue!, (double)e.NewValue!));
    }

    public static T Sparkling<T>(this T control, Color color) where T : Control
    {
        control.SetValue(ColorProperty, color);
        return control;
    }

    /// <summary>The body of a control, for tests. Null when it has none: the parts of scroll bars and sliders do not.</summary>
    internal static TouchBody? For(Control control)
        => control is RepeatButton ? null : Bodies.GetValue(control, owner => new TouchBody(owner));

    private static void OnClick(Button button, RoutedEventArgs e)
    {
        if (!ReferenceEquals(e.Source, button) || For(button) is not { } body)
            return;
        ButtonSounds.Play(button);
        var name = NameOf(button);
        _lastClick = name.Length > 0 ? (name, Environment.TickCount64) : null;
        var (impact, color) = Throws(button);
        if (impact == Impact.Crunch) Sound.Play(Cue.Snap);
        if (impact == Impact.Juice) Sound.Play(Cue.Splash);
        SparkLayer.At(button, body.TakePressedAt() ?? button.Bounds.WithX(0).WithY(0).Center, impact, button.GetValue(ColorProperty) ?? color);
        body.Click();
    }

    /// <summary>Some choices rebuild the very chips they are made with. The new one carries on where the old one left off.</summary>
    private static void OnLoaded(Button button, RoutedEventArgs e)
    {
        if (_lastClick is not { } last || Environment.TickCount64 - last.At > CarriesOn.TotalMilliseconds || NameOf(button) != last.Name)
            return;
        _lastClick = null;
        For(button)?.Click();
    }

    private static void OnItemPressed(ListBoxItem item, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(item).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(visual => visual != item).Any(visual => visual is Button || visual.GetValue(IsStillProperty)) != false)
            return;
        Sound.Play(item.DataContext is Features.Backlog.BacklogRowViewModel ? Cue.Row : Cue.Pick);
        For(item)?.Press(e.GetPosition(item));
        SparkLayer.At(item, e.GetPosition(item), Impact.Soft, Palette.AccentHover);
    }

    private static string NameOf(Button button) => AutomationProperties.GetName(button) ?? button.Name ?? string.Empty;

    private static (Impact Impact, Color Color) Throws(Button button) => button.Classes switch
    {
        var classes when classes.Contains("primary") => (Impact.Juice, Palette.AccentHover),
        var classes when classes.Contains("danger") => (Impact.Firm, Palette.Danger),
        var classes when classes.Contains("chip") => (Impact.Crunch, Palette.AccentHover),
        _ when button is CheckBox or RadioButton => (Impact.Crunch, Palette.AccentHover),
        var classes when classes.Contains("nav") => (Impact.Crunch, Palette.AccentHover),
        _ => (Impact.Soft, Palette.TextMuted),
    };
}

/// <summary>The springs behind one pressable control.</summary>
internal sealed class TouchBody
{
    private const double Depth = 500;
    private readonly Control _owner;
    private readonly MatrixTransform _transform = new();
    private readonly RotateTransform _turn = new();
    private readonly Spring _size;
    private readonly Spring _squash = new(new Feel(440, 21));
    private readonly Spring _x = new(Feel.Snappy);
    private readonly Spring _y = new(Feel.Snappy);
    private readonly Spring _twist = new(Feel.Playful, precision: 0.05);
    private readonly Spring _lean = new(Feel.Playful);
    private readonly SpringDriver _driver;
    private bool _hovered;
    private bool _held;
    private Point? _pressedAt;

    public TouchBody(Control owner)
    {
        _owner = owner;
        _size = new Spring(Snaps ? new Feel(1550, 55) : Feel.Snappy, 1);
        _driver = new SpringDriver(owner, Show, _size, _x, _y, _twist, _squash, _lean);
    }

    internal double Size => _size.Value;

    /// <summary>How far a list row leans toward the pointer, in pixels.</summary>
    internal double Lean => _lean.Value;

    /// <summary>What is moved. A checkbox has no part that can move without its place to click moving too, so it only grows.</summary>
    private Control Part => _owner is CheckBox or RadioButton or ComboBox ? _owner : _owner.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(part => part.Name == "PART_ContentPresenter") ?? _owner;

    private bool Snaps => _owner is CheckBox or RadioButton || _owner.Classes.Contains("nav") || _owner.Classes.Contains("chip");
    private bool Soft => _owner.Classes.Contains("primary") || _owner is ListBoxItem or ComboBox;

    private bool CanShrink => _owner is not (CheckBox or RadioButton or ComboBox);

    /// <summary>A share of the width that comes to about the same few pixels on a small button and a wide one.</summary>
    private double Pixels(double pixels, double most) => Math.Min(most, pixels / Math.Max(1, _owner.Bounds.Width));

    public void Hover(bool over)
    {
        _hovered = over;
        Settle();
    }

    public void Press(Point at)
    {
        _pressedAt = at;
        _held = true;
        if (Motion.IsEnabled && CanShrink && _owner.Bounds is { Width: > 0, Height: > 0 } bounds)
        {
            // It dips at the side that was pressed. A wide row hardly tips, because its ends would swing too far.
            var most = Math.Min(9, 900 / bounds.Width);
            _x.Target = Math.Clamp(at.X / bounds.Width * 2 - 1, -1, 1) * most;
            _y.Target = Math.Clamp(at.Y / bounds.Height * 2 - 1, -1, 1) * most;
        }
        Settle();
        if (Motion.IsEnabled && CanShrink)
            _size.Kick((_size.Target - _size.Value) * 30);
    }

    public void Release()
    {
        if (!_held)
            return;
        _held = false;
        (_x.Target, _y.Target) = (0, 0);
        Settle();
    }

    /// <summary>Where it was pressed, once: a click from the keyboard has no such place.</summary>
    public Point? TakePressedAt()
    {
        var at = _pressedAt;
        _pressedAt = null;
        return at;
    }

    /// <summary>The click itself: it bounces up past where it rests, and its icon gives a shake.</summary>
    public void Click()
    {
        _held = false;
        (_x.Target, _y.Target) = (0, 0);
        Settle();
        Knock(Snaps ? 0.68 : 1);
        if (Motion.IsEnabled)
        {
            foreach (var icon in _owner.GetVisualDescendants().OfType<PathIcon>().Take(1))
                icon.RenderTransform = _turn;
            _twist.Kick(_twist.Velocity > 0 ? -260 : 260);
        }
    }

    public void Knock(double strength)
    {
        if (!Motion.IsEnabled)
            return;
        if (Soft) _squash.Kick(-4.5 * strength);
        _size.Kick(Pixels(10, 0.14) * 26 * strength * Motion.Energy);
        _driver.Wake();
    }

    private void Settle()
    {
        _squash.Target = Motion.IsEnabled && Soft && _held ? 0.16 : 0;
        // A list row is too wide to grow noticeably, so it leans into the pointer instead.
        _lean.Target = Motion.IsEnabled && _hovered && _owner is ListBoxItem ? 5 * Math.Sqrt(Motion.Energy) : 0;
        _size.Target = !Motion.IsEnabled ? 1
            : _held && CanShrink ? 1 - Pixels(9, 0.14)
            : _hovered ? 1 + Pixels(4, 0.08)
            : 1;
        _driver.Wake();
    }

    private void Show()
    {
        var part = Part;
        if (part.RenderTransform != _transform)
            part.RenderTransform = _transform;
        _turn.Angle = _twist.Value;
        var squash = Math.Clamp(_squash.Value, -0.16, 0.18);
        var width = _size.Value * (1 + squash * Pixels(45, 0.6));
        _transform.Matrix = Matrix.CreateScale(width, _size.Value * (1 - squash)) * new Rotate3DTransform(-_y.Value, _x.Value, 0, 0, 0, 0, Depth).Value
            * Matrix.CreateTranslation(_lean.Value, 0);
    }
}

/// <summary>A slider's thumb swells under the hand, ticks as it passes each tenth, and knocks against its ends.</summary>
internal sealed class SliderTouch
{
    private const int Ticks = 10;
    private static readonly ConditionalWeakTable<Slider, SliderTouch> All = [];

    private readonly Slider _slider;
    private readonly ScaleTransform _transform = new();
    private readonly Spring _trail = new(new Feel(480, 19));
    private readonly Spring _impact = new(new Feel(500, 18));
    internal double Stretch => Math.Abs(_trail.Value) + _impact.Value;
    private readonly Spring _size = new(Feel.Snappy, 1);
    private readonly SpringDriver _driver;
    private bool _hovered;
    private bool _held;

    private SliderTouch(Slider slider)
    {
        _slider = slider;
        _driver = new SpringDriver(slider, Show, _size, _trail, _impact);
    }

    internal double Size => _size.Value;

    public static SliderTouch For(Slider slider) => All.GetValue(slider, owner => new SliderTouch(owner));

    private Thumb? Thumb => _slider.GetVisualDescendants().OfType<Thumb>().FirstOrDefault();

    public void Hover(bool over)
    {
        _hovered = over;
        Settle();
    }

    public void Hold(bool held)
    {
        if (_held == held)
            return;
        _held = held;
        Settle();
    }

    public void Moved(double from, double to)
    {
        // Only the person's own movement is felt, not a value that arrives from elsewhere.
        if (!(_held || _slider.IsPointerOver || _slider.IsKeyboardFocusWithin) || _slider.Maximum <= _slider.Minimum)
            return;
        double Tick(double value) => Math.Floor((value - _slider.Minimum) / (_slider.Maximum - _slider.Minimum) * Ticks);
        var end = to <= _slider.Minimum || to >= _slider.Maximum;
        var travel = (to - from) / (_slider.Maximum - _slider.Minimum);
        if (end || Tick(from) != Tick(to)) Sound.Play(end ? to <= _slider.Minimum ? Cue.LowEdge : Cue.HighEdge : Cue.Tick, (int)Tick(to));
        if (!Motion.IsEnabled) return;
        if (end)
        {
            Sound.Play(Cue.Splash);
            _impact.Jump(-Math.Min(0.52, 0.28 + Math.Abs(_trail.Value) * 0.1 + Math.Abs(travel)));
            _impact.Target = 0;
            _trail.Jump(0);
            _size.Kick(4);
            var high = to >= _slider.Maximum;
            var inset = (Thumb?.Bounds.Width ?? 20) / 2;
            var at = new Point(high ? _slider.Bounds.Width - inset : inset, _slider.Bounds.Height / 2);
            SparkLayer.At(_slider, at, Impact.Juice, high ? Color.Parse("#FF875A") : Color.Parse("#59D9ED"));
        }
        else
        {
            if (_held)
            {
                // Move the anchor under the hand. Between input events the tail accelerates
                // toward it, so rapid drags build lag and reversing folds the tail through zero.
                var velocity = _trail.Velocity;
                var delta = travel * _slider.Bounds.Width / 16 * Math.Sqrt(Motion.Energy);
                if (_slider.IsDirectionReversed) delta = -delta;
                _trail.Jump(Math.Clamp(_trail.Value + delta, -2.4, 2.4));
                _trail.Target = 0;
                _trail.Kick(velocity);
            }
            if (Tick(from) != Tick(to)) _size.Kick(3);
        }
        Show();
        _driver.Wake();
    }

    private void Settle()
    {
        _size.Target = !Motion.IsEnabled ? 1 : _held ? 1.4 : _hovered ? 1.15 : 1;
        _driver.Wake();
    }

    private void Show()
    {
        var strain = Math.Clamp(Stretch, -0.52, 2.4);
        var size = Math.Clamp(_size.Value, 0.9, 1.55);
        _transform.ScaleX = size * (1 + (strain < 0 ? strain : strain * 0.1));
        _transform.ScaleY = size / Math.Sqrt(1 + strain * 0.65);
        // Deform the painted part, leaving the draggable thumb and its track at their real sizes.
        if (Thumb is { } thumb && thumb.GetVisualChildren().FirstOrDefault() is SliderDrop face)
        {
            if (face.RenderTransform != _transform) face.RenderTransform = _transform;
            face.Follow(_trail.Value);
        }
    }
}
