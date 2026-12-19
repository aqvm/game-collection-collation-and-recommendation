using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

internal sealed partial class LibraryPage
{
    private readonly Border _glow = new() { IsHitTestVisible = false };
    private Timeline _shuffle = null!;
    private long _lastShuffle;
    private int _streak;
    internal int Streak => _streak;
    private long _lastScroll;
    private int _wave;
    private Dictionary<GameId, (Point Place, GameCardViewModel Game)> _gathered = [];

    private void InstallReactions()
    {
        _shuffle = new Timeline(_scroller);
        _glow.Background = _light;
        _light.GradientStops.Add(_stop);
        _light.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        _glowing = new SpringDriver(_glow, ShineGlow, _red, _green, _blue, _strength, _x, _y);
        _scroller.PointerMoved += (_, e) => FollowGrid(e.GetPosition(_grid));
        _scroller.PointerExited += (_, _) => FollowGrid(null);
        _scroller.ScrollChanged += (_, e) =>
        {
            if (!Motion.IsEnabled || _shuffle.IsPlaying || e.OffsetDelta.Y == 0) return;
            var now = Environment.TickCount64;
            var velocity = e.OffsetDelta.Y / Math.Clamp(now - _lastScroll, 12, 80);
            _lastScroll = now;
            Sound.Play(Math.Abs(velocity) >= 3.25 ? Cue.Spin : Cue.Wind);
            foreach (var (view, _, place) in Cards())
                view.Gust(velocity * (0.95 + 0.1 * Math.Abs(Math.Sin(place.X * 0.03))));
        };
    }

    private void Illuminate()
    {
        var detail = ViewModel?.Detail;
        var purgatory = ViewModel?.InPurgatory == true;
        var tint = purgatory ? Color.Parse("#FF582F") : detail?.Accent is { } argb ? Color.FromUInt32(argb) : CoverView.FromTitle(detail?.Title);
        var hsv = tint.ToHsv();
        var colour = HsvColor.ToRgb(hsv.H, Math.Max(0.4, hsv.S), 0.95);
        var strength = purgatory ? 0.21 : detail is null ? 0 : 0.10 + 0.065 * Motion.Energy;
        // Nothing lit yet: the first colour is taken as it is, and only its strength rises.
        if (_strength.Value == 0 && _strength.Target == 0)
        {
            _red.Jump(colour.R);
            _green.Jump(colour.G);
            _blue.Jump(colour.B);
        }
        (_red.Target, _green.Target, _blue.Target) = (colour.R, colour.G, colour.B);
        (_x.Target, _y.Target, _strength.Target) = (purgatory ? 0.27 : 0.68, purgatory ? 1 : 0.17, strength);
        _glowing!.Wake();
    }

    // The light behind the page drifts from one game's colour to the next on springs, in one brush that is kept.
    private readonly RadialGradientBrush _light = new()
    {
        RadiusX = new RelativeScalar(0.78, RelativeUnit.Relative),
        RadiusY = new RelativeScalar(0.92, RelativeUnit.Relative),
    };
    private readonly GradientStop _stop = new(Colors.Transparent, 0);
    private readonly Spring _red = new(Feel.Settling, 0, 0.5), _green = new(Feel.Settling, 0, 0.5), _blue = new(Feel.Settling, 0, 0.5);
    private readonly Spring _strength = new(Feel.Settling, 0, 0.001), _x = new(Feel.Settling, 0.68, 0.001), _y = new(Feel.Settling, 0.17, 0.001);
    private SpringDriver? _glowing;

    /// <summary>The light behind the page: its strength and where it is headed, for tests.</summary>
    internal (double Strength, double Goal) Glow => (_glow.Opacity, _strength.Target);

    private void ShineGlow()
    {
        static byte Channel(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
        _stop.Color = Color.FromRgb(Channel(_red.Value), Channel(_green.Value), Channel(_blue.Value));
        var at = new RelativePoint(_x.Value, _y.Value, RelativeUnit.Relative);
        (_light.Center, _light.GradientOrigin) = (at, at);
        _glow.Opacity = Math.Max(0, _strength.Value);
    }

    private void FollowGrid(Point? point)
    {
        if (!Motion.IsEnabled || _shuffle.IsPlaying) return;
        foreach (var (view, _, _) in Cards())
        {
            Vector delta = view.Bounds.Center - (point ?? default);
            var inside = point.HasValue && view.Bounds.Contains(point.Value);
            var proximity = point is null || inside ? 0 : Math.Clamp(1.4 - delta.Length / _cardSize.Width, 0, 1);
            view.Tilt.Approach(delta, proximity);
        }
    }

    private void Ripple(GameCardView source)
    {
        Sound.Play(Cue.Pick);
        if (!Motion.IsEnabled) return;
        foreach (var (view, id, _) in Cards())
        {
            if (view == source) continue;
            Vector delta = view.Bounds.Center - source.Bounds.Center;
            var force = Math.Min(1, 210 / Math.Max(1, delta.Length));
            DispatcherTimer.RunOnce(() =>
            {
                if (view.DataContext is GameCardViewModel game && game.Id == id)
                {
                    view.Tilt.Knock(force * Motion.Energy);
                    view.Tilt.Rock(Math.Sign(delta.X) * 3 * force);
                }
            }, TimeSpan.FromMilliseconds(delta.Length * 0.23));
        }
    }

    private void Wave()
    {
        if (!Motion.IsEnabled) return;
        Sound.Play(Cue.Wave);
        var generation = ++_wave;
        var index = 0;
        foreach (var (view, id, _) in Cards().OrderBy(c => c.Place.Y).ThenBy(c => c.Place.X))
        {
            if (view.DataContext is not GameCardViewModel { IsSelected: true }) continue;
            DispatcherTimer.RunOnce(() =>
            {
                if (generation != _wave || view.DataContext is not GameCardViewModel { IsSelected: true } game || game.Id != id) return;
                Touch.For(view.Check)?.Knock(2);
                SparkLayer.At(view.Check, new Point(12, 12), Impact.Firm, Palette.AccentHover);
            }, TimeSpan.FromMilliseconds(Math.Min(440, index++ * 34)));
        }
    }

    private void Gather()
    {
        _dealing = true;
        Sound.Play(Cue.Deal);
        var now = Environment.TickCount64;
        _streak = now - _lastShuffle < 2400 ? Math.Min(5, _streak + 1) : 0;
        _lastShuffle = now;
        _gathered = Motion.IsEnabled
            ? Cards().ToDictionary(c => c.Game, c => (c.Place + c.View.Tilt.Away, (GameCardViewModel)c.View.DataContext!))
            : [];
        _scroller.Offset = default;
    }

    private void Riffle()
    {
        var cards = Cards().OrderBy(c => c.Place.Y).ThenBy(c => c.Place.X).ToArray();
        if (cards.Length == 0) return;
        var deck = new Point(_scroller.Viewport.Width / 2 - _grid.Margin.Left, _scroller.Viewport.Height * 0.44);
        var start = _gathered;
        var spare = new Queue<(Point Place, GameCardViewModel Game)>(start.Where(pair => !cards.Any(c => c.Game == pair.Key)).Select(pair => pair.Value));
        _gathered = [];
        var power = Motion.Energy + _streak * 0.22;
        // Every extra press kicks the deck apart immediately. Shorter deals keep up with rapid clicks.
        var duration = (720 + (Motion.Energy - 1) * 280) / (1 + 0.15 * _streak);
        var chain = _streak > 0;
        if (chain)
        {
            Sound.Play(Cue.Tick, Math.Min(10, _streak * 2));
            SparkLayer.At(_scroller, deck + new Vector(_grid.Margin.Left, 0), Impact.Grand, Palette.AccentHover);
        }
        var launch = new Vector[cards.Length];
        var landed = new bool[cards.Length];
        for (var i = 0; i < cards.Length; i++)
        {
            var (view, id, place) = cards[i];
            view.ResetWind();
            view.Tilt.Still();
            if (start.TryGetValue(id, out var old))
                launch[i] = old.Place - place;
            else if (spare.TryDequeue(out var other))
            {
                launch[i] = other.Place - place;
                view.ShowPrevious(other.Game);
            }
        }

        var exchanged = false;
        static double Ease(double t) => t * t * (3 - 2 * t);
        _shuffle.Play(TimeSpan.FromMilliseconds(duration), elapsed =>
        {
            var t = elapsed.TotalMilliseconds / duration;
            if (!exchanged && t >= 0.31)
            {
                foreach (var card in cards) card.View.ShowPrevious(null);
                exchanged = true;
            }
            for (var i = 0; i < cards.Length; i++)
            {
                var (view, id, place) = cards[i];
                if (view.DataContext is not GameCardViewModel game || game.Id != id || landed[i]) continue;
                var order = i / (double)cards.Length;
                var side = i % 2 == 0 ? 1 : -1;
                var phase = i * 2.4;
                var gather = Ease(Math.Min(1, t / (chain ? 0.22 : 0.32)));
                var cut = Math.Clamp((t - 0.29 - order * 0.05) / 0.29, 0, 1);
                var fan = Math.Sin(Math.PI * cut);
                var deal = Math.Clamp((t - 0.56 - order * 0.18) / 0.26, 0, 1);
                var left = 1 - Ease(deal);
                var offset = deck - new Rect(place, view.Bounds.Size).Center;
                offset += new Vector(side * 74 * power * fan + 8 * Math.Sin(phase), 14 * order - 48 * Math.Sin(cut * Math.Tau) * side);
                var whirl = Math.Sin(Math.PI * t);
                if (Motion.Wild || _streak > 1)
                {
                    var orbit = phase + t * Math.Tau * (Motion.Deranged ? 3 : 1);
                    offset += new Vector(Math.Cos(orbit), Math.Sin(orbit)) * (power * 54 * fan);
                }
                var shift = (launch[i] * (1 - gather) + offset * gather) * left;
                var kick = chain ? (1 - gather) * (1 + Math.Sin(Math.Min(1, t * 5) * Math.PI)) : 0;
                var bearing = phase + _streak * 1.7 + t * 12;
                if (kick > 0 && _scroller.Viewport is { Width: > 100, Height: > 100 })
                {
                    var radius = (26 + _streak * 12) * kick;
                    shift += new Vector(Math.Cos(bearing), Math.Sin(bearing)) * radius;
                    shift = new Vector(Math.Clamp(shift.X, -place.X - 50, _scroller.Viewport.Width - place.X - 90),
                        Math.Clamp(shift.Y, -place.Y - 45, _scroller.Viewport.Height - place.Y - 50));
                }
                var angle = side * kick * (0.2 + _streak * 0.11) + (Math.Sin(phase) * 0.09 + side * fan * 0.21) * power * gather * left;
                if (Motion.Deranged) angle += side * Math.Tau * (2 + Math.Min(1, _streak)) * Ease(Math.Min(1, t / (0.82 + 0.18 * order)));
                view.Tilt.Pose(shift - new Vector(0, power * (4 + 6 * whirl) * left), angle, 1 - 0.41 * gather * left + 0.19 * whirl);
                if (deal < 1) continue;
                landed[i] = true;
                view.Tilt.Still();
                view.Tilt.Knock(power);
                SparkLayer.At(view, new Point(view.Bounds.Width / 2, view.Bounds.Height), Motion.Wild ? Impact.Firm : Impact.Soft, Palette.AccentHover);
                Sound.Play(Cue.Land);
            }
        }, () =>
        {
            foreach (var (view, id, _) in cards)
                if (view.DataContext is GameCardViewModel game && game.Id == id)
                {
                    view.ShowPrevious(null);
                    view.Tilt.Still();
                }
        });
    }
}
