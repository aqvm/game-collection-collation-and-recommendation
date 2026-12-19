using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Tags;

/// <summary>What tags mean: the list on the left, and the chosen tag on the right with a preview of any change.</summary>
internal sealed class TagsPage : View<TagsViewModel>
{
    private readonly RetuneLayer _retune = new RetuneLayer().Named("Retune");
    private TagsViewModel? _watched;

    public TagsPage()
    {
        var back = Ui.Button(string.Empty, classes: ["subtle"]).Named("TagsBack")
            .Bound(ContentControl.ContentProperty, B(vm => vm.BackLabel))
            .Bound(Button.CommandProperty, B(vm => vm.BackCommand))
            .VisibleWhen((TagsViewModel vm) => vm.HasBack);
        var header = Parts.Header("What tags mean", Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Summary)), back);

        var suggestions = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
            ItemTemplate = Ui.Template<TagSuggestionRow>(row => new Border
            {
                Child = Ui.Columns("Auto,*,Auto",
                    Icons.Glyph(Icons.Info, 15, Palette.Brush(Palette.Accent)).Also(icon => icon.Margin = new Thickness(0, 0, Space.M, 0)),
                    Ui.Text(row.Text, "body", "wrap").Also(text => text.VerticalAlignment = VerticalAlignment.Center),
                    Ui.Button("Take a look", row.Open, classes: ["subtle", "small"])
                        .Also(button => { button.Margin = new Thickness(Space.M, 0, 0, 0); button.VerticalAlignment = VerticalAlignment.Center; })),
            }.Styled("well").Also(well => well.Padding = new Thickness(Space.L, Space.M))),
        }.Named("TagSuggestions").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Suggestions))
         .VisibleWhen((TagsViewModel vm) => vm.HasSuggestions);

        var editor = new ContentControl
        {
            Margin = new Thickness(Space.L, 0, Space.XXL, Space.XXL),
            MaxWidth = 860,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ContentTemplate = Ui.Template<TagEditorViewModel>(_ => new TagEditorView()),
        }.Bound(ContentControl.ContentProperty, B(vm => vm.Editor));

        var page = Ui.Table("360,*", "Auto,Auto,*",
            header.Also(grid => grid.Margin = new Thickness(Space.XXL, Space.XXL, Space.XXL, Space.L)).Cell(columnSpan: 2),
            suggestions.Also(list => list.Margin = new Thickness(Space.XXL, 0, Space.XXL, Space.L)).Cell(row: 1, columnSpan: 2),
            List().Cell(row: 2),
            Ui.Scroll(editor).VisibleWhen((TagsViewModel vm) => vm.HasEditor).Cell(row: 2, column: 1));
        Content = new Panel { Children = { page, _retune } };

        // Saving starts the moment where the button was pressed.
        AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { Name: "SaveTag" or "ResetTag" } button && button.TranslatePoint(button.Bounds.WithX(0).WithY(0).Center, _retune) is { } at)
                _retune.Arm(at);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_watched is not null)
        {
            _watched.Retuned -= _retune.Play;
            _watched.Left -= _retune.Stop;
        }
        _watched = ViewModel;
        if (_watched is not null)
        {
            _watched.Retuned += _retune.Play;
            _watched.Left += _retune.Stop;
        }
    }

    private static DockPanel List()
    {
        var search = new TextBox
        {
            PlaceholderText = "Search every tag",
            InnerLeftContent = Icons.Glyph(Icons.Search, 14, Palette.Brush(Palette.TextFaint)).Also(icon => icon.Margin = new Thickness(10, 0, 0, 0)),
        }.Named("TagSearch").Labelled("Search every tag").Bound(TextBox.TextProperty, Bindings.TwoWay((TagsViewModel vm) => vm.Search))
         .Bound(Tactile.Typing.FindsNothingProperty, Bindings.Of((TagsViewModel vm) => vm.IsEmpty));

        var filters = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = Space.S - 2, LineSpacing = Space.S - 2 }),
            ItemTemplate = Ui.Template<TagFilterViewModel>(filter => Chip(filter.ChooseCommand, () => filter.IsChosen)
                .Tip(filter.Meaning).Named($"TagFilter{filter.Filter}")
                .Bound(ContentControl.ContentProperty, Bindings.Of((TagFilterViewModel vm) => vm.Label))
                .Bound(ToggleButton.IsCheckedProperty, Bindings.Of((TagFilterViewModel vm) => vm.IsChosen))),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Filters));

        var list = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = Ui.Template<TagRow>(Row),
            Padding = new Thickness(Space.XXL - 12, 0, 0, Space.XL),
        }.Named("TagList").Labelled("Tags")
         .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Rows))
         .Bound(SelectingItemsControl.SelectedItemProperty, Bindings.TwoWay((TagsViewModel vm) => vm.Selected));
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(PaddingProperty, new Thickness(12, Space.S)),
                new Setter(CornerRadiusProperty, Radius.Medium),
                new Setter(MarginProperty, new Thickness(0, 1)),
            },
        });
        // Quieter than the default, so the small text on the selected row stays readable.
        list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Class(":selected").Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Palette.Brush(Palette.Overlay)) },
        });

        var empty = Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.EmptyMessage))
            .Also(text => text.Margin = new Thickness(Space.XXL, Space.L, 0, 0))
            .VisibleWhen((TagsViewModel vm) => vm.IsEmpty);

        return new DockPanel
        {
            Children =
            {
                Ui.Column(Space.M, search, filters).Also(tools => tools.Margin = new Thickness(Space.XXL, 0, 0, Space.M)).Dock(Avalonia.Controls.Dock.Top),
                new Panel { Children = { list, empty } },
            },
        };
    }

    private static Grid Row(TagRow row) => Ui.Columns("*,Auto",
        Ui.Column(0,
            Ui.Row(Space.S,
                Ui.Text(row.Name, "strong"),
                row.IsPersonal ? Ui.Text("Yours", "caption").Also(text => text.Foreground = Palette.Brush(Palette.AccentHover)) : null),
            Ui.Text(row.Meaning, "caption", "trim")),
        Ui.Text(row.Games, "caption", "faint").Also(text => { text.Margin = new Thickness(Space.M, 1, 0, 0); text.VerticalAlignment = VerticalAlignment.Top; }));

    /// <summary>A chip that shows what its view model says is chosen: pressing the chosen one again leaves it chosen.</summary>
    internal static ToggleButton Chip(ICommand choose, Func<bool> isChosen)
    {
        var chip = new ToggleButton { Command = choose }.Styled("chip");
        chip.IsCheckedChanged += (_, _) => Dispatcher.UIThread.Post(() => chip.SetCurrentValue(ToggleButton.IsCheckedProperty, isChosen()));
        return chip;
    }
}

/// <summary>One tag: games that carry it, what it means on each scale, and what saving a change would do.</summary>
internal sealed class TagEditorView : View<TagEditorViewModel>
{
    public TagEditorView()
    {
        var heading = Ui.Columns("*,Auto",
            Ui.Column(2,
                Ui.Text(null, "title").Named("TagName").Bound(TextBlock.TextProperty, B(vm => vm.Name)),
                Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Carried))),
            Ui.Button(Icons.Undo, "Use the app's meaning", classes: ["ghost", "small"]).Named("ResetTag")
                .Tip("Forget your own meaning for this tag")
                .Bound(Button.CommandProperty, B(vm => vm.ResetCommand))
                .Also(button => button.VerticalAlignment = VerticalAlignment.Top)
                .VisibleWhen((TagEditorViewModel vm) => vm.IsPersonal));

        var examples = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new UniformGrid { Rows = 1, Columns = 4, ColumnSpacing = Space.M }),
            ItemTemplate = Ui.Template<TagExample>(Example),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Examples));

        var scales = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.L }),
            ItemTemplate = Ui.Template<TagScaleViewModel>(Scale),
        }.Named("TagScales").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Scales));

        var moves = new ItemsControl
        {
            ItemTemplate = Ui.Template<TagMoveLine>(move => Ui.Columns("*,Auto",
                Ui.Text(move.Title, "caption", "trim"),
                Ui.Text(move.Change, "caption", move.ChangesSide ? "strong" : "faint").Also(text => text.Margin = new Thickness(Space.M, 0, 0, 0)))
                .Also(grid => grid.Margin = new Thickness(0, 2))),
        }.Named("TagMoves").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Moves))
         .VisibleWhen((TagEditorViewModel vm) => vm.IsChanged);

        var actions = Ui.Row(Space.S,
            Ui.Button("Save", classes: ["primary"]).Named("SaveTag").Bound(Button.CommandProperty, B(vm => vm.SaveCommand)),
            Ui.Button("Cancel", classes: ["ghost"]).Named("CancelTag").Bound(Button.CommandProperty, B(vm => vm.CancelCommand)))
            .VisibleWhen((TagEditorViewModel vm) => vm.IsChanged);

        var preview = new Border
        {
            Child = Ui.Column(Space.M,
                Ui.Text(null, "body", "wrap").Named("TagPreview").Bound(TextBlock.TextProperty, B(vm => vm.Preview)),
                moves,
                actions),
        }.Styled("well");

        Content = Ui.Card(Ui.Column(Space.XL, heading, examples, scales, preview));
    }

    private static Button Example(TagExample game)
    {
        var cover = new Border
        {
            CornerRadius = Radius.Small,
            ClipToBounds = true,
            Child = new AspectBox { Child = new CoverView { Source = game.CoverPath, Title = game.Title, Accent = game.Accent, MonogramSize = 18, Game = game.Id } },
        };
        return Ui.Button(Ui.Column(Space.XS, cover, Ui.Text(game.Title, "caption", "trim")), game.Open, classes: ["ghost"])
            .Named("OpenGame").Tip($"Show {game.Title} in your library").Labelled(game.Title)
            .Also(button =>
            {
                button.Padding = new Thickness(0);
                button.HorizontalAlignment = HorizontalAlignment.Stretch;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalAlignment = VerticalAlignment.Top;
            });
    }

    private static StackPanel Scale(TagScaleViewModel scale)
    {
        var choices = new UniformGrid { Rows = 1, ColumnSpacing = Space.S - 2 };
        foreach (var choice in scale.Choices)
        {
            var chip = TagsPage.Chip(choice.ChooseCommand, () => choice.IsChosen).Named($"Tag{scale.Trait}{choice.Lean}").Labelled(choice.Label).Tip(choice.Label);
            chip.DataContext = choice;
            chip.Content = choice.Name;
            chip.HorizontalAlignment = HorizontalAlignment.Stretch;
            chip.HorizontalContentAlignment = HorizontalAlignment.Center;
            choices.Children.Add(chip.Bound(ToggleButton.IsCheckedProperty, Bindings.Of((TagChoiceViewModel vm) => vm.IsChosen)));
        }

        return Ui.Column(Space.S - 2,
            Ui.Columns("*,Auto,*",
                Ui.Text(scale.Low, "strong"),
                Ui.Text(null, "caption")
                    .Bound(TextBlock.TextProperty, Bindings.Of((TagScaleViewModel vm) => vm.Origin))
                    .Bound(TextBlock.ForegroundProperty, Bindings.Of((TagScaleViewModel vm) => vm.IsYours, yours => Palette.Brush(yours ? Palette.AccentHover : Palette.TextFaint))),
                Ui.Text(scale.High, "strong").Also(text => text.HorizontalAlignment = HorizontalAlignment.Right)),
            choices);
    }
}
