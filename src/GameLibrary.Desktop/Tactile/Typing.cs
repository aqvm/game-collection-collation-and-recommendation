using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

/// <summary>
/// Typing is touching too. Each key gives the box a faint push and a soft key sound, erasing pulls it in with a lower
/// one, and a search's magnifier wiggles as it looks. A search that suddenly finds nothing shakes its head gently;
/// finding something again pops. Installed once for every text box. With motion reduced only the sounds remain.
/// </summary>
internal static class Typing
{
    /// <summary>Set on a search box: true while what it searches shows nothing.</summary>
    public static readonly AttachedProperty<bool> FindsNothingProperty = AvaloniaProperty.RegisterAttached<TextBox, Control, bool>("FindsNothing");

    private static readonly ConditionalWeakTable<TextBox, KeyBody> Bodies = [];
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        InputElement.TextInputEvent.AddClassHandler<TextBox>((box, e) =>
        {
            if (!string.IsNullOrEmpty(e.Text) && !box.IsReadOnly) For(box).Key();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.KeyDownEvent.AddClassHandler<TextBox>((box, e) =>
        {
            if (e.Key is Key.Back or Key.Delete && !string.IsNullOrEmpty(box.Text) && !box.IsReadOnly) For(box).Erase();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        InputElement.GotFocusEvent.AddClassHandler<TextBox>((box, _) => For(box).Focus());
        TextBox.TextProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            // Emptied all at once, as by select-all and delete: a whisk of paper.
            if (box.IsKeyboardFocusWithin && (e.OldValue as string)?.Length > 1 && string.IsNullOrEmpty(e.NewValue as string))
                For(box).Cleared();
        });
        FindsNothingProperty.Changed.AddClassHandler<TextBox>((box, e) =>
        {
            if (!box.IsKeyboardFocusWithin || string.IsNullOrWhiteSpace(box.Text)) return;
            if (e.NewValue is true) For(box).Nothing();
            else For(box).Found();
        });
    }

    internal static KeyBody For(TextBox box) => Bodies.GetValue(box, owner => new KeyBody(owner));
}

/// <summary>The springs behind one text box.</summary>
internal sealed class KeyBody
{
    private readonly TextBox _box;
    private readonly ScaleTransform _scale = new();
    private readonly RotateTransform _turn = new();
    private readonly Spring _size = new(new Feel(620, 24), 1);
    private readonly Spring _wiggle = new(Feel.Playful, precision: 0.05);
    private readonly SpringDriver _driver;
    private int _keys;

    public KeyBody(TextBox box)
    {
        _box = box;
        _driver = new SpringDriver(box, Show, _size, _wiggle);
    }

    /// <summary>Keys typed into this box, for tests.</summary>
    internal int Keys => _keys;

    internal double Size => _size.Value;

    /// <summary>The furthest the box has swelled, and shrunk, since it was last asked. For tests.</summary>
    internal (double Out, double In) TakeReach()
    {
        var reach = (_out, _in);
        (_out, _in) = (1, 1);
        return reach;
    }

    private double _out = 1;
    private double _in = 1;

    /// <summary>How many times a search came back from finding nothing, for tests.</summary>
    internal int Founds { get; private set; }

    /// <summary>The search magnifier or other glyph at the start of the box, when it has one.</summary>
    private Control? Icon => _box.InnerLeftContent as Control;

    private double Push => Math.Min(0.03, 2.4 / Math.Max(80, _box.Bounds.Width)) * Math.Sqrt(Motion.Energy);

    public void Key()
    {
        _keys++;
        Sound.Play(Cue.Key);
        if (!Motion.IsEnabled) return;
        _size.Kick(Push * 34);
        _wiggle.Kick((_keys % 2 == 0 ? 1 : -1) * 150 * Motion.Energy);
        if (Motion.Deranged && Caret() is { } caret)
            SparkLayer.At(_box, caret, Impact.Glint, Palette.AccentHover);
        _driver.Wake();
    }

    public void Erase()
    {
        Sound.Play(Cue.Key, 5);
        if (!Motion.IsEnabled) return;
        _size.Kick(-Push * 30);
        _wiggle.Kick(-90 * Motion.Energy);
        _driver.Wake();
    }

    public void Focus()
    {
        if (!Motion.IsEnabled) return;
        _size.Kick(Push * 40);
        _driver.Wake();
    }

    public void Cleared()
    {
        Sound.Play(Cue.Paper);
        if (!Motion.IsEnabled) return;
        _size.Kick(-Push * 60);
        _wiggle.Kick(-360 * Motion.Energy);
        _driver.Wake();
    }

    /// <summary>The search came up empty: a gentle no, softer than a refused form.</summary>
    public void Nothing()
    {
        Sound.Play(Cue.Empty);
        Refuse.Shake(_box, 0.65);
        if (Icon is { } icon) Refuse.Shake(icon, 0.5);
    }

    /// <summary>Something matches again.</summary>
    public void Found()
    {
        Founds++;
        Sound.Play(Cue.Tick, 7);
        if (!Motion.IsEnabled) return;
        _size.Kick(Push * 70);
        _wiggle.Kick(420 * Motion.Energy);
        _driver.Wake();
    }

    /// <summary>Where the caret is, in the box's own space.</summary>
    private Point? Caret()
    {
        if (_box.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault() is not { } presenter) return null;
        var rect = presenter.TextLayout.HitTestTextPosition(Math.Clamp(_box.CaretIndex, 0, _box.Text?.Length ?? 0));
        return presenter.TranslatePoint(new Point(rect.Right, rect.Center.Y), _box);
    }

    private void Show()
    {
        // Only take an empty transform slot; a shake in progress keeps this scale underneath and gives it back.
        if (_box.RenderTransform is null) _box.RenderTransform = _scale;
        _scale.ScaleX = _scale.ScaleY = Math.Clamp(_size.Value, 0.95, 1.06);
        (_out, _in) = (Math.Max(_out, _size.Value), Math.Min(_in, _size.Value));
        if (Icon is { } icon)
        {
            if (icon.RenderTransform is null) icon.RenderTransform = _turn;
            _turn.Angle = Math.Clamp(_wiggle.Value, -40, 40);
        }
    }
}
