using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Shell;

/// <summary>The old cover is captured before the grid recycles it. No animation owns live library items.</summary>
internal sealed class Rift(CoverPicture cover, Rect origin, bool exile, string title) : Control
{
    private static readonly Color Coal = Color.Parse("#160D24");
    private static readonly Color Amber = Color.Parse("#FFBF57");
    private static readonly Color Flame = Color.Parse("#FF502A");
    private static readonly Color Sky = Color.Parse("#70EAFF");
    private double _time;
    private FormattedText? _initials;

    internal static List<Rift> Capture(Visual layer, TopLevel root, LibraryEntry[] changes, bool exile,
        Dictionary<GameId, (CoverPicture Picture, Rect Origin)> banished)
    {
        if (exile) banished.Clear();
        var ids = changes.Select(change => change.Id).ToHashSet();
        var actors = new List<Rift>();
        foreach (var art in root.GetVisualDescendants().OfType<CoverView>()
            .Where(view => view.IsEffectivelyVisible && view.Bounds.Width > 0 && view.Game is { } id && ids.Contains(id))
            .OrderByDescending(view => view.FindAncestorOfType<GameCardView>() != null))
        {
            if (art.Game is not { } id || !ids.Contains(id) || art.TranslatePoint(default, layer) is not { } at) continue;
            var rect = new Rect(at, art.Bounds.Size);
            if (!new Rect(layer.Bounds.Size).Contains(rect.Center)) continue;
            var picture = art.Picture;
            if (exile) banished[id] = (picture, rect);
            actors.Add(new Rift(picture, rect, exile, art.Title ?? string.Empty));
            ids.Remove(id);
            if (actors.Count == 6) break;
        }
        if (!exile)
        {
            foreach (var game in changes)
            {
                if (actors.Count == 6) break;
                if (ids.Contains(game.Id) && banished.Remove(game.Id, out var saved))
                    actors.Add(new Rift(saved.Picture, saved.Origin, false, game.Title));
            }
        }
        if (actors.Count == 0)
        {
            var tint = CoverView.FromTitle(changes[0].Title);
            actors.Add(new Rift(new CoverPicture(null, Palette.Brush(tint)),
                new Rect(layer.Bounds.Width / 2 - 64, layer.Bounds.Height / 2 - 80, 128, 160), exile, changes[0].Title));
        }
        return actors;
    }

    public void DrawAt(double time)
    {
        _time = Math.Clamp(time, 0, 1);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var t = exile ? _time : 1 - _time;
        var open = Math.Min(1, Math.Min(t * 6, (1 - t) * 5));
        var width = Math.Min(230, origin.Width);
        var height = width * origin.Height / origin.Width;
        var mouth = new Point(origin.Center.X, Math.Min(Bounds.Height - 30, origin.Center.Y + height * 0.48));
        var hue = exile ? Flame : Sky;
        var hot = exile ? Amber : Colors.White;
        var radius = width * 0.75 * open;
        var fall = Math.Clamp((t - 0.12) / 0.63, 0, 1);
        var depth = fall * fall;
        if (open > 0)
        {
            var heat = new RadialGradientBrush
            {
                GradientStops = { new GradientStop(hue, 0), new GradientStop(Color.FromArgb(0, hue.R, hue.G, hue.B), 1) },
                Opacity = 0.82 * open,
            };
            context.DrawEllipse(heat, null, mouth, radius * 1.6, radius * 0.53);
            context.DrawEllipse(Palette.Brush(Coal), new Pen(Palette.Brush(hue), 3), mouth, radius, radius * 0.18);
        }

        // A brief recoil precedes the fall. Clip at the lip so the cover disappears into the opening.
        if (fall < 1)
        {
            var center = new Point(origin.Center.X, origin.Center.Y - 21 * Math.Sin(Math.Min(1, t * 3) * Math.PI) + depth * (height + 36));
            var scale = (1 - depth * 0.58) * (1 + 0.09 * Math.Sin(2 * Math.PI * fall));
            using var clip = context.PushClip(new Rect(0, 0, Bounds.Width, mouth.Y + 3));
            using var move = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateRotation(fall * fall * 0.7 - 0.12 * Math.Sin(fall * Math.PI)) * Matrix.CreateTranslation(center.X, center.Y));
            var area = new Rect(-width / 2, -height / 2, width, height);
            using var rounded = context.PushClip(new RoundedRect(area, 10));
            cover.Draw(context, area);
            if (cover.Image == null)
            {
                _initials ??= new FormattedText(CoverView.Monogram(title), CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.Bold),
                    Math.Min(width, height) * 0.35, Brushes.White);
                context.DrawText(_initials, new Point(-_initials.Width / 2, -_initials.Height / 2));
            }
            context.DrawRectangle(Palette.Brush(Coal, fall * 0.7), new Pen(Palette.Brush(hot, open), 3), area, 10, 10);
        }
        if (open <= 0) return;
        var rim = new Pen(Palette.Brush(hot, open), 2);
        var last = mouth - new Vector(radius, 0);
        for (var i = 1; i <= 48; i++)
        {
            var angle = Math.PI * i / 48;
            var next = mouth + new Vector(-radius * Math.Cos(angle), radius * 0.18 * Math.Sin(angle));
            context.DrawLine(rim, last, next);
            last = next;
        }
        var sparks = Motion.Wild ? 52 : 22;
        for (var i = 0; i < sparks; i++)
        {
            var age = (i * 0.618 + _time * (1.6 + i % 4 * 0.24)) % 1;
            var strength = (1 - age) * open;
            var baseX = Math.Sin(i * 49.2) * radius * 0.9;
            var point = mouth + new Vector(baseX + Math.Sin(6 * age + i) * age * 18, -age * (45 + i % 6 * 24));
            var color = i % 3 == 0 ? hot : hue;
            context.DrawLine(new Pen(Palette.Brush(color, strength), 1 + 2 * strength, lineCap: PenLineCap.Round),
                point, point + new Vector(2 * Math.Cos(i), 2 + 12 * strength));
        }
    }
}
