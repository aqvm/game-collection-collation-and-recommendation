using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Controls;

/// <summary>
/// A place between two poles. A sure value is a solid marker; a guess is a hollow one, so it never reads as
/// a fact; a person's correction is drawn in the accent colour, because it outranks every source.
/// </summary>
internal sealed class ScaleBar : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ScaleBar, double>(nameof(Value), 0.5);
    public static readonly StyledProperty<bool> IsGuessProperty = AvaloniaProperty.Register<ScaleBar, bool>(nameof(IsGuess));
    public static readonly StyledProperty<bool> IsCorrectedProperty = AvaloniaProperty.Register<ScaleBar, bool>(nameof(IsCorrected));

    private const double Marker = 6;

    private static readonly IBrush Track = Palette.Brush(Palette.Hairline);
    private static readonly IPen Tick = new Pen(Palette.Brush(Palette.TextFaint, 0.6), 1);
    private static readonly IBrush Solid = Palette.Brush(Palette.Text);
    private static readonly IBrush Corrected = Palette.Brush(Palette.Accent);
    private static readonly IBrush Hollow = Palette.Brush(Palette.Surface);
    private static readonly IPen GuessRing = new Pen(Palette.Brush(Palette.TextFaint), 1.5, new DashStyle([2, 1.5], 0));
    private static readonly IPen Ring = new Pen(Palette.Brush(Palette.Surface), 2);

    static ScaleBar() => AffectsRender<ScaleBar>(ValueProperty, IsGuessProperty, IsCorrectedProperty);

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool IsGuess
    {
        get => GetValue(IsGuessProperty);
        set => SetValue(IsGuessProperty, value);
    }

    public bool IsCorrected
    {
        get => GetValue(IsCorrectedProperty);
        set => SetValue(IsCorrectedProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, Marker * 2 + 2);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width - Marker * 2;
        if (width <= 0)
            return;
        var middle = Bounds.Height / 2;
        context.DrawRectangle(Track, null, new Rect(Marker, middle - 2, width, 4), 2, 2);
        context.DrawLine(Tick, new Point(Marker + width / 2, middle - 4), new Point(Marker + width / 2, middle + 4));

        var centre = new Point(Marker + width * Math.Clamp(Value, 0, 1), middle);
        if (IsCorrected)
            context.DrawEllipse(Corrected, Ring, centre, Marker, Marker);
        else if (IsGuess)
            context.DrawEllipse(Hollow, GuessRing, centre, Marker - 1, Marker - 1);
        else
            context.DrawEllipse(Solid, Ring, centre, Marker, Marker);
    }
}
