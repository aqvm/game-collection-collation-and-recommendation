using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Tonight;

/// <summary>The sky uses only the sliders until a pick is public. All trails are bounded in time and space.</summary>
internal sealed class NightSky : Control
{
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private TonightViewModel? _vm;
    private long _last;
    private double _time;
    private double _bloom;
    private readonly Queue<(double Time, Point At, Color Color)> _echoes = [];

    public NightSky()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _clock.Tick += (_, _) =>
        {
            if (!Motion.IsEnabled || !IsEffectivelyVisible || _vm?.Stage != TonightStage.Mood) return;
            var now = Environment.TickCount64;
            var before = _time;
            _time += Math.Clamp((now - _last) / 1000d, 0, 0.10);
            _last = now;
            var sky = Read();
            if (sky.Intensity > 0.55 && TopLevel.GetTopLevel(this) is Window { IsActive: true })
            {
                for (var i = 0; i < sky.Shells; i++)
                    if (Math.Floor(Cycle(before, sky, i)) != Math.Floor(Cycle(_time, sky, i)))
                        Sound.Play(Cue.Bloom);
            }
            if (sky.Vibe > 0.05 && (_echoes.Count == 0 || _time - _echoes.Last().Time >= 0.13))
                _echoes.Enqueue((_time, Drift(sky), sky.Tint(0)));
            while (_echoes.TryPeek(out var oldest) && _time - oldest.Time > 3.8 * sky.Vibe) _echoes.Dequeue();
            InvalidateVisual();
        };
    }

    public double Bloom
    {
        get => _bloom;
        set
        {
            _bloom = value;
            if (_vm?.Stage != TonightStage.Mood) _echoes.Clear();
            InvalidateVisual();
        }
    }

    public void Watch(TonightViewModel? vm)
    {
        if (_vm != null)
            foreach (var mood in _vm.Moods) mood.PropertyChanged -= Changed;
        _vm = vm;
        if (vm is null)
        {
            _clock.Stop();
            _echoes.Clear();
            return;
        }
        foreach (var mood in vm.Moods) mood.PropertyChanged += Changed;
        _clock.Start();
    }

    private void Changed(object? sender, System.ComponentModel.PropertyChangedEventArgs args) => InvalidateVisual();

    internal readonly record struct Sky(double Thinking, double Intensity, double Novelty, double Session, double Commitment, double Neglect)
    {
        public double Geometry => Math.Max(0, 1 - 2 * Thinking);
        public double Vibe => Math.Max(0, 2 * Thinking - 1);
        public double Calm => Math.Pow(Math.Max(0, 1 - 2 * Intensity), 1.3);
        public int Shells => (int)Math.Round(Math.Pow(Intensity, 3) * (4 + Motion.Energy * 2));
        public int Sides => 3 + (int)Math.Round(5 * Commitment);
        public double Period => 1.1 + 1.9 * Session + 1.5 * Vibe;
        public Color Tint(double shift) => HsvColor.ToRgb((32 + 245 * Novelty + shift * (0.22 + Novelty)) % 360, 0.63, 1);
    }

    internal Sky Read()
    {
        double Value(Trait trait)
        {
            var mood = _vm!.Moods.First(m => m.Trait == trait);
            return mood.IsSet ? mood.Value / 100 : 0.5;
        }
        return new(Value(Trait.Thinking), Value(Trait.Intensity), Value(Trait.Novelty),
            Value(Trait.Session), Value(Trait.Commitment), Value(Trait.Neglect));
    }

    private Point Drift(Sky sky)
    {
        var phase = _time * (0.24 + sky.Intensity * 0.62);
        return new Point(Bounds.Width * (0.5 + 0.38 * Math.Sin(phase)), Bounds.Height * (0.42 + 0.27 * Math.Sin(phase * 1.53)));
    }

    private static void Glow(DrawingContext context, Point center, double radius, Color tint, double opacity)
    {
        if (opacity <= 0 || radius <= 0) return;
        context.DrawEllipse(new RadialGradientBrush
        {
            GradientStops = { new GradientStop(tint, 0), new GradientStop(Color.FromArgb(0, tint.R, tint.G, tint.B), 1) },
            Opacity = opacity,
        }, null, center, radius, radius);
    }

    public override void Render(DrawingContext context)
    {
        if (_vm is null || _vm.Stage == TonightStage.Choosing) return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w < 1 || h < 1) return;
        var energy = Motion.Energy;
        if (_vm.Stage != TonightStage.Mood)
        {
            var color = _vm.Pick?.Accent is { } argb ? Color.FromUInt32(argb) : CoverView.FromTitle(_vm.Pick?.Title);
            Glow(context, new Point(w / 2, h * 0.29), w * (0.67 + Bloom), color, 0.10 * energy + Bloom * 0.46);
            return;
        }

        var sky = Read();
        var phase = _time * (0.08 + 0.4 * sky.Intensity);
        var tint = sky.Tint(0);
        var size = Math.Min(w, h);
        Glow(context, Drift(sky), size * 0.73, tint, 0.16 + energy * 0.055);
        Glow(context, new Point(w * 0.95, h * 0.84), size * 0.69, sky.Tint(110), 0.12 + sky.Novelty * 0.16);
        if (Motion.IsEnabled && sky.Vibe > 0)
        {
            foreach (var echo in _echoes)
            {
                var strength = Math.Max(0, 1 - (_time - echo.Time) / (3.8 * sky.Vibe));
                Glow(context, echo.At, size * (0.10 + 0.16 * strength), echo.Color, 0.08 * strength * sky.Vibe);
            }
        }

        if (sky.Calm > 0) Aurora(context, sky, w, h);

        // Neglect turns young starfields into dense amber constellations.
        var stars = 24 + (int)(sky.Neglect * 86);
        var star = Palette.Brush(HsvColor.ToRgb(205 - 163 * sky.Neglect, 0.46, 1), 0.6);
        var link = new Pen(Palette.Brush(tint, sky.Geometry * 0.14), 1);
        Point? previous = null;
        for (var i = 0; i < stars; i++)
        {
            var x = w * (i * 0.618033 % 1) + Math.Cos(i + phase) * 25;
            var y = h * ((i * 0.754877 + phase * 0.021) % 1);
            var at = new Point(x, y);
            var r = 0.8 + 0.6 * Math.Sin(i + phase * 3);
            context.DrawEllipse(star, null, at, r, r);
            if (sky.Geometry > 0 && previous is { } start && i % 3 != 0) context.DrawLine(link, start, at);
            previous = at;
        }
        if (sky.Geometry > 0)
        {
            for (var side = 0; side < 2; side++)
            {
                var center = new Point(w * (side == 0 ? 0.09 : 0.91), h * (side == 0 ? 0.63 : 0.31));
                for (var ring = 1; ring <= 4; ring++)
                    Polygon(context, center, sky.Sides, size * 0.061 * ring, phase * (side == 0 ? 1 : -1) + ring * 0.35,
                        new Pen(Palette.Brush(sky.Tint(40 * ring), sky.Geometry * 0.48), 1.35));
            }
        }

        for (var i = 0; i < sky.Shells; ++i) Firework(context, sky, i, size);
        // Keep the controls legible, leaving full brightness at the edges and below the controls.
        var edge = Math.Clamp((w - 750) / (2 * w), 0.01, 0.35);
        var shade = Color.FromArgb(145, Palette.Canvas.R, Palette.Canvas.G, Palette.Canvas.B);
        var clear = Color.FromArgb(0, Palette.Canvas.R, Palette.Canvas.G, Palette.Canvas.B);
        context.DrawRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(clear, 0), new GradientStop(shade, edge),
                new GradientStop(shade, 1 - edge), new GradientStop(clear, 1) },
        }, null, new Rect(Bounds.Size));
    }

    // The lower edge of each curtain is a tide line. Thinking interpolates between
    // widely spaced knots, while Vibing leaves earlier positions glowing behind it.
    private void Aurora(DrawingContext context, Sky sky, double width, double height)
    {
        var time = _time * 0.85 / sky.Period;
        var folds = 3 + sky.Sides;
        var layers = 2 + (int)Math.Round(sky.Commitment * 2);
        var trails = (int)Math.Round(sky.Vibe * 4);
        var strength = sky.Calm * (0.7 + Math.Min(3, Motion.Energy) * 0.1);
        for (var layer = 0; layer < layers; layer++)
        {
            var tint = sky.Tint(75 + layer * 103);
            var baseLine = 0.25 + 0.61 * layer / (layers - 1);
            double Tide(double x, double t)
            {
                var a = Math.Tau * x;
                return baseLine + 0.105 * Math.Sin(a + t + layer * 2)
                    + 0.060 * Math.Sin(2 * a - 1.7 * t + layer)
                    + 0.028 * Math.Sin(a * sky.Sides + 2 * t);
            }
            double Edge(double x, double t)
            {
                var knot = Math.Floor(x * folds);
                var fraction = x * folds - knot;
                var facet = Tide(knot / folds, t) * (1 - fraction) + Tide((knot + 1) / folds, t) * fraction;
                return height * (Tide(x, t) * (1 - sky.Geometry) + facet * sky.Geometry);
            }

            for (var echo = trails; echo >= 0; echo--)
            {
                var t = time - echo * 0.16;
                var edge = new StreamGeometry();
                var curtain = new StreamGeometry();
                using (var line = edge.Open())
                using (var fill = curtain.Open())
                {
                    var start = new Point(0, Edge(0, t));
                    line.BeginFigure(start, false);
                    fill.BeginFigure(start, true);
                    var steps = folds * 12;
                    for (var i = 1; i <= steps; i++)
                    {
                        var x = (double)i / steps;
                        var at = new Point(x * width, Edge(x, t));
                        line.LineTo(at);
                        fill.LineTo(at);
                    }
                    fill.LineTo(new Point(width, -height * 0.1));
                    fill.LineTo(new Point(0, -height * 0.1));
                    fill.EndFigure(true);
                    line.EndFigure(false);
                }
                var alpha = strength * (echo == 0 ? 1 : 0.28 / echo);
                context.DrawGeometry(new LinearGradientBrush
                {
                    StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                    EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                    GradientStops = { new GradientStop(Colors.Transparent, 0), new GradientStop(Color.FromArgb(0, tint.R, tint.G, tint.B), 0.48), new GradientStop(tint, 1) },
                    Opacity = 0.44 * alpha,
                }, null, curtain);
                context.DrawGeometry(null, new Pen(Palette.Brush(tint, 0.095 * alpha), 15 + sky.Vibe * 18), edge);
                context.DrawGeometry(null, new Pen(Palette.Brush(tint, 0.69 * alpha), 1.6 + sky.Vibe * 2), edge);
            }

            // Veils of light and drifting embers concentrate near the luminous rim.
            var beam = new Pen(Palette.Brush(tint, strength * 0.13), 2);
            var dust = Palette.Brush(sky.Neglect > 0.6 ? Palette.Warning : Colors.White, strength * 0.76);
            var count = 40 + (int)(sky.Neglect * 84);
            for (var i = 0; i < count; i++)
            {
                var x = (i * 0.618034 + time * 0.014) % 1;
                var lift = (time * 0.25 + i * 0.381966) % 1;
                var at = new Point(x * width, Edge(x, time));
                var ray = new Vector(12 * Math.Sin(x * 7 + time), -height * (0.04 + 0.18 * lift));
                context.DrawLine(beam, at, at + ray);
                var radius = 1.6 * Math.Sin(lift * Math.PI);
                context.DrawEllipse(dust, null, at + ray * lift, radius, radius);
            }
        }
    }

    private static Vector Ray(double angle) => new(Math.Cos(angle), Math.Sin(angle));

    private static void Polygon(DrawingContext context, Point center, int sides, double radius, double turn, Pen pen)
    {
        var last = center + Ray(turn) * radius;
        for (var i = 1; i <= sides; i++)
        {
            var next = center + Ray(turn + i * Math.Tau / sides) * radius;
            context.DrawLine(pen, last, next);
            last = next;
        }
    }

    private static double Cycle(double time, Sky sky, int index) => time / sky.Period + index * 0.618 + 0.16;

    private void Firework(DrawingContext context, Sky sky, int index, double size)
    {
        var cycle = Cycle(_time, sky, index);
        var age = cycle % 1;
        var seed = 1 + index * 13 + Math.Floor(cycle) * 17;
        var lane = (index + 0.5) / sky.Shells;
        var center = new Point(Bounds.Width * (lane + 0.06 * Math.Sin(seed * 7.23)),
            Bounds.Height * (0.12 + 0.69 * (0.5 + 0.5 * Math.Cos(seed * 13.51))));
        var tint = sky.Tint(seed * 73);
        var radius = size * (0.12 + sky.Commitment * 0.15) * (0.8 + 0.4 * (seed * 0.513 % 1));
        var progress = 1 - Math.Exp(-4 * age);
        var life = Math.Pow(1 - age, 1.45 - 0.8 * sky.Vibe);
        Glow(context, center, radius * (0.6 + progress), tint, 0.33 * life);
        var spokes = sky.Sides * 3;
        var rotation = seed * 2.4 + age * (0.4 + sky.Vibe);
        if (sky.Geometry > 0)
        {
            var line = new Pen(Palette.Brush(tint, sky.Geometry * life), 2);
            Polygon(context, center, sky.Sides, radius * progress, rotation, line);
            Polygon(context, center, sky.Sides, radius * progress * 0.62, -rotation, line);
        }
        var segments = 1 + (int)(sky.Vibe * 6);
        var tip = Palette.Brush(Colors.White, life * 0.9);
        for (var k = 0; k < segments; k++)
        {
            var strength = 1 - k / (double)segments;
            var head = age - k * ((0.09 + sky.Vibe * 0.58) / segments);
            if (head <= 0) break;
            var pen = new Pen(Palette.Brush(tint, Math.Min(1, 1.35 * life * strength)), 2.1 + sky.Vibe * 2.6 * strength, lineCap: PenLineCap.Round);
            var mist = new Pen(Palette.Brush(tint, life * strength * 0.105), 14 * strength + 2, lineCap: PenLineCap.Round);
            for (var j = 0; j < spokes; j++)
            {
                Point Place(double u)
                {
                    var angle = seed * 2.4 + Math.Tau * j / spokes + u * (0.4 + sky.Vibe);
                    var reach = radius * (1 - Math.Exp(-4 * u)) * (1 - (j % 3) * 0.16);
                    var fall = radius * u * u * (1 - sky.Geometry) * 0.78;
                    return center + Ray(angle) * reach + new Vector(0, fall);
                }
                var step = (0.09 + sky.Vibe * 0.58) / segments;
                var point = Place(head);
                var tail = Place(Math.Max(0, head - step));
                if (sky.Vibe > 0.2) context.DrawLine(mist, point, tail);
                context.DrawLine(pen, point, tail);
                if (k == 0)
                {
                    context.DrawEllipse(tip, null, point, 2.2, 2.2);
                    if (sky.Geometry > 0.5 && j % 3 == 0)
                        Polygon(context, point, sky.Sides, 4 + 9 * progress, rotation, pen);
                }
            }
        }
    }
}
