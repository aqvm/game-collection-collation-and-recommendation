using System.Linq.Expressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features;

/// <summary>Small pieces several pages share, so the same fact always looks the same.</summary>
internal static class Parts
{
    public static IBrush StateBrush(LifecycleState state) => Palette.Brush(Palette.For(state));

    /// <summary>A coloured dot and the state's name.</summary>
    public static StackPanel State<TSource>(Expression<Func<TSource, LifecycleState>> state, Expression<Func<TSource, string>> name, string textClass = "caption") => Ui.Row(Space.S - 2,
        Ui.Dot(Colors.Transparent).Bound(Border.BackgroundProperty, Bindings.Of(state, value => StateBrush(value))),
        Ui.Text(null, textClass).Bound(TextBlock.TextProperty, Bindings.Of(name)));

    public static StackPanel State(LifecycleState state, string? text = null, string textClass = "caption") => Ui.Row(Space.S - 2,
        Ui.Dot(Palette.For(state)),
        Ui.Text(text ?? Presentation.Name(state), textClass));

    /// <summary>Underlined text for a "link" button, so it can be seen to be pressable before it is pointed at.</summary>
    public static TextBlock LinkText(string text) => Ui.Text(text)
        .Also(block => block.TextDecorations = [new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = Palette.Brush(Palette.TextFaint) }]);

    /// <summary>An uppercase section label.</summary>
    public static TextBlock Overline(string text) => Ui.Text(text.ToUpperInvariant(), "overline");

    /// <summary>A titled section of a pane or page.</summary>
    public static StackPanel Section(string title, params Control?[] content) => Ui.Column(Space.M, [Overline(title), .. content]);

    /// <summary>The page title row shared by every page: a large title, a quiet summary, and tools on the right.</summary>
    public static Grid Header(string title, Control summary, params Control[] tools)
    {
        var heading = Ui.Column(2, Ui.Text(title, "display"), summary);
        var toolbar = Ui.Row(Space.S, tools);
        toolbar.VerticalAlignment = VerticalAlignment.Bottom;
        return Ui.Columns("*,Auto", heading, toolbar);
    }

    /// <summary>Lifecycle choices as chips; the current state is shown checked.</summary>
    public static ItemsControl LifecycleChips<TSource>(Expression<Func<TSource, IReadOnlyList<LifecycleOption>>> options) => new ItemsControl
    {
        ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = Space.S - 2, LineSpacing = Space.S - 2 }),
        ItemTemplate = Ui.Template<LifecycleOption>(option => new Avalonia.Controls.Primitives.ToggleButton
        {
            Content = Ui.Row(Space.S - 2, Ui.Dot(Palette.For(option.State), 7), Ui.Text(option.Name)),
            IsChecked = option.IsCurrent,
            Command = option.Choose,
        }.Styled("chip").Tip(option.Meaning).Labelled($"Mark as {option.Name}").Sparkling(Palette.For(option.State))),
    }.Bound(ItemsControl.ItemsSourceProperty, Bindings.Of(options));

    /// <summary>A score explanation: reason on the left, signed points on the right.</summary>
    public static ItemsControl ScoreLines<TSource>(Expression<Func<TSource, IReadOnlyList<ScoreLine>>> lines) => new ItemsControl
    {
        ItemTemplate = Ui.Template<ScoreLine>(line => Ui.Columns("*,Auto",
            Ui.Text(line.Reason, "caption", "wrap"),
            Ui.Text(line.Points, "caption", "strong", line.IsPositive ? "positive" : "danger").Also(text => text.Margin = new Thickness(Space.M, 0, 0, 0)))
            .Also(grid => grid.Margin = new Thickness(0, 3))),
    }.Bound(ItemsControl.ItemsSourceProperty, Bindings.Of(lines));

    /// <summary>A soft, centred message for empty states.</summary>
    public static StackPanel Empty(Geometry icon, Control message) => Ui.Column(Space.L,
        Icons.Glyph(icon, 40, Palette.Brush(Palette.TextFaint)).Also(glyph => glyph.HorizontalAlignment = HorizontalAlignment.Center),
        message.Also(text =>
        {
            text.MaxWidth = 420;
            text.HorizontalAlignment = HorizontalAlignment.Center;
            if (text is TextBlock block)
                block.TextAlignment = TextAlignment.Center;
        }))
        .Also(panel =>
        {
            panel.HorizontalAlignment = HorizontalAlignment.Center;
            panel.VerticalAlignment = VerticalAlignment.Center;
            panel.Margin = new Thickness(Space.XXL);
        });
}
