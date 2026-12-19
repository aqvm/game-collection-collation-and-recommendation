using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Charts;

/// <summary>
/// Two shapes over the same genre axes, on one scale of percent: how many of the games, and how much of the time.
/// Pointing near an axis says both figures; the table under the chart holds them all.
/// </summary>
internal sealed class RadarChart : Control
{
    private const double LabelRoom = 34;
    private readonly IReadOnlyList<GenreShare> _genres;
    private readonly double _top;

    public RadarChart(IReadOnlyList<GenreShare> genres)
    {
        _genres = genres;
        // Four rings, each a round number of percent, the outer one reaching the largest share.
        var largest = genres.Max(genre => Math.Max(genre.OfGames, genre.OfHours));
        _top = Math.Max(1, Math.Ceiling(largest * 5)) / 5;
        Height = 340;
        AutomationProperties.SetName(this, "Genre radar. " + string.Join(". ", genres.Select(Describe)));
    }

    public static string Describe(GenreShare genre)
        => $"{genre.Genre}: {Percent(genre.OfGames)} of games, {Percent(genre.OfHours)} of hours";

    public static string Percent(double share) => $"{Math.Round(share * 100).ToString("N0", CultureInfo.CurrentCulture)}%";

    private Point Centre => new(Bounds.Width / 2, Bounds.Height / 2);

    private double Radius => Math.Max(0, Math.Min(Bounds.Width / 2 - 90, Bounds.Height / 2 - LabelRoom));

    private Point At(int axis, double share)
    {
        var angle = (Math.PI * 2 * axis / _genres.Count) - (Math.PI / 2);
        var length = Radius * share / _top;
        return Centre + new Vector(Math.Cos(angle) * length, Math.Sin(angle) * length);
    }

    public override void Render(DrawingContext context)
    {
        // Painted so that the pointer is heard anywhere over the chart, not only on the lines.
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var grid = new Pen(Palette.Brush(Palette.Divider));
        for (var ring = 1; ring <= 4; ring++)
        {
            context.DrawGeometry(null, grid, Shape(_ => _top * ring / 4));
            var label = Words(Percent(_top * ring / 4), Palette.TextFaint, 10);
            context.DrawText(label, At(0, _top * ring / 4) + new Vector(4, -label.Height / 2));
        }

        for (var axis = 0; axis < _genres.Count; axis++)
        {
            context.DrawLine(grid, Centre, At(axis, _top));
            var name = Words(_genres[axis].Genre, Palette.TextMuted, 12);
            var end = At(axis, _top);
            var outward = (end - Centre) / Math.Max(1, Radius);
            context.DrawText(name, end + new Vector((outward.X * 12) - (name.Width * (1 - outward.X) / 2), (outward.Y * 14) - (name.Height / 2)));
        }

        Series(context, axis => _genres[axis].OfGames, ChartColors.First);
        Series(context, axis => _genres[axis].OfHours, ChartColors.Second);
    }

    private void Series(DrawingContext context, Func<int, double> share, Color color)
    {
        context.DrawGeometry(Palette.Brush(color, 0.12), new Pen(Palette.Brush(color), 2), Shape(share));
        for (var axis = 0; axis < _genres.Count; axis++)
            context.DrawEllipse(Palette.Brush(color), new Pen(Palette.Brush(Palette.Surface), 2), At(axis, share(axis)), 5, 5);
    }

    private StreamGeometry Shape(Func<int, double> share)
    {
        var shape = new StreamGeometry();
        using var draw = shape.Open();
        draw.BeginFigure(At(0, share(0)), isFilled: true);
        for (var axis = 1; axis < _genres.Count; axis++) draw.LineTo(At(axis, share(axis)));
        draw.EndFigure(isClosed: true);
        return shape;
    }

    private static FormattedText Words(string text, Color color, double size)
        => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, size, Palette.Brush(color));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var from = e.GetPosition(this) - Centre;
        var turns = (Math.Atan2(from.Y, from.X) + (Math.PI / 2)) / (Math.PI * 2);
        var axis = (((int)Math.Round(turns * _genres.Count) % _genres.Count) + _genres.Count) % _genres.Count;
        ToolTip.SetTip(this, Describe(_genres[axis]));
    }
}
