using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameLibrary.Desktop.Design;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Shell;

/// <summary>The occasions the app marks with a badge, each with its own look, motion and sound.</summary>
internal enum MomentKind
{
    /// <summary>A game finished: confetti bursts out around a gold medal.</summary>
    Finish,

    /// <summary>A game started: streaks launch upward from a green play badge.</summary>
    Start,

    /// <summary>A game paused: motes drift out and hang in the air, as if time stopped.</summary>
    Pause,

    /// <summary>A game set aside: ash falls slowly and sways. A goodbye, not a failure.</summary>
    SetAside,

    /// <summary>A game that never ends: sparks circle an endless figure eight.</summary>
    Endless,

    /// <summary>Games arrived in the library: colour streams in from every side and the count climbs.</summary>
    Arrival,

    /// <summary>A service was connected: a ring of sparks snaps closed.</summary>
    Connected,

    /// <summary>A queue was cleared: a shower of light.</summary>
    AllClear,
}

/// <summary>One moment to show: what kind, the words under the badge, and the colour of the thing it is about.</summary>
/// <param name="Count">For an arrival, the number the words count up to; the words then hold "{0}" for it.</param>
internal sealed record Moment(MomentKind Kind, string Words, Color Accent, int Count = 0)
{
    public static Cue CueFor(MomentKind kind) => kind switch
    {
        MomentKind.Finish => Cue.Finish,
        MomentKind.Start => Cue.Start,
        MomentKind.Pause => Cue.Hold,
        MomentKind.SetAside => Cue.Farewell,
        MomentKind.Endless => Cue.Loop,
        MomentKind.Arrival => Cue.Arrival,
        MomentKind.Connected => Cue.Connect,
        _ => Cue.Clear,
    };

    /// <summary>The moment for reaching a lifecycle state, or null for states that pass quietly.</summary>
    public static MomentKind? For(LifecycleState state) => state switch
    {
        LifecycleState.Done => MomentKind.Finish,
        LifecycleState.Playing => MomentKind.Start,
        LifecycleState.Paused => MomentKind.Pause,
        LifecycleState.Abandoned => MomentKind.SetAside,
        LifecycleState.Endless => MomentKind.Endless,
        _ => null,
    };
}

/// <summary>
/// The moments that matter: a badge lands where the thing happened, wrapped in motion of its own kind, then gets out
/// of the way. It sits above every page and never takes a click. With motion reduced the badge and its words simply
/// appear for a moment, and an arrival shows its full count at once.
/// </summary>
internal sealed class CelebrationLayer : Control
{
    private const int Pieces = 90;
    private const double Gravity = 900;
    private const double MedalRadius = 42;
    private static readonly TimeSpan Leaving = TimeSpan.FromSeconds(0.35);
    private static readonly IBrush Backing = Palette.Brush(Palette.Ink, 0.78);

    private readonly Spring _medal = new(Feel.Playful);
    private readonly List<Piece> _pieces = [];
    private Moment _moment = new(MomentKind.Finish, string.Empty, Palette.Accent);
    private Point _centre;
    private TimeSpan _length;
    private TimeSpan _elapsed;
    private TimeSpan? _last;
    private int _generation;
    private double _spinAt = -1;
    private int _landed;

    public CelebrationLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public bool IsPlaying { get; private set; }

    internal Point Centre => _centre;

    internal MomentKind Kind => _moment.Kind;

    public int PiecesInTheAir => _pieces.Count;

    /// <summary>The words as they read now: an arrival's count climbs as the colour reaches the badge.</summary>
    internal string Words => Read(Counted);

    private string Read(int count) => _moment.Count > 0 ? string.Format(CultureInfo.CurrentCulture, _moment.Words, count) : _moment.Words;

    private int Counted => _moment.Count <= 0 ? 0
        : !Motion.IsEnabled ? _moment.Count
        : (int)Math.Round(_moment.Count * Math.Clamp((_elapsed.TotalSeconds - 0.15) / 0.9, 0, 1));

    public bool Spin(Point point)
    {
        if (!IsPlaying || !Motion.IsEnabled || ((Vector)(point - _centre)).Length > MedalRadius) return false;
        _spinAt = _elapsed.TotalSeconds;
        _medal.Kick(4);
        Sound.Play(Cue.Tick, 8);
        Tactile.SparkLayer.At(this, point, Tactile.Impact.Grand, _moment.Accent);
        return true;
    }

    /// <summary>A finish, as before there were other moments.</summary>
    public void Play(Point centre, string words, Color accent) => Play(centre, new Moment(MomentKind.Finish, words, accent));

    /// <summary>Plays once from a point. Another moment while one plays starts afresh there.</summary>
    public void Play(Point centre, Moment moment)
    {
        _generation++;
        _spinAt = -1;
        _landed = 0;
        _moment = moment;
        _centre = centre;
        _length = TimeSpan.FromSeconds(moment.Kind switch
        {
            MomentKind.Arrival => 2.5,
            MomentKind.Finish or MomentKind.Endless => 1.9,
            MomentKind.SetAside => 2.1,
            _ => 1.6,
        });
        _elapsed = TimeSpan.Zero;
        _last = null;
        _pieces.Clear();
        _medal.Jump(0);
        _medal.Target = 1;
        IsPlaying = true;
        Sound.Play(Moment.CueFor(moment.Kind));
        // Said once, with the full count: a number that climbs is for the eye.
        Announcer.Say(this, Read(moment.Count));
        if (Motion.IsEnabled)
            Scatter();
        else
            _medal.Jump(1);

        var generation = _generation;
        TopLevel.GetTopLevel(this)?.RequestAnimationFrame(now => OnFrame(now, generation));
        // Frames stop while a window is minimised, so the clock alone also ends it.
        DispatcherTimer.RunOnce(() => Stop(generation), _length + TimeSpan.FromSeconds(0.5));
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

    private Color Badge => _moment.Kind switch
    {
        MomentKind.Finish => Palette.For(LifecycleState.Done),
        MomentKind.Start => Palette.For(LifecycleState.Playing),
        MomentKind.Pause => Palette.For(LifecycleState.Paused),
        MomentKind.SetAside => Color.Parse("#C9A3B4"),
        MomentKind.Endless => Palette.For(LifecycleState.Endless),
        MomentKind.Connected or MomentKind.AllClear => Palette.Positive,
        _ => Palette.AccentHover,
    };

    private Geometry Icon => _moment.Kind switch
    {
        MomentKind.Finish => Icons.Trophy,
        MomentKind.Start => Icons.Play,
        MomentKind.Pause => Icons.Pause,
        MomentKind.SetAside => Icons.Archive,
        MomentKind.Endless => Icons.Endless,
        MomentKind.Arrival => Icons.Library,
        MomentKind.Connected => Icons.Link,
        _ => Icons.Check,
    };

    private void Scatter()
    {
        var random = new Random(_generation);
        var badge = Badge;
        Color[] colours = _moment.Kind switch
        {
            MomentKind.SetAside => [Color.Parse("#8A8F9C"), Color.Parse("#C9A3B4"), Color.Parse("#5E6472"), _moment.Accent],
            MomentKind.Arrival => [Color.Parse("#FF799C"), Color.Parse("#FFD573"), Color.Parse("#69E5AF"), Color.Parse("#61CCFF"), Color.Parse("#B08AFF"), _moment.Accent],
            _ => [badge, badge, _moment.Accent, Palette.AccentHover, Colors.White],
        };
        var count = (int)(_moment.Kind switch
        {
            MomentKind.Pause => 36,
            MomentKind.SetAside => 46,
            MomentKind.Endless => 30,
            MomentKind.Connected => 40,
            MomentKind.Arrival => 110,
            _ => Pieces,
        } * Motion.Energy);
        for (var index = 0; index < count; index++)
        {
            var angle = random.NextDouble() * Math.Tau;
            var speed = (160 + random.NextDouble() * 520) * Math.Sqrt(Motion.Energy);
            var velocity = _moment.Kind switch
            {
                // Launched upward within a narrow cone, fast.
                MomentKind.Start => new Vector(Math.Sin(angle) * 0.35, -1) * (speed * 1.5),
                // Out a little way, then held still.
                MomentKind.Pause => new Vector(Math.Cos(angle), Math.Sin(angle)) * (speed * 1.6),
                _ => new Vector(Math.Cos(angle) * speed, Math.Sin(angle) * speed - 260),
            };
            var size = _moment.Kind switch
            {
                MomentKind.Start => new Size(2.5, 12 + random.NextDouble() * 14),
                MomentKind.Pause or MomentKind.Endless => new Size(5 + random.NextDouble() * 3, 5 + random.NextDouble() * 3),
                MomentKind.Arrival => new Size(9 + random.NextDouble() * 6, 5 + random.NextDouble() * 4),
                _ => new Size(5 + random.NextDouble() * 5, 3 + random.NextDouble() * 4),
            };
            _pieces.Add(new Piece(Palette.Brush(colours[index % colours.Length]), size, velocity, random.NextDouble() * Math.Tau,
                (random.NextDouble() - 0.5) * 14, random.NextDouble()));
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
        if (_moment.Kind == MomentKind.Arrival)
        {
            // Each tenth of the colour that reaches the badge knocks it and ticks a step higher.
            var landed = (int)(Math.Clamp((_elapsed.TotalSeconds - 0.15) / 0.9, 0, 1) * 10);
            if (landed > _landed)
            {
                _landed = landed;
                _medal.Kick(1.2);
                Sound.Play(Cue.Tick, landed);
            }
        }
        if (_elapsed >= _length)
        {
            Stop(generation);
            return;
        }
        InvalidateVisual();
        top.RequestAnimationFrame(next => OnFrame(next, generation));
    }

    /// <summary>Where a piece is: its place follows from the time alone, so a dropped frame never changes its path.</summary>
    private Point Place(Piece piece, double time, out double turn)
    {
        turn = piece.Angle + piece.Spin * time;
        switch (_moment.Kind)
        {
            case MomentKind.Start:
                {
                    var travel = (1 - Math.Exp(-3 * time)) / 3;
                    turn = Math.Atan2(piece.Velocity.Y, piece.Velocity.X) + Math.PI / 2;
                    return _centre + piece.Velocity * travel + new Vector(0, Gravity * 0.3 * time * time);
                }
            case MomentKind.Pause:
                {
                    // Out quickly, then stopped dead, breathing faintly.
                    var travel = (1 - Math.Exp(-9 * time)) / 9;
                    var breath = 1 + 0.06 * Math.Sin(time * 5 + piece.Phase * Math.Tau);
                    turn = piece.Angle;
                    return _centre + piece.Velocity * travel * breath;
                }
            case MomentKind.SetAside:
                {
                    var x = (piece.Phase - 0.5) * 340;
                    var y = -170 + piece.Angle * 18 + time * (55 + piece.Phase * 45);
                    var sway = Math.Sin(time * 2.4 + piece.Phase * 9) * 22;
                    return _centre + new Vector(x + sway, y);
                }
            case MomentKind.Endless:
                {
                    // A figure eight around the badge, each spark at its own place on it.
                    var t = piece.Phase * Math.Tau + time * 3.2;
                    var a = 120 * Math.Min(1, time * 3);
                    var d = 1 + Math.Sin(t) * Math.Sin(t);
                    return _centre + new Vector(a * Math.Cos(t) / d, a * Math.Sin(t) * Math.Cos(t) / d);
                }
            case MomentKind.Arrival:
                {
                    // In from far away, each on its own schedule, and gone into the badge.
                    var reach = Math.Max(Bounds.Width, Bounds.Height) * 0.7;
                    var start = piece.Phase * 0.55;
                    var p = Math.Clamp((time - start) / 0.65, 0, 1);
                    var eased = p * p * p;
                    var from = new Vector(Math.Cos(piece.Angle), Math.Sin(piece.Angle)) * reach;
                    turn = piece.Angle + p * 4;
                    return _centre + from * (1 - eased);
                }
            default:
                {
                    var slowed = (1 - Math.Exp(-2.2 * time)) / 2.2;
                    return new Point(_centre.X + piece.Velocity.X * slowed, _centre.Y + piece.Velocity.Y * slowed + Gravity * time * time / 4);
                }
        }
    }

    public override void Render(DrawingContext context)
    {
        if (!IsPlaying)
            return;
        var left = _length - _elapsed;
        using var fade = context.PushOpacity(Motion.IsEnabled ? Math.Clamp(left / Leaving, 0, 1) : 1);

        var time = _elapsed.TotalSeconds;
        if (!Motion.IsEnabled) _pieces.Clear();
        foreach (var piece in _pieces)
        {
            if (_moment.Kind == MomentKind.Arrival && time > piece.Phase * 0.55 + 0.65) continue;
            var at = Place(piece, time, out var turn);
            var opacity = _moment.Kind == MomentKind.Pause ? Math.Clamp(1.4 - time * 0.6, 0, 1) : 1;
            using var faded = context.PushOpacity(opacity);
            using var place = context.PushTransform(Matrix.CreateRotation(turn) * Matrix.CreateTranslation(at.X, at.Y));
            var corner = _moment.Kind is MomentKind.Pause or MomentKind.Endless ? piece.Size.Width / 2 : 1;
            context.DrawRectangle(piece.Brush, null, new Rect(new Point(-piece.Size.Width / 2, -piece.Size.Height / 2), piece.Size), corner, corner);
        }

        var badge = Badge;
        using (context.PushTransform(Matrix.CreateScale(_medal.Value, _medal.Value) * Matrix.CreateTranslation(_centre.X, _centre.Y)))
        {
            var turn = Math.Clamp((time - _spinAt) / 0.65, 0, 1);
            var sway = _moment.Kind == MomentKind.SetAside && Motion.IsEnabled ? Math.Sin(time * 3) * 0.08 * Math.Exp(-time) : 0;
            using (context.PushTransform(Matrix.CreateRotation(Math.Tau * Motion.Ease.Ease(turn) * (Motion.Deranged ? 4 : 1) + sway)))
            {
                context.DrawEllipse(Palette.Brush(badge, 0.25), null, default, MedalRadius + 9, MedalRadius + 9);
                context.DrawEllipse(Palette.Brush(badge), null, default, MedalRadius, MedalRadius);
                const double IconSize = 40;
                using (context.PushTransform(Matrix.CreateTranslation(-12, -12) * Matrix.CreateScale(IconSize / 24, IconSize / 24)))
                    context.DrawGeometry(Palette.Brush(Palette.Ink), null, Icon);
                context.DrawEllipse(null, new Pen(Palette.Brush(_moment.Accent), 4), default, MedalRadius - 4, MedalRadius - 4);
            }
            if (Words.Length > 0)
            {
                var words = new FormattedText(Words, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.Bold), TypeScale.Heading, Palette.Brush(Palette.Text));
                var top = MedalRadius + 18;
                context.DrawRectangle(Backing, null, new Rect(-words.Width / 2 - 12, top - 5, words.Width + 24, words.Height + 10), 12, 12);
                context.DrawText(words, new Point(-words.Width / 2, top));
            }
        }
    }

    private sealed record Piece(IBrush Brush, Size Size, Vector Velocity, double Angle, double Spin, double Phase);
}
