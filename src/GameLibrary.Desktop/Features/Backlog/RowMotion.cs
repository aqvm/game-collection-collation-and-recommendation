using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Backlog;

/// <summary>One row on screen, able to be picked up, to move aside, and to glide home.</summary>
internal sealed class RowMotion
{
    private readonly TranslateTransform _place = new();
    private readonly ScaleTransform _size = new();
    private readonly Spring _y = new(Feel.Settling, precision: 0.1);
    private readonly Spring _lift = new(Feel.Playful);
    private readonly Spring _lag = new(new Feel(430, 30), precision: 0.01);
    private readonly RotateTransform _sway = new();
    private readonly SpringDriver _driver;

    public RowMotion(BacklogRowViewModel row, Border surface)
    {
        (Row, Surface) = (row, surface);
        surface.CornerRadius = Radius.Medium;
        surface.RenderTransform = new TransformGroup { Children = { _size, _sway, _place } };
        _driver = new SpringDriver(surface, Show, _y, _lift, _lag);
    }

    public BacklogRowViewModel Row { get; }

    public Border Surface { get; }

    public double Offset => _y.Value;

    public bool IsLifted => _lift.Target > 0;

    /// <summary>Where the row appears to be, measured down the list and including any movement under way.</summary>
    public double? TopIn(Visual list) => Surface.GetVisualParent()?.TranslatePoint(new Point(0, Surface.Bounds.Y), list)?.Y + _y.Value;

    public void Lift()
    {
        _lift.Target = 1;
        Surface.Background = Palette.Brush(Palette.Overlay);
        Surface.BoxShadow = Shadows.Lifted;
        Raise(1);
        _driver.Wake();
    }

    /// <summary>Follows the hand exactly: a spring here would feel like lag.</summary>
    public void Hold(double offset)
    {
        if (Motion.IsEnabled)
            _lag.Kick(Math.Clamp((_y.Value - offset) * 1.4, -50, 50));
        _y.Jump(offset);
        _driver.Wake();
        Show();
    }

    public void MoveAside(double offset)
    {
        if (_y.Target == offset)
            return;
        _y.Target = offset;
        _driver.Wake();
    }

    public void Drop(double offset = 0)
    {
        (_y.Target, _lift.Target) = (offset, 0);
        _driver.Wake();
    }

    /// <summary>Starts where the row used to be and glides to where it now belongs.</summary>
    public void ArriveFrom(double offset)
    {
        if (!Motion.IsEnabled)
            return;
        _y.Jump(offset);
        Show();
        _y.Target = 0;
        _driver.Wake();
    }

    private void Show()
    {
        _place.Y = _y.Value;
        _sway.Angle = Motion.IsEnabled ? Math.Clamp(_lag.Value, -1.25, 1.25) : 0;
        _size.ScaleX = Motion.IsEnabled ? 1 + 0.02 * _lift.Value : 1;
        _size.ScaleY = _size.ScaleX + Math.Abs(_sway.Angle) * 0.055;
        if (IsLifted || !_lift.IsSettled || !_y.IsSettled || Surface.ZIndex == 0)
            return;
        Surface.Background = Brushes.Transparent;
        Surface.BoxShadow = default;
        Raise(0);
    }

    /// <summary>Rows are drawn in order, so a lifted row must be raised above its neighbours, container and all.</summary>
    private void Raise(int index)
    {
        Surface.ZIndex = index;
        if (Surface.FindAncestorOfType<ListBoxItem>() is { } container)
            container.ZIndex = index;
    }
}

/// <summary>The rows on screen and the one in hand: who moves aside, and what order dropping it would give.</summary>
internal sealed class RowMotions
{
    /// <summary>The margins between two rows in the list.</summary>
    private const double Gap = 2;

    /// <summary>A row that moved further than this arrives in place: gliding past a whole screen of rows is only noise.</summary>
    private const double LongestGlide = 900;

    private readonly Dictionary<GameId, RowMotion> _rows = [];
    private Dictionary<GameId, double> _before = [];
    private IReadOnlyList<BacklogRowViewModel> _pinned = [];
    private RowMotion? _held;
    private int _from;
    private int _to;

    public bool IsDragging => _held is not null;

    public void Add(BacklogRowViewModel row, Border surface)
    {
        var motion = new RowMotion(row, surface);
        _rows[row.Id] = motion;
        surface.AttachedToVisualTree += (_, _) => _rows[row.Id] = motion;
        surface.DetachedFromVisualTree += (_, _) =>
        {
            if (_rows.GetValueOrDefault(row.Id) == motion)
                _rows.Remove(row.Id);
        };
    }

    public RowMotion? Find(GameId id) => _rows.GetValueOrDefault(id);

    public void PickUp(BacklogRowViewModel row, IEnumerable<BacklogRowViewModel> shown)
    {
        if (Find(row.Id) is not { } motion)
            return;
        _pinned = [.. shown.Where(item => item.IsPinned)];
        _from = _to = _pinned.ToList().FindIndex(item => item.Id == row.Id);
        if (_from < 0)
            return;
        _held = motion;
        motion.Lift();
    }

    /// <summary>Moves the held row with the hand and opens a gap where it would land.</summary>
    public void Carry(double offset)
    {
        if (_held is not { } held)
            return;
        var height = held.Surface.Bounds.Height + Gap;
        offset = Math.Clamp(offset, -(_from + 0.4) * height, (_pinned.Count - 1 - _from + 0.4) * height);
        held.Hold(offset);
        var next = Math.Clamp(_from + (int)Math.Round(offset / height), 0, _pinned.Count - 1);
        if (_to != next) Sound.Play(Cue.Snap);
        _to = next;
        for (var index = 0; index < _pinned.Count; index++)
        {
            if (index == _from)
                continue;
            var aside = index > _from && index <= _to ? -height : index < _from && index >= _to ? height : 0;
            Find(_pinned[index].Id)?.MoveAside(aside);
        }
    }

    /// <summary>Lets go. Returns the position to save, or null when the row was put back where it was.</summary>
    public int? Release()
    {
        if (_held is not { } held)
            return null;
        _held = null;
        held.Drop((_to - _from) * (held.Surface.Bounds.Height + Gap));
        return _to == _from ? null : _pinned[_to].Position;
    }

    /// <summary>Puts everything back, as when a drag is abandoned or the new order could not be saved.</summary>
    public void Restore()
    {
        _held = null;
        foreach (var row in _rows.Values)
            row.Drop();
    }

    public void Remember(Visual list)
        => _before = _rows.Values.Select(row => (row.Row.Id, Top: row.TopIn(list))).Where(row => row.Top is not null).ToDictionary(row => row.Id, row => row.Top!.Value);

    /// <summary>After the list was rebuilt, lets each row that was on screen glide from where it was.</summary>
    public void Glide(Visual list)
    {
        _held = null;
        foreach (var row in _rows.Values)
        {
            if (_before.TryGetValue(row.Row.Id, out var before) && row.TopIn(list) is { } now && Math.Abs(before - now) is > 0.5 and < LongestGlide)
                row.ArriveFrom(before - now);
        }
        _before = [];
    }
}
