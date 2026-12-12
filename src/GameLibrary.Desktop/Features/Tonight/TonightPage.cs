using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Tonight;

/// <summary>Tonight's one game on the left with everything behind it; the mood that chose it on the right.</summary>
internal sealed class TonightPage : View<TonightViewModel>
{
    public TonightPage()
    {
        var header = Parts.Header("Tonight", Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Summary)));

        var pick = new ContentControl { ContentTemplate = Ui.Template<PickViewModel>(game => Game(game)) }
            .Bound(ContentControl.ContentProperty, B(vm => vm.Pick))
            .Named("TonightPick");

        var explanation = Ui.Text(null, "wrap").Named("TonightExplanation").Bound(TextBlock.TextProperty, B(vm => vm.Explanation));
        explanation.FontSize = TypeScale.Heading;

        var answers = new WrapPanel
        {
            ItemSpacing = Space.S,
            LineSpacing = Space.S,
            Children =
            {
                Ui.Button(Icons.Check, "I'll play this", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.AcceptCommand))
                    .Named("AcceptPick").VisibleWhen((TonightViewModel vm) => vm.CanAccept),
                Ui.Button(Icons.Close, "Not tonight", classes: ["subtle"]).Bound(Button.CommandProperty, B(vm => vm.RejectCommand))
                    .Named("RejectPick").Tip("Set it aside until tomorrow and see another"),
                Ui.Button(Icons.Library, "Open in library", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.ShowInLibraryCommand)),
                Ui.Button("Never suggest it", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.NeverCommand))
                    .Named("NeverPick").Tip("It stays in your library. You can allow it again in Settings."),
            },
        };
        var accepted = Ui.Row(Space.S, Icons.Glyph(Icons.Check, 16, Palette.Brush(Palette.Positive)), Ui.Text("This is tonight's game. Enjoy!", "strong"))
            .Named("AcceptedPick").VisibleWhen((TonightViewModel vm) => vm.IsAccepted);

        var reasons = Parts.Section("What counted", Parts.ScoreLines((TonightViewModel vm) => vm.Reasons));
        var scales = Parts.Section("How it plays",
            Ui.Text("If one of these is wrong, correct it and the answer follows.", "caption", "wrap"),
            new ContentControl
            {
                ContentTemplate = Ui.Template<PickViewModel>(game => new ItemsControl
                {
                    ItemsSource = game.Scales,
                    ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.L }),
                    ItemTemplate = Ui.Template<ScaleViewModel>(_ => new ScaleView()),
                }),
            }.Bound(ContentControl.ContentProperty, B(vm => vm.Pick)));

        var answer = Ui.Column(Space.XL, pick, explanation, accepted, answers, reasons, scales)
            .VisibleWhen((TonightViewModel vm) => vm.HasPick);
        answer.MaxWidth = 640;
        answer.HorizontalAlignment = HorizontalAlignment.Left;
        answer.Margin = new Thickness(Space.XXL, 0, Space.XXL, Space.XXL);

        var empty = Parts.Empty(Icons.Moon, Ui.Text(null, "muted", "wrap").Named("TonightEmpty").Bound(TextBlock.TextProperty, B(vm => vm.EmptyMessage)))
            .VisibleWhen((TonightViewModel vm) => vm.IsEmpty);

        var left = Ui.Table("*", "Auto,*",
            header.Also(grid => grid.Margin = new Thickness(Space.XXL, Space.XXL, Space.XXL, Space.L)).Cell(row: 0),
            new Panel { Children = { Ui.Scroll(answer), empty } }.Cell(row: 1));

        var side = new Border
        {
            Background = Palette.Brush(Palette.Surface),
            BorderBrush = Palette.Brush(Palette.Divider),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = Ui.Scroll(Mood()),
        };
        Content = Ui.Columns("*,340", left, side);
    }

    private static StackPanel Mood()
    {
        // Clear is always there, only disabled: if it appeared on the first touch, the sliders would move under the pointer.
        var help = Ui.Columns("*,Auto",
            Ui.Text("Move only what matters. Each end means the most like that among the games you own.", "caption", "wrap"),
            Ui.Button("Clear", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.ClearMoodCommand))
                .Named("ClearMood").Also(button => { button.VerticalAlignment = VerticalAlignment.Top; button.Margin = new Thickness(Space.S, 0, 0, 0); })
                .Bound(IsEnabledProperty, B(vm => vm.HasMood)));

        var sliders = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
            ItemTemplate = Ui.Template<MoodViewModel>(mood => MoodSlider(mood)),
        }.Named("Moods").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Moods));

        var past = Parts.Section("Earlier answers", new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
            ItemTemplate = Ui.Template<PastPick>(item => Ui.Column(0, Ui.Text(item.Title, "strong", "trim"), Ui.Text(item.Outcome, "caption", "wrap"))),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.PastPicks))).VisibleWhen((TonightViewModel vm) => vm.HasPastPicks);

        return Ui.Column(Space.L,
            Ui.Text("What are you in the mood for?", "title", "wrap"),
            help,
            sliders,
            past).Also(panel => panel.Margin = new Thickness(Space.XL, Space.XXL, Space.XL, Space.XL));
    }

    /// <summary>A slider that looks asleep until it is moved, with a way back to having no preference.</summary>
    private static StackPanel MoodSlider(MoodViewModel mood)
    {
        var slider = new Slider { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, Margin = new Thickness(0, -10) }
            .Named($"Mood{mood.Trait}").Labelled($"{mood.Name}: {mood.Low} to {mood.High}")
            .Bound(RangeBase.ValueProperty, Bindings.TwoWay((MoodViewModel vm) => vm.Value))
            .Bound(OpacityProperty, Bindings.Of((MoodViewModel vm) => vm.IsSet, set => set ? 1d : 0.45));

        var clear = Ui.IconButton(Icons.Close, $"No preference for {mood.Name.ToLowerInvariant()}", mood.ClearCommand, classes: "ghost")
            .VisibleWhen((MoodViewModel vm) => vm.IsSet);
        clear.HorizontalAlignment = HorizontalAlignment.Right;
        var asleep = Ui.Text("No preference", "caption", "faint").HiddenWhen((MoodViewModel vm) => vm.IsSet);
        asleep.VerticalAlignment = VerticalAlignment.Center;

        return Ui.Column(0,
            Ui.Columns("*,Auto",
                Ui.Text(mood.Name, "strong").Also(text => text.VerticalAlignment = VerticalAlignment.Center),
                new Panel { MinHeight = 32, Children = { asleep, clear } }),
            slider,
            Ui.Columns("*,Auto", Ui.Text(mood.Low, "caption"), Ui.Text(mood.High, "caption")));
    }

    private static Border Game(PickViewModel game)
    {
        var accent = game.Accent is { } argb ? Color.FromUInt32(argb) : Palette.Accent;
        var cover = new CoverView { Source = game.CoverPath, Title = game.Title, Accent = game.Accent, CornerRadius = Radius.Medium, MonogramSize = 56, Game = game.Id, BoxShadow = Shadows.Lifted };
        var card = new Border
        {
            CornerRadius = Radius.Large,
            BorderBrush = Palette.Brush(Palette.Divider),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(Space.XL),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(80, accent.R, accent.G, accent.B), 0),
                    new GradientStop(Palette.Surface, 0.8),
                },
            },
            Child = Ui.Column(Space.L,
                new AspectBox { Child = cover },
                Ui.Column(Space.XS,
                    Ui.Text(game.Title, "display", "wrap").Named("TonightTitle"),
                    Ui.Row(Space.M, Parts.State(game.State), Ui.Text(game.Facts, "caption"), Ui.Text(game.Where, "caption", "faint")))),
            Opacity = Motion.IsEnabled ? 0 : 1,
        }.Animate(() => [Motion.Double(OpacityProperty, Motion.Gentle)]);
        card.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => card.Opacity = 1, DispatcherPriority.Render);
        return card;
    }
}
