using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Transformation;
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
    private static readonly ITransform Rest = TransformOperations.Parse("translateY(0px)");
    private static readonly ITransform Lifted = TransformOperations.Parse("translateY(-3px)");

    private readonly Border _ring;

    public GameCardView()
    {
        Focusable = false;
        Cursor = new Cursor(StandardCursorType.Hand);
        CornerRadius = Radius.Large;
        Background = Palette.Brush(Palette.Surface);
        BoxShadow = Shadows.Card;
        RenderTransform = Rest;
        this.Animate(() => [Motion.Transform(Motion.Quick), Motion.Shadow(BoxShadowProperty, Motion.Quick)]);

        var cover = new CoverView { CornerRadius = new CornerRadius(14, 14, 0, 0), MonogramSize = 28 }
            .Bound(CoverView.SourceProperty, Bindings.Of((GameCardViewModel card) => card.CoverPath))
            .Bound(CoverView.TitleProperty, Bindings.Of((GameCardViewModel card) => card.Title))
            .Bound(CoverView.AccentProperty, Bindings.Of((GameCardViewModel card) => card.Accent))
            .Bound(CoverView.GameProperty, Bindings.Of((GameCardViewModel card) => card.Id, id => (GameLibrary.Domain.GameId?)id));

        var pinned = Badge(Icons.Pin, "Pinned in the backlog", HorizontalAlignment.Left)
            .VisibleWhen((GameCardViewModel card) => card.IsPinned);
        var suggestion = Badge(Icons.Sparkle, "A status suggestion is waiting", HorizontalAlignment.Right)
            .VisibleWhen((GameCardViewModel card) => card.HasSuggestion);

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
        }.Animate(() => [Motion.Double(OpacityProperty, Motion.Quick)]);
        _ring.Bind(OpacityProperty, Bindings.Of((GameCardViewModel card) => card.IsSelected, selected => selected ? 1d : 0d));

        Child = new Panel
        {
            Children =
            {
                Ui.Table("*", "Auto,Auto",
                    new AspectBox { Child = new Panel { Children = { cover, pinned, suggestion } } }.Cell(row: 0),
                    Ui.Column(4, title, facts).Also(stack => stack.Margin = new Thickness(Space.M, 10, Space.M, Space.M)).Cell(row: 1)),
                _ring,
            },
        };
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        RenderTransform = Lifted;
        BoxShadow = Shadows.Lifted;
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        RenderTransform = Rest;
        BoxShadow = Shadows.Card;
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
