using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Features.Tonight;

/// <summary>
/// Tonight's game, face down. Light gathers around it and it grows restless until it turns over; then the light bursts
/// from where it lay. It only draws: the page decides when. With motion reduced it lies still and there is no burst.
/// </summary>
internal sealed class HiddenCard : Control
{
    private const int Motes = 70;
    private const double Depth = 1100;

    /// <summary>How long the card takes to turn edge-on at the end of the build-up.</summary>
    private const double Turn = 0.14;

    private static readonly Pen Frame = new(Palette.Brush(Colors.White, 0.28), 1.5);
    private static readonly Color Deep = Color.Parse("#4F46E5");

    private readonly Mote[] _motes;
    private Color _accent = Palette.Accent;
    private double _elapsed;
    private double _length = 1;
    private bool _bursting;

    public HiddenCard()
    {
        IsHitTestVisible = false;
        var random = new Random(7);
        _motes = [.. Enumerable.Range(0, (int)(Motes * Motion.Energy)).Select(_ => new Mote(random.NextDouble() * Math.Tau, 0.6 + random.NextDouble() * 0.8, random.NextDouble(), 1.2 + random.NextDouble() * 2.2))];
    }

    /// <summary>Where the card lies, which is exactly where the cover will be.</summary>
    public Rect Card { get; set; }

    /// <summary>Draws the build-up at a moment of it.</summary>
    public void Gather(double elapsed, double length, Color accent)
    {
        (_elapsed, _length, _accent, _bursting) = (elapsed, length, accent, false);
        InvalidateVisual();
    }

    /// <summary>Draws the light leaving, at a moment after the card has turned.</summary>
    public void Burst(double elapsed, double length)
    {
        (_elapsed, _length, _bursting) = (elapsed, length, true);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (Card.Width <= 0)
            return;
        using var centred = context.PushTransform(Matrix.CreateTranslation(Card.Center.X, Card.Center.Y));
        if (_bursting)
            RenderBurst(context);
        else
            RenderGathering(context);
    }

    private void RenderGathering(DrawingContext context)
    {
        var progress = Motion.IsEnabled ? Math.Clamp(_elapsed / _length, 0, 1) : 0.4;
        var tension = progress * progress;
        Glow(context, 0.25 + 0.55 * tension, 0.75 + 0.35 * tension);

        if (!Motion.IsEnabled)
        {
            Back(context);
            return;
        }

        // Motes fall toward the card, faster as it fills. Each one's place follows from the time alone.
        var brush = Palette.Brush(Palette.Lighter(_accent));
        foreach (var mote in _motes)
        {
            var fall = (_elapsed * Motion.Energy * (0.5 + tension) * mote.Speed + mote.Phase) % 1;
            var swirl = Motion.Wild ? Math.Tau * fall * 0.32 * Motion.Energy : 0;
            var reach = (1 - fall * fall) * Card.Width * 0.72;
            using var fade = context.PushOpacity(Math.Sin(fall * Math.PI) * Math.Min(1, progress * 4));
            context.DrawEllipse(brush, null, new Point(Math.Cos(mote.Angle + swirl) * reach, Math.Sin(mote.Angle + swirl) * reach * 0.62), mote.Size, mote.Size);
        }

        var arriving = 1 - Math.Exp(-9 * _elapsed) * Math.Cos(13 * _elapsed);
        var shake = Math.Sin(_elapsed * (18 + 26 * progress)) * 2.4 * tension;
        var turned = Math.Clamp(1 - (_length - _elapsed) / Turn, 0, 1) * 90;
        var size = (0.7 + 0.3 * arriving) * (1 + 0.06 * tension);
        using var opacity = context.PushOpacity(Math.Clamp(_elapsed / 0.12, 0, 1));
        using var place = context.PushTransform(
            Matrix.CreateScale(size, size)
            * Matrix.CreateRotation(shake * Motion.Energy * Math.PI / 180 + (Motion.Deranged ? Math.Tau * arriving : 0))
            * new Rotate3DTransform(0, turned, 0, 0, 0, 0, Depth).Value
            * Matrix.CreateTranslation(0, 70 * (1 - arriving)));
        Back(context);
    }

    private void Back(DrawingContext context)
    {
        var face = new Rect(-Card.Width / 2, -Card.Height / 2, Card.Width, Card.Height);
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Palette.AccentHover, 0), new GradientStop(Deep, 1) },
        };
        context.DrawRectangle(fill, null, new RoundedRect(face, Radius.Medium), Shadows.Lifted);
        context.DrawRectangle(null, Frame, new RoundedRect(face.Deflate(12), Radius.Small));
        const double Icon = 84;
        using (context.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(Icon / 24, Icon / 24)))
            context.DrawGeometry(Palette.Brush(Colors.White, 0.92), null, Icons.Moon);
    }

    private void RenderBurst(DrawingContext context)
    {
        var progress = Math.Clamp(_elapsed / _length, 0, 1);
        var left = (1 - progress) * (1 - progress);
        var spread = 1 - Math.Exp(-4 * progress);

        using (context.PushOpacity(left))
        {
            if (Motion.Deranged)
            {
                for (var i = 0; i < 48; i++)
                {
                    var direction = new Vector(Math.Cos(i * Math.Tau / 48), Math.Sin(i * Math.Tau / 48));
                    var inner = Card.Width * (0.32 + spread * 0.28);
                    context.DrawLine(new Pen(Palette.Brush(HsvColor.ToRgb(i * 7.5, 0.66, 1), 0.7), 6, lineCap: PenLineCap.Round),
                        default(Point) + direction * inner, default(Point) + direction * (inner + 40 + i % 4 * 26));
                }
            }
            var ring = new Pen(Palette.Brush(Palette.Lighter(_accent), 0.8), 1 + 9 * left);
            context.DrawEllipse(null, ring, default, Card.Width * (0.3 + 0.65 * spread), Card.Width * (0.2 + 0.5 * spread));
            var brush = Palette.Brush(Palette.Lighter(_accent));
            foreach (var mote in _motes)
            {
                var reach = Card.Width * (0.35 + 0.6 * spread * mote.Speed);
                context.DrawEllipse(brush, null, new Point(Math.Cos(mote.Angle) * reach, Math.Sin(mote.Angle) * reach * 0.62 + 90 * progress * progress), mote.Size * 1.5, mote.Size * 1.5);
            }
        }

        // A flash across the face as it turns into view.
        var flash = Math.Clamp(1 - _elapsed / 0.28, 0, 1);
        if (flash > 0)
            context.DrawRectangle(Palette.Brush(Colors.White, 0.55 * flash), null, new RoundedRect(new Rect(-Card.Width / 2, -Card.Height / 2, Card.Width, Card.Height), Radius.Medium));
    }

    private void Glow(DrawingContext context, double strength, double size)
    {
        var glow = new RadialGradientBrush
        {
            RadiusX = RelativeScalar.Middle,
            RadiusY = RelativeScalar.Middle,
            GradientStops =
            {
                new GradientStop(Color.FromArgb((byte)(200 * Math.Clamp(strength, 0, 1)), _accent.R, _accent.G, _accent.B), 0),
                new GradientStop(Color.FromArgb(0, _accent.R, _accent.G, _accent.B), 1),
            },
        };
        context.DrawEllipse(glow, null, default, Card.Width * size, Card.Width * size * 0.68);
    }

    private sealed record Mote(double Angle, double Speed, double Phase, double Size);
}
