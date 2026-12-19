using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>
/// A cover card in the library grid. Cards are recycled by the grid, so every value is bound to the
/// card's data context rather than copied in at construction.
/// </summary>
internal sealed class GameCardView : Border
{
    private readonly Border _ring;
    // Only the face turns on the horizontal axle. The transparent outer card remains clickable edge-on.
    private readonly Border _sail = new() { CornerRadius = Radius.Large, Background = Palette.Brush(Palette.Surface), BoxShadow = Shadows.Card };
    private readonly Spring _pitch = new(new Feel(420, 36), precision: 0.12);
    private readonly SpringDriver _wind;
    private long _lastGust;

    internal double Pitch => _pitch.Value;

    internal void Gust(double speed)
    {
        if (!Motion.IsEnabled) return;
        var now = Environment.TickCount64;
        var direction = Math.Sign(speed);
        if (Math.Abs(speed) >= 3.25 && now - _lastGust > 125)
        {
            // Begin one more revolution only if the previous one is nearly complete.
            if (Math.Abs(_pitch.Target - _pitch.Value) < 105)
            {
                _pitch.Target += direction * 360;
                _pitch.Kick(direction * 1100);
                _lastGust = now;
            }
        }
        else if (_pitch.Target == 0)
        {
            // Give a wheel notch a visible kick. Repeated trackpad events sustain the lean
            // without stacking velocity, and the spring returns home as soon as input stops.
            var lean = direction * Math.Min(46, 38 * Math.Sqrt(Math.Abs(speed) * Motion.Energy));
            _pitch.Kick(Math.Clamp((lean - _pitch.Value) * 39 - _pitch.Velocity, -2100, 2100));
        }
        _wind.Wake();
    }

    internal void ResetWind()
    {
        _lastGust = 0;
        _pitch.Jump(0);
        _sail.RenderTransform = null;
    }
    private readonly Border _face = new() { IsHitTestVisible = false };

    // If a new game replaces a visible one, the old face stays on top until the deck closes.
    public void ShowPrevious(GameCardViewModel? old)
    {
        _face.Child = old is null ? null : Ui.Column(8,
            new AspectBox { Child = new CoverView { Title = old.Title, Source = old.CoverPath, Accent = old.Accent, CornerRadius = Radius.Large } },
            Ui.Text(old.Title, "strong", "trim").Also(text => text.Margin = new Thickness(Space.M, 0)));
        _face.Background = old is null ? null : Palette.Brush(Palette.Surface);
    }
    internal Border Check { get; } = Badge(Icons.Check, "Selected", HorizontalAlignment.Right)
        .Also(b => { b.VerticalAlignment = VerticalAlignment.Bottom; b.Background = Palette.Brush(Palette.Accent); b.IsHitTestVisible = false; })
        .VisibleWhen((GameCardViewModel card) => card.IsSelected);

    /// <summary>How the card moves, for the grid that deals and shuffles it.</summary>
    public Tilt Tilt { get; }

    public CoverView Cover { get; }

    public GameCardView()
    {
        Focusable = false;
        Cursor = new Cursor(StandardCursorType.Hand);
        CornerRadius = Radius.Large;
        Background = Brushes.Transparent;
        Child = _sail;
        _sail.BoxShadow = Shadows.Card;
        // Lifted and set down on a spring, so a card the pointer crosses quickly turns back mid-rise.
        _lifting = new SpringDriver(this, () => _sail.BoxShadow = Sprung.Between(Shadows.Card, Shadows.Lifted, _lift.Value), _lift);
        _wind = new SpringDriver(this, () =>
        {
            if (_pitch.IsSettled || !Motion.IsEnabled) ResetWind();
            else _sail.RenderTransform = new MatrixTransform(new Rotate3DTransform(_pitch.Value, 0, 0, 0, 0, 0, 540).Value);
        }, _pitch);
        DetachedFromVisualTree += (_, _) => ResetWind();
        Tilt = new Tilt(this, Radius.Large);

        Cover = new CoverView { CornerRadius = new CornerRadius(14, 14, 0, 0), MonogramSize = 28 }
            .Bound(CoverView.SourceProperty, Bindings.Of((GameCardViewModel card) => card.CoverPath))
            .Bound(CoverView.TitleProperty, Bindings.Of((GameCardViewModel card) => card.Title))
            .Bound(CoverView.AccentProperty, Bindings.Of((GameCardViewModel card) => card.Accent))
            .Bound(CoverView.GameProperty, Bindings.Of((GameCardViewModel card) => card.Id, id => (GameLibrary.Domain.GameId?)id));

        var pinned = Badge(Icons.Pin, "Pinned in the backlog", HorizontalAlignment.Left)
            .VisibleWhen((GameCardViewModel card) => card.IsPinned);
        var stamp = new Border
        {
            Background = Palette.Brush(Palette.Ink, 0.82),
            BorderBrush = Palette.Brush(Palette.For(Domain.LifecycleState.Done)),
            BorderThickness = new Thickness(2),
            Child = Ui.Row(4, Icons.Glyph(Icons.Trophy, 14, Palette.Brush(Palette.For(Domain.LifecycleState.Done))), Ui.Text("FINISHED", "caption", "strong")),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(7, 3),
            Margin = new Thickness(9),
            CornerRadius = Radius.Small,
            RenderTransform = new RotateTransform(-6),
            IsHitTestVisible = false,
        }.Bound(IsVisibleProperty, Bindings.Of((GameCardViewModel card) => card.State, state => state == Domain.LifecycleState.Done));
        var suggestion = Badge(Icons.Sparkle, "A status suggestion is waiting", HorizontalAlignment.Right)
            .VisibleWhen((GameCardViewModel card) => card.HasSuggestion);

        var missing = Badge(Icons.Plus, "Gameplay DLC you don't have", HorizontalAlignment.Left)
            .Named("MissingDlcBadge")
            .Also(badge => badge.VerticalAlignment = VerticalAlignment.Bottom)
            .VisibleWhen((GameCardViewModel card) => card.HasMissingDlc);

        var title = Ui.Text<GameCardViewModel>(card => card.Title, "strong", "trim").Also(text => text.FontSize = TypeScale.Body);
        var facts = Ui.Columns("Auto,*",
            Parts.State((GameCardViewModel card) => card.State, card => card.StateName),
            Ui.Text<GameCardViewModel>(card => card.Caption, "caption", "trim").Also(text =>
            {
                text.Foreground = Palette.Brush(Palette.TextFaint);
                text.Margin = new Thickness(Space.S, 0, 0, 0);
            }));

        _ring = new Border
        {
            CornerRadius = Radius.Large,
            BorderThickness = new Thickness(2),
            BorderBrush = Palette.Brush(Palette.Accent),
            IsHitTestVisible = false,
            Opacity = 0,
        };
        _ring.Bind(Sprung.OpacityGoalProperty, Bindings.Of((GameCardViewModel card) => card.IsSelected, selected => selected ? 1d : 0d));

        _sail.Child = new Panel
        {
            Children =
            {
                Ui.Table("*", "Auto,Auto",
                    new AspectBox { Child = new Panel { Children = { Cover, pinned, suggestion, missing, stamp, Check } } }.Cell(row: 0),
                    Ui.Column(4, title, facts).Also(stack => stack.Margin = new Thickness(Space.M, 10, Space.M, Space.M)).Cell(row: 1)),
                _face.Also(face => face.CornerRadius = Radius.Large),
                Tilt.Light,
                _ring,
            },
        };
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        ZIndex = 1;
        Lift(1);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        ZIndex = 0;
        Lift(0);
    }

    private readonly Spring _lift = new(Feel.Responsive, 0, 0.002);
    private readonly SpringDriver _lifting;

    /// <summary>How high the card is lifted: its shadow, for tests.</summary>
    internal double Lifted => _lift.Value;

    /// <summary>How clearly the selection ring shows, for tests.</summary>
    internal double Ringed => _ring.Opacity;

    private void Lift(double to)
    {
        _lift.Target = to;
        _lifting.Wake();
    }

    private static Border Badge(Geometry icon, string tip, HorizontalAlignment side) => new Border
    {
        Background = Palette.Brush(Palette.Ink, 0.72),
        CornerRadius = Radius.Pill,
        Padding = new Thickness(6),
        Margin = new Thickness(Space.S),
        HorizontalAlignment = side,
        VerticalAlignment = VerticalAlignment.Top,
        Child = Icons.Glyph(icon, 12, Palette.Brush(Palette.Text)),
    }.Tip(tip);
}
