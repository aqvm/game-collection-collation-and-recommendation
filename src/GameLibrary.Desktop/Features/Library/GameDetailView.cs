using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>
/// The selected game: its cover and facts, then each decision in the order a person makes them: what
/// state it is in, where it sits in the backlog, which copies it has, and how it relates to other games.
/// </summary>
internal sealed class GameDetailView : View<GameDetailViewModel>
{
    public GameDetailView()
    {
        var glow = new Border { Height = 260, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false }
            .Bound(Border.BackgroundProperty, B(vm => vm.Accent, Glow));

        var cover = new CoverView { CornerRadius = Radius.Medium, MonogramSize = 40, BoxShadow = Shadows.Lifted }
            .Bound(CoverView.SourceProperty, B(vm => vm.CoverPath))
            .Bound(CoverView.TitleProperty, B(vm => vm.Title))
            .Bound(CoverView.AccentProperty, B(vm => vm.Accent));

        var identity = Ui.Column(Space.S,
            Ui.Text(null, "title", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Title)).Named("DetailTitle"),
            Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Facts)),
            Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, B(vm => vm.Added)));

        var suggestion = new Border
        {
            Background = Palette.Brush(Palette.AccentSoft),
            BorderBrush = Palette.Brush(Palette.Accent, 0.5),
            BorderThickness = new Thickness(1),
            CornerRadius = Radius.Medium,
            Padding = new Thickness(Space.L, Space.M),
            Child = Ui.Columns("Auto,*,Auto",
                Icons.Glyph(Icons.Sparkle, 18, Palette.Brush(Palette.AccentHover)).Also(icon => { icon.VerticalAlignment = VerticalAlignment.Top; icon.Margin = new Thickness(0, 2, Space.M, 0); }),
                Ui.Column(2,
                    Ui.Text(null, "strong").Bound(TextBlock.TextProperty, B(vm => vm.Suggestion)),
                    Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.SuggestionReason))),
                Ui.Button("Accept", classes: ["primary", "small"]).Bound(Button.CommandProperty, B(vm => vm.AcceptSuggestionCommand))
                    .Also(button => { button.VerticalAlignment = VerticalAlignment.Center; button.Margin = new Thickness(Space.M, 0, 0, 0); })),
        }.Named("SuggestionBanner").VisibleWhen((GameDetailViewModel vm) => vm.HasSuggestion);

        var status = Parts.Section("Status",
            Ui.Column(2,
                Parts.State((GameDetailViewModel vm) => vm.State, vm => vm.StateName, "heading"),
                Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, B(vm => vm.StateSource))),
            Parts.LifecycleChips((GameDetailViewModel vm) => vm.Lifecycle));

        var backlog = Parts.Section("Backlog",
            Ui.Column(2,
                Ui.Text(null, "heading").Bound(TextBlock.TextProperty, B(vm => vm.BacklogStatus)),
                Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.BacklogDetail))),
            new Border { Child = Parts.ScoreLines((GameDetailViewModel vm) => vm.Score) }.Styled("well").Also(well => well.Padding = new Thickness(Space.M, Space.S))
                .VisibleWhen((GameDetailViewModel vm) => vm.HasScore),
            new WrapPanel
            {
                ItemSpacing = Space.S,
                LineSpacing = Space.S,
                Children =
                {
                    Ui.Button(Icons.Pin, "Pin to top", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.PinCommand)).VisibleWhen((GameDetailViewModel vm) => vm.CanPin),
                    Ui.Button(Icons.Pin, "Unpin", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.UnpinCommand)).VisibleWhen((GameDetailViewModel vm) => vm.IsPinned),
                    Ui.Button(Icons.Close, "Remove", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.RemoveFromBacklogCommand)).VisibleWhen((GameDetailViewModel vm) => vm.CanRemoveFromBacklog)
                        .Tip("Take it out of the backlog. It stays in your library."),
                    Ui.Button(Icons.Undo, "Restore to backlog", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.RestoreToBacklogCommand)).VisibleWhen((GameDetailViewModel vm) => vm.CanRestoreToBacklog),
                    Ui.Button(Icons.Backlog, "Show in backlog", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.ShowInBacklogCommand)).HiddenWhen((GameDetailViewModel vm) => vm.IsExcluded),
                },
            });

        var copies = Ui.Column(Space.M,
            Parts.Overline("Copies").Bound(TextBlock.TextProperty, B(vm => vm.CopiesHeading, heading => heading?.ToUpperInvariant())),
            new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
                ItemTemplate = Ui.Template<CopyViewModel>(copy => CopyCard(copy)),
            }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Copies)));

        var related = Parts.Section("Related games",
            new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = 2 }),
                ItemTemplate = Ui.Template<RelatedGameViewModel>(item => Ui.Columns("*,Auto,Auto",
                    new Button { Content = Ui.Text(item.Description, "wrap"), Command = item.Open, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(Space.S, 4) }.Styled("ghost"),
                    Ui.IconButton(Icons.Close, "Remove this relationship", item.Remove, classes: "ghost"))),
            }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Related)).VisibleWhen((GameDetailViewModel vm) => vm.HasRelated),
            Ui.Row(Space.S,
                Ui.Button(Icons.Link, "Relate…", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.RelateCommand))
                    .Tip("Record that this game is an edition, remaster, or replacement of another"),
                Ui.Button(Icons.Merge, "Merge into…", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.MergeIntoCommand))
                    .Tip("This is the same game as another: combine their copies")));

        var purgatory = Ui.Column(Space.S,
            Ui.Divider(),
            Ui.Button(Icons.Archive, "Send to purgatory", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.SendToPurgatoryCommand))
                .Tip("Set it aside: out of the library and backlog, but never deleted")
                .HiddenWhen((GameDetailViewModel vm) => vm.IsExcluded),
            Ui.Button(Icons.Undo, "Restore from purgatory", classes: ["primary", "small"]).Bound(Button.CommandProperty, B(vm => vm.RestoreFromPurgatoryCommand))
                .VisibleWhen((GameDetailViewModel vm) => vm.IsExcluded));

        var body = Ui.Column(Space.XL,
            new AspectBox { Child = cover },
            identity,
            suggestion,
            status,
            backlog,
            copies,
            related,
            purgatory);
        body.Margin = new Thickness(Space.XL, Space.XL, Space.XL, Space.XXL);

        Content = new Panel
        {
            Children =
            {
                glow,
                new ScrollViewer { Content = body, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled },
            },
        };
    }

    /// <summary>A soft wash of the cover's colour at the top of the pane.</summary>
    private static IBrush Glow(uint? accent)
    {
        var color = accent is { } argb ? Color.FromUInt32(argb) : Palette.Accent;
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0.5, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0.5, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(70, color.R, color.G, color.B), 0),
                new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1),
            },
        };
    }

    private static Border CopyCard(CopyViewModel copy)
    {
        var heading = Ui.Columns("*,Auto",
            Ui.Column(0,
                Ui.Text(copy.Platform, "strong"),
                Ui.Text(copy.Origin, "caption", "faint")),
            copy.IsPreferred
                ? new Border { Background = Palette.Brush(Palette.AccentSoft), Child = Ui.Text("Preferred", "caption").Also(text => text.Foreground = Palette.Brush(Palette.AccentHover)) }
                    .Styled("pill").Tip(copy.PreferredReason ?? string.Empty).Also(pill => pill.VerticalAlignment = VerticalAlignment.Top)
                : new Panel());

        var facts = Ui.Text(copy.Facts, "caption");

        Control? achievements = copy.HasAchievements
            ? Ui.Column(4,
                Ui.Text(copy.Achievements, "caption"),
                new ProgressBar { Minimum = 0, Maximum = 100, Value = copy.AchievementPercent }
                    .Also(bar => bar.Foreground = Palette.Brush(copy.AchievementPercent >= 100 ? Palette.For(Domain.LifecycleState.Done) : Palette.Accent)))
            : null;

        Control? missing = copy.IsMissing
            ? Ui.Row(Space.S, Icons.Glyph(Icons.Warning, 13, Palette.Brush(Palette.Warning)), Ui.Text(copy.Missing, "caption", "wrap"))
            : null;

        Control? note = copy.HasNote
            ? new Border { BorderBrush = Palette.Brush(Palette.Hairline), BorderThickness = new Thickness(2, 0, 0, 0), Padding = new Thickness(Space.S, 0, 0, 0), Child = Ui.Text(copy.Note, "caption", "wrap") }
            : null;

        var actions = Ui.Row(Space.XS,
            Ui.Button(copy.HasNote ? "Edit note" : "Add note", copy.EditNote, classes: ["ghost", "small"]),
            copy.CanSplit ? Ui.Button(Icons.Split, "Split off", copy.Split, classes: ["ghost", "small"]).Tip("This copy is really a different game") : null);
        actions.Margin = new Thickness(-8, 0, 0, -4);

        return new Border { Child = Ui.Column(Space.S, heading, facts, achievements, missing, note, actions) }
            .Styled("well")
            .Also(well => well.Padding = new Thickness(Space.L, Space.M));
    }
}

/// <summary>The pane when several games are selected: decisions applied to all of them at once.</summary>
internal sealed class BulkActionsView : View<BulkActionsViewModel>
{
    public BulkActionsView()
    {
        var body = Ui.Column(Space.XL,
            Ui.Column(Space.XS,
                Ui.Text(null, "title").Bound(TextBlock.TextProperty, B(vm => vm.Heading)),
                Ui.Text("Changes apply to every selected game, and each can be undone.", "caption", "wrap")),
            Parts.Section("Mark all as", Parts.LifecycleChips((BulkActionsViewModel vm) => vm.Lifecycle)),
            Parts.Section("Backlog",
                Ui.Row(Space.S,
                    Ui.Button(Icons.Pin, "Pin all", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.PinCommand)),
                    Ui.Button(Icons.Close, "Remove all", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.RemoveFromBacklogCommand)),
                    Ui.Button(Icons.Undo, "Restore all", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.RestoreToBacklogCommand))))
                .VisibleWhen((BulkActionsViewModel vm) => vm.InLibrary),
            Parts.Section("Purgatory",
                Ui.Button(Icons.Archive, "Send all to purgatory", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.SendToPurgatoryCommand))
                    .VisibleWhen((BulkActionsViewModel vm) => vm.InLibrary),
                Ui.Button(Icons.Undo, "Restore all from purgatory", classes: ["primary", "small"]).Bound(Button.CommandProperty, B(vm => vm.RestoreFromPurgatoryCommand))
                    .VisibleWhen((BulkActionsViewModel vm) => vm.InPurgatory)),
            Ui.Button("Clear selection", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.ClearSelectionCommand)));
        body.Margin = new Thickness(Space.XL);
        Content = new ScrollViewer { Content = body };
    }
}
