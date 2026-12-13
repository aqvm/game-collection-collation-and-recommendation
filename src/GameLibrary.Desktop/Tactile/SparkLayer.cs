using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

/// <summary>How much a touch throws off: a ring alone, a ring with some sparks, or a shower.</summary>
internal enum Impact { Soft, Firm, Grand }

/// <summary>
/// Draws what flies off when something is touched, above everything in the window. It never takes a click, draws
/// nothing while nothing happens, and draws nothing at all with motion reduced.
/// </summary>
internal sealed class SparkLayer : Control
{
    private const double Life = 0.55;
    private const double Gravity = 620;

    /// <summary>Enough for the quickest clicking; beyond it the oldest is dropped, so drawing never piles up.</summary>
    private const int MostBursts = 10;

    private static readonly ConditionalWeakTable<TopLevel, SparkLayer> Layers = [];

    private readonly List<Burst> _bursts = [];
    private readonly Random _random = new();
    private bool _running;

    public SparkLayer() => IsHitTestVisible = false;

    public int Playing => _bursts.Count;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top)
            Layers.AddOrUpdate(top, this);
    }

    /// <summary>Throws sparks from a point on a control.</summary>
    public static void At(Visual source, Point point, Impact impact, Color color) => From(source, new Rect(point, default(Size)), impact, color);

    /// <summary>Throws sparks from the edge of an area on a control.</summary>
    public static void From(Visual source, Rect area, Impact impact, Color color)
    {
        if (!Motion.IsEnabled || TopLevel.GetTopLevel(source) is not { } top || !Layers.TryGetValue(top, out var layer)
            || source.TranslatePoint(area.TopLeft, layer) is not { } from || source.TranslatePoint(area.BottomRight, layer) is not { } to)
            return;
        layer.Add(new Rect(from, to), impact, color);
    }

    private void Add(Rect area, Impact impact, Color color)
    {
        var count = impact switch { Impact.Soft => 0, Impact.Firm => 12, _ => 30 };
        var sparks = new Spark[count];
        for (var index = 0; index < count; index++)
        {
            var angle = (index + _random.NextDouble()) / count * Math.Tau;
            var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
            var start = area.Center + new Vector(direction.X * area.Width / 2, direction.Y * area.Height / 2);
            sparks[index] = new Spark(start, direction * (150 + _random.NextDouble() * (impact == Impact.Grand ? 330 : 210)), 1.4 + _random.NextDouble() * 1.8);
        }
        if (_bursts.Count == MostBursts)
            _bursts.RemoveAt(0);
        _bursts.Add(new Burst(area, impact, color, sparks));
        InvalidateVisual();
        if (_running || TopLevel.GetTopLevel(this) is not { } top)
            return;
        _running = true;
        top.RequestAnimationFrame(OnFrame);
    }

    private void OnFrame(TimeSpan now)
    {
        foreach (var burst in _bursts)
            burst.Age = (now - (burst.Began ??= now)).TotalSeconds;
        _bursts.RemoveAll(burst => burst.Age >= Life);
        InvalidateVisual();
        _running = _bursts.Count > 0 && TopLevel.GetTopLevel(this) is not null;
        if (_running)
            TopLevel.GetTopLevel(this)!.RequestAnimationFrame(OnFrame);
    }

    public override void Render(DrawingContext context)
    {
        foreach (var burst in _bursts)
        {
            var progress = Math.Clamp(burst.Age / Life, 0, 1);
            var left = (1 - progress) * (1 - progress);
            var spread = 1 - Math.Exp(-6 * progress);
            if (burst.Area.Width == 0)
            {
                var radius = 5 + spread * (burst.Impact == Impact.Soft ? 24 : 36);
                context.DrawEllipse(Palette.Brush(burst.Color, 0.16 * left), new Pen(Palette.Brush(burst.Color, 0.85 * left), 0.5 + 3 * left), burst.Area.Center, radius, radius);
            }

            // Each spark's place follows from the time alone, drawn as a streak along its path.
            var time = burst.Age;
            foreach (var spark in burst.Sparks)
            {
                Point Place(double at) => spark.Start + spark.Velocity * ((1 - Math.Exp(-5 * at)) / 5) + new Vector(0, Gravity * at * at / 5);
                context.DrawLine(new Pen(Palette.Brush(burst.Color, left), spark.Size, lineCap: PenLineCap.Round), Place(Math.Max(0, time - 0.03)), Place(time));
            }
        }
    }

    private sealed record Spark(Point Start, Vector Velocity, double Size);

    private sealed class Burst(Rect area, Impact impact, Color color, Spark[] sparks)
    {
        public Rect Area { get; } = area;

        public Impact Impact { get; } = impact;

        public Color Color { get; } = color;

        public Spark[] Sparks { get; } = sparks;

        public TimeSpan? Began { get; set; }

        public double Age { get; set; }
    }
}
