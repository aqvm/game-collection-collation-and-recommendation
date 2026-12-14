using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tactile;

/// <summary>One melody across the window and its popup roots. Only changing controls advances it.</summary>
internal sealed class HoverSong
{
    private WeakReference<Control>? _last;
    private GameId? _game;
    private Song _song = Songbook.Find(HoverTune.Canon);
    private Point? _lastInside;
    private Point? _lastNote;
    internal int Beat { get; private set; }

    internal static Control? Target(Visual? source)
    {
        Control? thumb = null;
        for (var visual = source; visual != null; visual = visual.GetVisualParent())
        {
            // Moving from a slider track to its thumb, or across a button's icon, is still one hover.
            if (visual is Thumb handle) thumb = handle;
            if (visual is not Control control) continue;
            if (!control.IsEffectivelyEnabled) return null;
            if (control is ScrollBar) return thumb;
            if (control is RepeatButton) continue;
            if (control is Button or Slider or ComboBox or TextBox or ListBoxItem or GameCardView or MenuItem
                || control.GetValue(Touch.IsStillProperty) || control.Name == "TonightWaiting")
                return control;
        }
        return thumb;
    }

    internal int? Enter(Visual? source, Point? at = null, HoverTune tune = HoverTune.Canon)
    {
        if (tune != _song.Id)
        {
            _song = Songbook.Find(tune);
            Beat = 0;
        }
        if (_song.Length == 0) return null;
        var target = Target(source);
        if (target == null)
        {
            // Crossing a hairline gap or a moving edge shouldn't retrigger the same item.
            if (at is { } p && _lastInside is { } inside && ((Vector)(p - inside)).Length < 8) return null;
            _lastInside = _lastNote = null;
            _last = null;
            _game = null;
            return null;
        }
        _lastInside = at;
        var game = (target as GameCardView)?.Cover.Game;
        if (_last != null && _last.TryGetTarget(out var previous) && target == previous && _game == game)
            return null;
        if (at is { } point && _lastNote is { } last && ((Vector)(point - last)).Length < 4) return null;
        _lastNote = at;
        _last = new WeakReference<Control>(target);
        _game = game;
        var note = Beat;
        Beat = (Beat + 1) % _song.Length;
        return note;
    }

    public void Move(Visual? source, Point at, bool dragging)
    {
        if (dragging || !Sound.Enabled || Sound.Volume == 0 || Enter(source, at, Sound.Tune) is not { } note) return;
        _song.Play(note);
    }
}
