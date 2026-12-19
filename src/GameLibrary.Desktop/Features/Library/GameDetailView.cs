using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>
/// The selected game: its cover and facts, then each decision in the order a person makes them: what
/// state it is in, where it sits in the backlog, which copies it has, and how it relates to other games.
/// </summary>
internal sealed class GameDetailView : View<GameDetailViewModel>
{
    /// <summary>Faster than this is leafing through games, where every arrival would hide what the person is looking for.</summary>
    private const int Leafing = 260;

    private readonly Panel _surface;
    private readonly Tilt _tilt;
    private readonly StackPanel _body;
    private readonly ScrollViewer _scroll;
    private readonly Entrance _entrance;
    private Domain.GameId? _shown;
    private long _shownAt;

    public GameDetailView()
    {
        var glow = new Border { Height = 260, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false }
            .Bound(Border.BackgroundProperty, B(vm => vm.Accent, Glow));

        _entrance = new Entrance(this);
        Cover = new CoverView { CornerRadius = Radius.Medium, MonogramSize = 40, BoxShadow = Shadows.Lifted }
            .Bound(CoverView.SourceProperty, B(vm => vm.CoverPath))
            .Bound(CoverView.TitleProperty, B(vm => vm.Title))
            .Bound(CoverView.AccentProperty, B(vm => vm.Accent))
            .Named("DetailCover");
        _surface = new Panel { Children = { Cover } };
        _tilt = new Tilt(_surface, Radius.Medium);
        _surface.Children.Add(_tilt.Light);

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

        var scales = Parts.Section("How it plays",
            Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.ResearchStatus)),
            new SteadyList(() => new ScaleView()) { Spacing = Space.L }
                .Bound(SteadyList.ItemsSourceProperty, B(vm => vm.Scales)).Named("Scales"),
            new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = Space.M }),
                ItemTemplate = Ui.Template<EvidenceSourceViewModel>(SourceLink),
            }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Sources)).VisibleWhen((GameDetailViewModel vm) => vm.HasSources));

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
                    new Button { Content = Ui.Text(item.Description, "wrap"), Command = item.Open, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(Space.S, 4) }.Styled("ghost").Named("RelatedGame"),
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

        _body = Ui.Column(Space.XL,
            new AspectBox { Child = _surface },
            identity,
            suggestion,
            status,
            backlog,
            scales,
            DlcSection.Build(),
            copies,
            related,
            purgatory);
        _body.Margin = new Thickness(Space.XL, Space.XL, Space.XL, Space.XXL);
        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        Content = new Panel
        {
            Children =
            {
                glow,
                _scroll,
            },
        };
    }

    public CoverView Cover { get; }

    /// <summary>What to hide while the cover is still on its way here.</summary>
    public Control CoverSurface => _surface;

    /// <summary>The cover has arrived: it thumps into place.</summary>
    public void Land()
    {
        Sound.Play(Cue.Land);
        _tilt.Knock(1.5);
        var accent = ViewModel?.Accent is { } argb ? Color.FromUInt32(argb) : Palette.AccentHover;
        SparkLayer.From(_surface, new Rect(_surface.Bounds.Size), Impact.Grand, Palette.Lighter(accent));
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        // The same game is shown afresh after every change to it. Only another game arrives.
        if (ViewModel is not { } vm || vm.Id == _shown)
            return;
        var now = Environment.TickCount64;
        var isLeafing = now - _shownAt < Leafing;
        (_shown, _shownAt) = (vm.Id, now);
        _scroll.Offset = default;
        if (isLeafing)
        {
            _entrance.Finish();
            return;
        }
        if (this.IsAttachedToVisualTree())
            Arrive();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Arrive();
    }

    private void Arrive()
    {
        _tilt.Knock();
        _entrance.Play(_body.Children.Skip(1), new Vector(46, 0), delay: 0.05);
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

    /// <summary>A source's name and when it was checked; a link to the source's own page when it has one.</summary>
    private static Control SourceLink(EvidenceSourceViewModel source)
    {
        var label = Ui.Text($"{source.Name}, {source.Retrieved}", "caption", "faint");
        if (source.Reference is not { } uri)
            return label;
        var button = new Button { Content = label, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left }
            .Styled("ghost").Tip(uri.ToString()).Labelled($"Open {source.Name}");
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(button) is { } top)
                await top.Launcher.LaunchUriAsync(uri);
        };
        return button;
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

/// <summary>
/// One scale: its two poles with the game's place between them, how sure that place is and why. Editing
/// swaps the reasons for a slider, because a correction is a judgement the person makes, not a fact to type.
/// </summary>
internal sealed class ScaleView : View<ScaleViewModel>
{
    public ScaleView()
    {
        // Everything about the scale stays together on the left. Anything at the right of this line would look
        // like the scale's far end.
        var about = Ui.Row(Space.S,
            Ui.Text(null, "overline").Bound(TextBlock.TextProperty, B(vm => vm.Name, name => name?.ToUpperInvariant())),
            Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, B(vm => vm.Certainty)),
            Ui.Button(Parts.LinkText("Correct"), classes: ["link"]).Bound(Button.CommandProperty, B(vm => vm.EditCommand))
                .Labelled("Correct").Tip("Move this game along the scale yourself").Named("CorrectScale")
                .VisibleWhen((ScaleViewModel vm) => vm.IsReading));

        var bar = new ScaleBar()
            .Bound(ScaleBar.KeyProperty, B(vm => vm.Key))
            .Bound(ScaleBar.ValueProperty, B(vm => vm.Position))
            .Bound(ScaleBar.IsGuessProperty, B(vm => vm.IsGuess))
            .Bound(ScaleBar.IsCorrectedProperty, B(vm => vm.IsCorrected))
            .VisibleWhen((ScaleViewModel vm) => vm.IsReading);

        var slider = new Slider { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10 }
            .Bound(RangeBase.ValueProperty, Bindings.TwoWay((ScaleViewModel vm) => vm.Draft))
            .Named("ScaleSlider")
            .VisibleWhen((ScaleViewModel vm) => vm.IsEditing);

        var poles = Ui.Columns("*,*",
            Pole().Bound(TextBlock.TextProperty, B(vm => vm.Low)).Bound(TextBlock.ForegroundProperty, B(vm => vm.LeansLow, PoleBrush)),
            Pole().Bound(TextBlock.TextProperty, B(vm => vm.High)).Bound(TextBlock.ForegroundProperty, B(vm => vm.LeansHigh, PoleBrush))
                .Also(text => text.HorizontalAlignment = HorizontalAlignment.Right).Cell(column: 1));

        var reasons = new SteadyList(ReasonRow)
            .Bound(SteadyList.ItemsSourceProperty, B(vm => vm.Reasons))
            .VisibleWhen((ScaleViewModel vm) => vm.ShowsReasons);

        var editing = Ui.Row(Space.XS,
            Ui.Button("Save", classes: ["primary", "small"]).Bound(Button.CommandProperty, B(vm => vm.SaveCommand)).Named("SaveScale"),
            Ui.Button("Cancel", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.CancelCommand)),
            Ui.Button("Use researched value", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.ResetCommand))
                .VisibleWhen((ScaleViewModel vm) => vm.IsCorrected).Named("ResetScale"))
            .VisibleWhen((ScaleViewModel vm) => vm.IsEditing);

        Content = Ui.Column(Space.XS, about, poles, bar, slider, reasons, editing);
    }

    /// <summary>One reason for a place on the scale: a tag opens its meaning, anything else is plain words. Bound, so it is kept.</summary>
    private static StackPanel ReasonRow()
    {
        var link = new TextBlock().Also(text => text.TextDecorations = [new TextDecoration { Location = TextDecorationLocation.Underline, Stroke = Palette.Brush(Palette.TextFaint) }])
            .Bound(TextBlock.TextProperty, Bindings.Of((ScaleReason reason) => reason.Description));
        return Ui.Row(Space.XS,
            new Button { Content = link }.Styled("link")
                .Bound(Button.CommandProperty, Bindings.Of((ScaleReason reason) => reason.OpenTag))
                .Bound(Avalonia.Automation.AutomationProperties.NameProperty, Bindings.Of((ScaleReason reason) => reason.Description))
                .Tip("See what this tag means, and change it")
                .Bound(IsVisibleProperty, Bindings.Of((ScaleReason reason) => reason.OpenTag, open => open is not null)),
            Ui.Text(null, "caption").Bound(TextBlock.TextProperty, Bindings.Of((ScaleReason reason) => reason.Description))
                .Bound(IsVisibleProperty, Bindings.Of((ScaleReason reason) => reason.OpenTag, open => open is null)),
            Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, Bindings.Of((ScaleReason reason) => reason.Toward, toward => $"· {toward}")));
    }

    private static TextBlock Pole() => Ui.Text(null, "strong");

    /// <summary>The end a game leans toward is bright, so the answer can be read without studying the bar.</summary>
    private static IImmutableSolidColorBrush PoleBrush(bool leans) => Palette.Brush(leans ? Palette.Text : Palette.TextFaint);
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
        var entrance = new Entrance(this);
        AttachedToVisualTree += (_, _) => entrance.Play(body.Children, new Vector(46, 0));
    }
}
