using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace GameLibrary.Desktop.Design;

/// <summary>The leading half stays round over the value. Only the trailing half is drawn out.</summary>
internal sealed class SliderDrop : Control
{
    private static readonly IBrush Fill = Palette.Brush(Palette.AccentHover);
    private static readonly Pen Rim = new(Palette.Brush(Palette.Ink), 1.5);
    private static readonly IBrush Core = Palette.Brush(Palette.Text);

    internal double Trail { get; private set; }

    internal void Follow(double trail)
    {
        Trail = trail;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(Brushes.Transparent, bounds);
        var center = bounds.Center;
        var radius = Math.Min(8.5, Math.Min(center.X, center.Y));
        var direction = Math.Sign(Trail);
        if (direction == 0)
            context.DrawEllipse(Fill, Rim, center, radius, radius);
        else
        {
            Point At(double x, double y) => new(center.X + direction * x * radius, center.Y + y * radius);
            var tail = 1 + Math.Abs(Trail);
            var body = new StreamGeometry();
            using (var path = body.Open())
            {
                const double arc = 0.552285;
                path.BeginFigure(At(0, -1), true);
                path.CubicBezierTo(At(arc, -1), At(1, -arc), At(1, 0));
                path.CubicBezierTo(At(1, arc), At(arc, 1), At(0, 1));
                path.CubicBezierTo(At(-arc * tail, 1), At(-tail, arc), At(-tail, 0));
                path.CubicBezierTo(At(-tail, -arc), At(-arc * tail, -1), At(0, -1));
                path.EndFigure(true);
            }
            context.DrawGeometry(Fill, Rim, body);
        }
        context.DrawEllipse(Core, null, center, radius * 0.38, radius * 0.38);
    }
}
