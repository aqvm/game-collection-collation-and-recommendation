using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;

namespace GameLibrary.Desktop.Tactile;

/// <summary>Ink is drawn over the window and never participates in pointer routing.</summary>
internal sealed class PointerInk : Control
{
    private readonly List<(Point At, long Time)> _tail = [];
    private readonly List<(Point At, long Time, Color Color)> _drops = [];
    private readonly List<(Point At, long Time)> _rewinds = [];
    private const double RewindLife = 560;
    private static readonly Color[] Rainbow = [Color.Parse("#FF799C"), Color.Parse("#FFD573"), Color.Parse("#69E5AF"), Color.Parse("#61CCFF"), Color.Parse("#B08AFF")];
    private Control? _last;
    private bool _running;

    public PointerInk() => IsHitTestVisible = false;
    internal int Drops => _drops.Count;
    internal int Samples => _tail.Count;
    internal int Rewinds => _rewinds.Count;

    /// <summary>Rings that close in on a point instead of spreading from it: something was taken back.</summary>
    public void Rewind(Point at)
    {
        if (!Motion.IsEnabled) return;
        if (_rewinds.Count >= 3) _rewinds.RemoveAt(0);
        _rewinds.Add((at, Environment.TickCount64));
        Wake();
    }

    public void Move(Point at, Visual? source)
    {
        if (!Motion.IsEnabled) return;
        var target = HoverSong.Target(source);
        if (target != _last)
        {
            if (target is GameCardView card)
            {
                card.Tilt.Rock(2);
                SparkLayer.At(card, new Point(card.Bounds.Width / 2, 8), Impact.Glint, Palette.AccentHover);
            }
            else if (target != null && Motion.Deranged)
                SparkLayer.At(this, at, Impact.Glint, Palette.AccentHover);
            _last = target;
        }
        if (!Motion.Deranged) return;
        var now = Environment.TickCount64;
        if (_tail.Count > 0 && ((Vector)(at - _tail[^1].At)).Length < 4) return;
        if (_tail.Count >= 32) _tail.RemoveAt(0);
        _tail.Add((at, now));
        Wake();
    }

    public void Press(Point at, bool right, Visual? source)
    {
        if (right) Sound.Play(Cue.Menu);
        else if (HoverSong.Target(source) is null or TextBox or Slider or Thumb) Sound.Play(Cue.Drop);
        if (!Motion.IsEnabled) return;
        var now = Environment.TickCount64;
        if (_drops.Count >= 7) _drops.RemoveAt(0);
        _drops.Add((at, now, right ? Palette.AccentHover : HsvColor.ToRgb(now % 360, 0.55, 1)));
        Wake();
    }

    private void Wake()
    {
        if (_running || TopLevel.GetTopLevel(this) is not { } top) return;
        _running = true;
        top.RequestAnimationFrame(Frame);
    }

    private void Frame(TimeSpan time)
    {
        var now = Environment.TickCount64;
        _tail.RemoveAll(p => !Motion.Deranged || now - p.Time > 210);
        _drops.RemoveAll(p => !Motion.IsEnabled || now - p.Time > 480);
        _rewinds.RemoveAll(p => !Motion.IsEnabled || now - p.Time > RewindLife);
        InvalidateVisual();
        _running = false;
        if (_tail.Count + _drops.Count + _rewinds.Count > 0) Wake();
    }

    public override void Render(DrawingContext context)
    {
        if (!Motion.IsEnabled) return;
        var now = Environment.TickCount64;
        if (Motion.Deranged)
        {
            // Draw a tapered ribbon with five parallel strands, fading at the old end.
            for (var i = 1; i < _tail.Count; i++)
            {
                var (a, _) = _tail[i - 1];
                var (b, when) = _tail[i];
                Vector d = b - a;
                if (d.Length is < 1 or > 260) continue;
                var width = Math.Clamp(1 - (now - when) / 210d, 0, 1);
                var normal = new Vector(-d.Y, d.X) * (width * 1.46 / d.Length);
                for (var j = 0; j < Rainbow.Length; j++)
                {
                    var offset = normal * (j - 2);
                    context.DrawLine(new Pen(Palette.Brush(Rainbow[j], 0.72 * width), 1.9 * width, lineCap: PenLineCap.Round), a + offset, b + offset);
                }
            }
        }
        var reach = Math.Max(Bounds.Width, Bounds.Height) * 0.62;
        var rings = Motion.Deranged ? 4 : Motion.Wild ? 3 : 2;
        foreach (var (at, when) in _rewinds)
        {
            for (var ring = 0; ring < rings; ring++)
            {
                var t = Math.Clamp((now - when - ring * 70) / (RewindLife - (rings - 1) * 70), 0, 1);
                if (t is <= 0 or >= 1) continue;
                var r = reach * Math.Pow(1 - t, 2.2) * (1 - ring * 0.06);
                var glow = Math.Sin(Math.PI * t);
                context.DrawEllipse(null, new Pen(Palette.Brush(Palette.AccentHover, 0.55 * glow), 2 + 5 * t), at, r, r);
            }
        }
        foreach (var (at, when, color) in _drops)
        {
            var t = Math.Clamp((now - when) / 480d, 0, 1);
            var fade = (1 - t) * (1 - t);
            var r = 4 + (1 - Math.Pow(1 - t, 3)) * (35 + Motion.Energy * 21);
            context.DrawEllipse(Palette.Brush(color, 0.085 * fade), new Pen(Palette.Brush(color, 0.65 * fade), 1 + 3 * fade), at, r, r);
            context.DrawEllipse(null, new Pen(Palette.Brush(Colors.White, 0.64 * fade), 1.2), at + new Vector(0, -1), r - 2, r - 2);
            context.DrawEllipse(null, new Pen(Palette.Brush(color, 0.46 * fade), 1.6), at, r * 0.62, r * 0.62);
        }
    }
}
