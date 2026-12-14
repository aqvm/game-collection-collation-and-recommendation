using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameLibrary.Desktop.Design;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Shell;

/// <summary>
/// The moment a game is finished: a medal lands on its cover in a burst of colour, then gets out of the way. It sits
/// above every page, never takes a click, and with motion reduced the medal simply appears for a moment.
/// </summary>
internal sealed class CelebrationLayer : Control
{
    private const int Pieces = 90;
    private const double Gravity = 900;
    private const double MedalRadius = 42;
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(1.9);
    private static readonly TimeSpan Leaving = TimeSpan.FromSeconds(0.35);
    private static readonly Color Gold = Palette.For(LifecycleState.Done);
    private static readonly IBrush Backing = Palette.Brush(Palette.Ink, 0.78);

    private readonly Spring _medal = new(Feel.Playful);
    private readonly List<Piece> _pieces = [];
    private Point _centre;
    private FormattedText? _words;
    private TimeSpan _elapsed;
    private TimeSpan? _last;
    private int _generation;
    private double _spinAt = -1;
    private Color _accent;

    public bool Spin(Point point)
    {
        if (!IsPlaying || !Motion.IsEnabled || ((Vector)(point - _centre)).Length > MedalRadius) return false;
        _spinAt = _elapsed.TotalSeconds;
        _medal.Kick(4);
        Sound.Play(Cue.Tick, 8);
        Tactile.SparkLayer.At(this, point, Tactile.Impact.Grand, _accent);
        return true;
    }

    public CelebrationLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public bool IsPlaying { get; private set; }

    internal Point Centre => _centre;

    public int PiecesInTheAir => _pieces.Count;

    /// <summary>Plays once from a point. Another finish while it plays starts it afresh there.</summary>
    public void Play(Point centre, string words, Color accent)
    {
        _generation++;
        _spinAt = -1;
        _accent = accent;
        _centre = centre;
        _words = new FormattedText(words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.Bold), TypeScale.Heading, Palette.Brush(Palette.Text));
        _elapsed = TimeSpan.Zero;
        _last = null;
        _pieces.Clear();
        _medal.Jump(0);
        _medal.Target = 1;
        IsPlaying = true;
        if (Motion.IsEnabled)
            Scatter(accent);
        else
            _medal.Jump(1);

        var generation = _generation;
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(now => OnFrame(now, generation));
        // Frames stop while a window is minimised, so the clock alone also ends it.
        DispatcherTimer.RunOnce(() => Stop(generation), Length + TimeSpan.FromSeconds(0.5));
        InvalidateVisual();
    }

    private void Stop(int generation)
    {
        if (generation != _generation)
            return;
        IsPlaying = false;
        _pieces.Clear();
        InvalidateVisual();
    }

    private void Scatter(Color accent)
    {
        var random = new Random(_generation);
        Color[] colours = [Gold, Gold, accent, Palette.AccentHover, Colors.White];
        for (var index = 0; index < Pieces * Motion.Energy; index++)
        {
            var angle = random.NextDouble() * Math.Tau;
            var speed = (160 + random.NextDouble() * 520) * Math.Sqrt(Motion.Energy);
            _pieces.Add(new Piece(
                Palette.Brush(colours[index % colours.Length]),
                new Size(5 + random.NextDouble() * 5, 3 + random.NextDouble() * 4),
                new Vector(Math.Cos(angle) * speed, Math.Sin(angle) * speed - 260),
                random.NextDouble() * Math.Tau,
                (random.NextDouble() - 0.5) * 14));
        }
    }

    private void OnFrame(TimeSpan now, int generation)
    {
        if (generation != _generation || !IsPlaying || TopLevel.GetTopLevel(this) is not { } top)
            return;
        var step = _last is { } last ? now - last : TimeSpan.Zero;
        _last = now;
        _elapsed += step;
        _medal.Advance(step);
        if (_elapsed >= Length)
        {
            Stop(generation);
            return;
        }
        InvalidateVisual();
        top.RequestAnimationFrame(next => OnFrame(next, generation));
    }

    public override void Render(DrawingContext context)
    {
        if (!IsPlaying)
            return;
        var left = Length - _elapsed;
        using var fade = context.PushOpacity(Motion.IsEnabled ? Math.Clamp(left / Leaving, 0, 1) : 1);

        // Each piece's place follows from the time alone, so a dropped frame never changes its path.
        var time = _elapsed.TotalSeconds;
        var slowed = (1 - Math.Exp(-2.2 * time)) / 2.2;
        if (!Motion.IsEnabled) _pieces.Clear();
        foreach (var piece in _pieces)
        {
            var at = new Point(_centre.X + piece.Velocity.X * slowed, _centre.Y + piece.Velocity.Y * slowed + Gravity * time * time / 4);
            using var place = context.PushTransform(Matrix.CreateRotation(piece.Angle + piece.Spin * time) * Matrix.CreateTranslation(at.X, at.Y));
            context.DrawRectangle(piece.Brush, null, new Rect(new Point(-piece.Size.Width / 2, -piece.Size.Height / 2), piece.Size), 1, 1);
        }

        using (context.PushTransform(Matrix.CreateScale(_medal.Value, _medal.Value) * Matrix.CreateTranslation(_centre.X, _centre.Y)))
        {
            var turn = Math.Clamp((time - _spinAt) / 0.65, 0, 1);
            using (context.PushTransform(Matrix.CreateRotation(Math.Tau * Motion.Ease.Ease(turn) * (Motion.Deranged ? 4 : 1))))
            {
                context.DrawEllipse(Palette.Brush(Gold, 0.25), null, default, MedalRadius + 9, MedalRadius + 9);
                context.DrawEllipse(Palette.Brush(Gold), null, default, MedalRadius, MedalRadius);
                const double Icon = 40;
                using (context.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(Icon / 24, Icon / 24)))
                    context.DrawGeometry(Palette.Brush(Palette.Ink), null, Icons.Trophy);
                context.DrawEllipse(null, new Pen(Palette.Brush(_accent), 4), default, MedalRadius - 4, MedalRadius - 4);
            }
            if (_words is { } words)
            {
                var top = MedalRadius + 18;
                context.DrawRectangle(Backing, null, new Rect(-words.Width / 2 - 12, top - 5, words.Width + 24, words.Height + 10), 12, 12);
                context.DrawText(words, new Point(-words.Width / 2, top));
            }
        }
    }

    private sealed record Piece(IBrush Brush, Size Size, Vector Velocity, double Angle, double Spin);
}
