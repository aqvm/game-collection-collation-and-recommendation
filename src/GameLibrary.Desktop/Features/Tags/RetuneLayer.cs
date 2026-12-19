using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Tags;

/// <summary>One game that a saved meaning moved, as the moment shows it.</summary>
internal sealed record RetuneMove(string Title, Trait Trait, string Low, string High, double From, double To, string? CoverPath, uint? Accent)
{
    public bool ChangesSide => Math.Sign(From - 0.5) != Math.Sign(To - 0.5);
}

/// <summary>A meaning that was just saved for every game at once, and the games it moved.</summary>
internal sealed record TagRetune(string Tag, bool ToAppsMeaning, int Games, int ChangingSides, IReadOnlyList<RetuneMove> Moves);

/// <summary>
/// The moment a tag's meaning is saved. One choice has just rewritten the explanation on every game that carries the
/// tag, so the page shows it happening: a ripple leaves the button, and each game that moved rides its scale from
/// where it sat to where it sits now, crossing sides with a snap, while a count climbs to the true total. It never
/// takes a click, any press or key hurries it to the end, and with motion reduced it shows the end, still.
/// </summary>
internal sealed class RetuneLayer : Panel
{
    private const double TokenWidth = 96;
    private const double TokenHeight = 45;
    private const double LaneGap = 96;
    private const double Header = 74;
    private const double Arrive = 0.32;
    private const double Slide = 0.5;
    private const double Hold = 1.05;
    private const double Leave = 0.3;
    internal static readonly Color LowColor = Color.Parse("#59D9ED");
    internal static readonly Color HighColor = Color.Parse("#FF875A");

    private readonly Timeline _timeline;
    private readonly Painter _painter;
    private readonly List<Mover> _movers = [];
    private readonly List<Lane> _lanes = [];
    private TagRetune? _shown;
    private Point? _armed;
    private Point _origin;
    private double _t;
    private double _finale;
    private double _length;
    private bool _resolved;

    public RetuneLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _timeline = new Timeline(this);
        _painter = new Painter(Draw);
        Children.Add(_painter);
    }

    /// <summary>What is showing, for tests: null when nothing is.</summary>
    internal TagRetune? Shown => _shown;

    /// <summary>How many games have arrived where they now sit.</summary>
    internal int Landed => _movers.Count(mover => mover.Landed);

    internal int Movers => _movers.Count;

    /// <summary>The scales with a lane, in order, for tests.</summary>
    internal IReadOnlyList<Trait> Scales => [.. _lanes.Select(lane => lane.Trait)];

    /// <summary>The count as it reads now: it climbs with each landing, and ends on every game that moved.</summary>
    internal int Counted => _shown is null ? 0 : _movers.Count == 0 || _resolved ? _shown.Games
        : (int)Math.Round(_shown.Games * (double)Landed / _movers.Count);

    /// <summary>Remembers where the save was pressed, so the moment starts there.</summary>
    public void Arm(Point origin) => _armed = origin;

    public void Play(TagRetune retune)
    {
        Stop();
        _shown = retune;
        _origin = _armed ?? new Point(Bounds.Width * 0.7, Bounds.Height * 0.8);
        _armed = null;
        _resolved = false;
        Opacity = 1;

        var most = Motion.Deranged ? 18 : 12;
        var traits = retune.Moves.Select(move => move.Trait).Distinct().Take(3).ToArray();
        // The scales take turns filling the places, so one with many games cannot leave another with none.
        var chosen = traits
            .SelectMany((trait, lane) => retune.Moves.Where(move => move.Trait == trait).Select((move, turn) => (move, lane, turn)))
            .OrderBy(item => item.turn).ThenBy(item => item.lane)
            .Take(most)
            .OrderBy(item => item.lane)
            .Select(item => item.move)
            .ToArray();
        var width = Math.Min(620, Math.Max(240, Bounds.Width - 120));
        var left = (Bounds.Width - width) / 2;
        var top = Math.Max(Header + 30, (Bounds.Height - traits.Length * LaneGap) / 2 + 20);
        foreach (var (trait, index) in traits.Select((trait, index) => (trait, index)))
        {
            var sample = chosen.First(move => move.Trait == trait);
            _lanes.Add(new Lane(trait, sample.Low, sample.High, left, left + width, top + index * LaneGap));
        }

        var stagger = chosen.Length <= 1 ? 0 : Math.Min(0.11, 0.85 / (chosen.Length - 1));
        for (var i = 0; i < chosen.Length; i++)
        {
            var move = chosen[i];
            var lane = _lanes.First(item => item.Trait == move.Trait);
            var inLane = _movers.Count(mover => mover.Lane == lane);
            var token = Token(move);
            Children.Add(token);
            _movers.Add(new Mover(move, lane, token, Arrive + i * stagger, ((inLane % 3) - 1) * 14 - 34));
        }

        _finale = chosen.Length == 0 ? 0.35 : Arrive + (chosen.Length - 1) * stagger + Slide + 0.12;
        _length = _finale + Hold + Leave;

        if (!Motion.IsEnabled)
        {
            // The same picture, still: every game already where it now sits, with a faint mark where it was.
            foreach (var mover in _movers) mover.Landed = mover.Crossed = true;
            Resolve(sparks: false);
            Show(_finale);
            _timeline.Play(TimeSpan.FromSeconds(1.6 + 0.08 * _movers.Count), _ => { }, Clear);
            return;
        }

        Sound.Play(Cue.Retune, 0);
        Run(0);
    }

    /// <summary>Hurries to the end: every game lands at once and the count completes.</summary>
    public void Skip()
    {
        if (_shown is null || !Motion.IsEnabled || _t >= _finale) return;
        foreach (var mover in _movers) mover.Landed = mover.Crossed = true;
        Run(_finale);
    }

    public void Stop()
    {
        _timeline.Stop();
        Clear();
    }

    // Any press or key, wherever the focus went when the save button disappeared, hurries it to the end.
    private TopLevel? _top;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        _top?.AddHandler(PointerPressedEvent, OnInput, RoutingStrategies.Tunnel, handledEventsToo: true);
        _top?.AddHandler(KeyDownEvent, OnInput, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _top?.RemoveHandler(PointerPressedEvent, OnInput);
        _top?.RemoveHandler(KeyDownEvent, OnInput);
        _top = null;
        Stop();
    }

    private void OnInput(object? sender, RoutedEventArgs e) => Skip();

    private void Run(double from) => _timeline.Play(TimeSpan.FromSeconds(Math.Max(0.05, _length - from)), elapsed => Show(from + elapsed.TotalSeconds), Clear);

    private void Clear()
    {
        foreach (var mover in _movers) Children.Remove(mover.Token);
        _movers.Clear();
        _lanes.Clear();
        _shown = null;
        _t = 0;
        _painter.InvalidateVisual();
    }

    private void Resolve(bool sparks)
    {
        if (_resolved) return;
        _resolved = true;
        if (_shown is { } shown) Announcer.Say(this, $"{Headline(shown)}. {Count(shown)}");
        Sound.Play(Cue.Retune, 1);
        if (sparks) SparkLayer.At(this, new Point(Bounds.Width / 2, Header), Motion.Wild ? Impact.Grand : Impact.Firm, Palette.AccentHover);
    }

    private void Show(double t)
    {
        _t = t;
        var landedSoFar = 0;
        foreach (var mover in _movers)
        {
            var lane = mover.Lane;
            var p = Math.Clamp((t - mover.Start) / Slide, 0, 1);
            var appear = Math.Clamp((t - mover.Start + 0.18) / 0.18, 0, 1);
            var x = lane.X(mover.Move.From) + (lane.X(mover.Move.To) - lane.X(mover.Move.From)) * Overshoot(p);
            mover.X = x;

            if (Motion.IsEnabled && !mover.Crossed && mover.Move.ChangesSide && Math.Sign(x - lane.X(0.5)) == Math.Sign(mover.Move.To - 0.5))
            {
                mover.Crossed = true;
                Sound.Play(Cue.Snap);
                SparkLayer.At(this, new Point(lane.X(0.5), lane.Y), Motion.Wild ? Impact.Grand : Impact.Firm, mover.Move.To > 0.5 ? HighColor : LowColor);
            }
            if (Motion.IsEnabled && !mover.Landed && p >= 1)
            {
                mover.Landed = true;
                Sound.Play(Cue.Tick, Math.Min(10, _movers.Count <= 9 ? 2 + landedSoFar : (int)Math.Round(landedSoFar * 10.0 / (_movers.Count - 1))));
                SparkLayer.At(this, new Point(x, lane.Y + mover.Offset), Impact.Soft, mover.Move.To > 0.5 ? HighColor : LowColor);
            }
            if (mover.Landed) landedSoFar++;

            var pop = !Motion.IsEnabled ? 1 : p >= 1 ? 1 + 0.18 * Math.Exp(-(t - mover.Start - Slide) * 9) * Math.Cos((t - mover.Start - Slide) * 30) : 0.6 + 0.4 * appear;
            var spin = Motion.Deranged && p is > 0 and < 1 ? Math.Sin(Math.PI * p) * (mover.Move.To > mover.Move.From ? 1 : -1) * 0.5 : 0;
            mover.Token.Opacity = appear;
            mover.Token.RenderTransform = new MatrixTransform(
                Matrix.CreateTranslation(-TokenWidth / 2, -TokenHeight / 2)
                * Matrix.CreateScale(pop, pop)
                * Matrix.CreateRotation(spin)
                * Matrix.CreateTranslation(x, lane.Y + mover.Offset));
        }

        if (t >= _finale) Resolve(sparks: Motion.IsEnabled);
        Opacity = Math.Clamp((_length - t) / Leave, 0, 1);
        _painter.InvalidateVisual();
    }

    /// <summary>Goes a little past where it lands and settles back, as the app's springs do.</summary>
    private static double Overshoot(double p)
    {
        var c1 = Motion.Deranged ? 2.6 : Motion.Wild ? 2.0 : 1.4;
        var c3 = c1 + 1;
        return 1 + c3 * Math.Pow(p - 1, 3) + c1 * Math.Pow(p - 1, 2);
    }

    private static Border Token(RetuneMove move) => new()
    {
        Width = TokenWidth,
        Height = TokenHeight,
        HorizontalAlignment = HorizontalAlignment.Left,
        VerticalAlignment = VerticalAlignment.Top,
        CornerRadius = Radius.Small,
        BorderThickness = new Thickness(1.5),
        BorderBrush = Palette.Brush(move.To > 0.5 ? HighColor : LowColor, 0.9),
        BoxShadow = Shadows.Lifted,
        ClipToBounds = true,
        Opacity = 0,
        Child = new CoverView { Source = move.CoverPath, Title = move.Title, Accent = move.Accent, MonogramSize = 15 },
    };

    private void Draw(DrawingContext context)
    {
        if (_shown is not { } shown) return;
        var t = _t;
        context.FillRectangle(Palette.Brush(Palette.Ink, 0.8 * Math.Clamp(t / 0.2, Motion.IsEnabled ? 0 : 1, 1)), new Rect(Bounds.Size));

        if (Motion.IsEnabled && t < 0.7)
        {
            var reach = Math.Sqrt(Bounds.Width * Bounds.Width + Bounds.Height * Bounds.Height);
            var rings = Motion.Deranged ? 3 : Motion.Wild ? 2 : 1;
            for (var ring = 0; ring < rings; ring++)
            {
                var p = Math.Clamp((t - ring * 0.08) / 0.6, 0, 1);
                if (p <= 0) continue;
                var radius = reach * Motion.Ease.Ease(p);
                context.DrawEllipse(null, new Pen(Palette.Brush(Palette.AccentHover, 0.7 * (1 - p)), 3 + 6 * (1 - p)), _origin, radius, radius);
            }
        }

        var pop = _resolved && Motion.IsEnabled ? 1 + 0.12 * Math.Exp(-(t - _finale) * 7) * Math.Cos((t - _finale) * 22) : 1;
        Centred(context, Headline(shown), TypeScale.Title, FontWeight.Bold, Palette.Text, Header - 18, pop);
        Centred(context, Count(shown), TypeScale.Body, FontWeight.Normal, _resolved ? Palette.AccentHover : Palette.TextMuted, Header + 14, 1);

        foreach (var lane in _lanes)
        {
            var mid = lane.X(0.5);
            context.DrawLine(new Pen(Palette.Brush(Palette.Hairline), 3, lineCap: PenLineCap.Round), new Point(lane.Left, lane.Y), new Point(lane.Right, lane.Y));
            context.DrawLine(new Pen(Palette.Brush(LowColor, 0.55), 3, lineCap: PenLineCap.Round), new Point(lane.Left, lane.Y), new Point(mid - 6, lane.Y));
            context.DrawLine(new Pen(Palette.Brush(HighColor, 0.55), 3, lineCap: PenLineCap.Round), new Point(mid + 6, lane.Y), new Point(lane.Right, lane.Y));
            context.DrawLine(new Pen(Palette.Brush(Palette.TextFaint), 1.5), new Point(mid, lane.Y - 8), new Point(mid, lane.Y + 8));
            Text(context, lane.Low, TypeScale.Caption, FontWeight.Bold, LowColor, new Point(lane.Left, lane.Y + 12), 0);
            Text(context, lane.High, TypeScale.Caption, FontWeight.Bold, HighColor, new Point(lane.Right, lane.Y + 12), 1);
        }

        foreach (var mover in _movers.Where(mover => mover.Token.Opacity > 0))
        {
            var lane = mover.Lane;
            var from = new Point(lane.X(mover.Move.From), lane.Y + mover.Offset);
            var color = mover.Move.To > 0.5 ? HighColor : LowColor;
            context.DrawLine(new Pen(Palette.Brush(color, 0.45 * mover.Token.Opacity), 2, dashStyle: DashStyle.Dot), from, new Point(mover.X, from.Y));
            context.DrawEllipse(Palette.Brush(Palette.TextFaint, 0.8 * mover.Token.Opacity), null, from, 3.5, 3.5);
        }
    }

    private static string Headline(TagRetune shown) => shown.ToAppsMeaning
        ? $"“{shown.Tag}” means what the app says again"
        : $"“{shown.Tag}” now means what you say";

    private string Count(TagRetune shown)
    {
        if (shown.Games == 0) return "No games moved.";
        var counted = Counted;
        var games = counted == 1 ? "game" : "games";
        if (!_resolved) return $"{counted:N0} {games} moving…";
        return shown.ChangingSides switch
        {
            0 => $"{counted:N0} {games} moved.",
            var sides when sides == shown.Games => $"{counted:N0} {games} moved, and all changed sides.",
            var sides => $"{counted:N0} {games} moved, and {sides:N0} changed sides.",
        };
    }

    private void Centred(DrawingContext context, string words, double size, FontWeight weight, Color color, double y, double scale)
    {
        var text = Format(words, size, weight, color);
        var centre = new Point(Bounds.Width / 2, y + text.Height / 2);
        using (context.PushTransform(Matrix.CreateTranslation(-centre.X, -centre.Y) * Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(centre.X, centre.Y)))
            context.DrawText(text, new Point(centre.X - text.Width / 2, y));
    }

    private static void Text(DrawingContext context, string words, double size, FontWeight weight, Color color, Point at, double align)
    {
        var text = Format(words, size, weight, color);
        context.DrawText(text, new Point(at.X - text.Width * align, at.Y));
    }

    private static FormattedText Format(string words, double size, FontWeight weight, Color color)
        => new(words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: weight), size, Palette.Brush(color));

    /// <summary>Draws beneath the games: a panel cannot draw for itself.</summary>
    private sealed class Painter(Action<DrawingContext> draw) : Control
    {
        public override void Render(DrawingContext context) => draw(context);
    }

    private sealed record Lane(Trait Trait, string Low, string High, double Left, double Right, double Y)
    {
        public double X(double value) => Left + (Right - Left) * Math.Clamp(value, 0, 1);
    }

    private sealed class Mover(RetuneMove move, Lane lane, Border token, double start, double offset)
    {
        public RetuneMove Move { get; } = move;
        public Lane Lane { get; } = lane;
        public Border Token { get; } = token;
        public double Start { get; } = start;
        public double Offset { get; } = offset;
        public double X { get; set; }
        public bool Landed { get; set; }
        public bool Crossed { get; set; }
    }
}
