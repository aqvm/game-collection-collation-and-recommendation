using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Identity;

/// <summary>Possible duplicates side by side, each with its evidence and the four honest answers.</summary>
internal sealed class DuplicatesPage : View<DuplicatesViewModel>
{
    public DuplicatesPage()
    {
        var header = Parts.Header("Duplicates", Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Summary)));

        var intro = Ui.Text(
            "The same game can arrive twice: on two platforms, or as an edition with a longer name. Keep one title and its copies are combined; the other title is remembered, and the merge can be undone below.",
            "caption", "wrap").Also(text => { text.MaxWidth = 720; text.HorizontalAlignment = HorizontalAlignment.Left; });

        var candidates = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.M }),
            ItemTemplate = Ui.Template<CandidateViewModel>(candidate => Candidate(candidate)),
        }.Named("Candidates").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Candidates));

        var empty = Ui.Card(Ui.Row(Space.M,
            Icons.Glyph(Icons.Check, 20, Palette.Brush(Palette.Positive)),
            Ui.Column(2,
                Ui.Text("Nothing to review", "heading"),
                Ui.Text("Every game in your library looks distinct. New possibilities appear here after a sync or import.", "caption", "wrap"))))
            .VisibleWhen((DuplicatesViewModel vm) => vm.IsEmpty);

        var history = Parts.Section("Decisions",
            Ui.Card(new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = 0 }),
                ItemTemplate = Ui.Template<DecisionViewModel>(decision => Decision(decision)),
            }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.History))).Also(card => card.Padding = new Thickness(Space.L, Space.S)))
            .VisibleWhen((DuplicatesViewModel vm) => vm.HasHistory);

        var body = Ui.Column(Space.L, header, intro, empty, candidates, history.Also(section => section.Margin = new Thickness(0, Space.L, 0, 0)));
        body.Margin = new Thickness(Space.XXL);
        body.MaxWidth = 1100;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        Content = Ui.Scroll(body);
    }

    private static Border Candidate(CandidateViewModel candidate)
    {
        var confidence = candidate.Confidence switch
        {
            MatchConfidence.High => Palette.Positive,
            MatchConfidence.Medium => Palette.Warning,
            _ => Palette.TextFaint,
        };

        var top = Ui.Row(Space.M,
            new Border { Background = Palette.Brush(confidence, 0.16), Child = Ui.Text(candidate.ConfidenceLabel, "caption", "strong").Also(text => text.Foreground = Palette.Brush(confidence)) }.Styled("pill"),
            Ui.Text(candidate.Reason, "caption", "wrap"));

        var pair = Ui.Columns("*,Auto,*",
            Side(candidate.First),
            Icons.Glyph(Icons.Duplicates, 18, Palette.Brush(Palette.TextFaint)).Also(icon => { icon.Margin = new Thickness(Space.L, 0); icon.VerticalAlignment = VerticalAlignment.Center; }),
            Side(candidate.Second));

        var actions = new WrapPanel
        {
            ItemSpacing = Space.S,
            LineSpacing = Space.S,
            Children =
            {
                Ui.Button(Icons.Merge, candidate.MergeIntoFirstLabel, candidate.MergeIntoFirstCommand, classes: ["subtle", "small"]).Named("KeepFirst").Tip($"Same game: combine both under “{candidate.First.Title}”"),
                Ui.Button(Icons.Merge, candidate.MergeIntoSecondLabel, candidate.MergeIntoSecondCommand, classes: ["subtle", "small"]).Named("KeepSecond").Tip($"Same game: combine both under “{candidate.Second.Title}”")
                    .Also(button => button.IsVisible = !candidate.SameTitle),
                Ui.Button(Icons.Close, "Different games", candidate.KeepSeparateCommand, classes: ["ghost", "small"]).Tip("Never suggest this pair again"),
                Ui.Button(Icons.Link, "Related…", candidate.RelateCommand, classes: ["ghost", "small"]).Tip("Different games that belong together, such as a remaster"),
            },
        };

        return Ui.Card(Ui.Column(Space.L, top, pair, actions)).Also(card => card.Padding = new Thickness(Space.XL, Space.L));
    }

    private static Grid Side(CandidateSide side) => Ui.Columns("140,*",
        new Border { CornerRadius = Radius.Small, ClipToBounds = true, Child = new AspectBox { Child = new CoverView { Source = side.CoverPath, Title = side.Title, Accent = side.Accent, MonogramSize = 18, Game = side.Id } } },
        Ui.Column(3,
            Ui.Text(side.Title, "strong", "wrap"),
            Ui.Text(side.Platforms, "caption"),
            Ui.Text(side.Facts, "caption", "faint"),
            Parts.State(side.State, side.StateName)).Also(stack => { stack.Margin = new Thickness(Space.M, 0, 0, 0); stack.VerticalAlignment = VerticalAlignment.Center; }));

    private static Grid Decision(DecisionViewModel decision)
    {
        var row = Ui.Columns("110,*,Auto,Auto",
            Ui.Text(decision.Kind, "caption", "strong").Also(text => text.VerticalAlignment = VerticalAlignment.Center),
            Ui.Text(decision.Description, decision.IsReverted ? "faint" : "body", "wrap").Also(text =>
            {
                text.VerticalAlignment = VerticalAlignment.Center;
                if (decision.IsReverted)
                    text.TextDecorations = TextDecorations.Strikethrough;
            }),
            Ui.Text(decision.IsReverted ? decision.Status : decision.When, "caption", "faint").Also(text => { text.VerticalAlignment = VerticalAlignment.Center; text.Margin = new Thickness(Space.M, 0); }),
            decision.CanUndo ? Ui.Button(Icons.Undo, "Undo", decision.UndoCommand, classes: ["ghost", "small"]) : new Panel());
        row.Margin = new Thickness(0, Space.S);
        return row;
    }
}
