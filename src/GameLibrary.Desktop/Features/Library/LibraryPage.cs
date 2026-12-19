using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>The library page: header and filters, the cover grid, and the selection's detail pane.</summary>
internal sealed partial class LibraryPage : View<LibraryViewModel>
{
    private const double CardWidth = 228;
    private const double CardText = 64;
    private const double CoverRatio = 460d / 215d;
    private const double Gap = 18;

    private readonly UniformGridLayout _layout;
    private Size _cardSize = new(CardWidth, CardWidth / CoverRatio + CardText);
    private int _columns = 1;

    /// <summary>Where each card on screen was drawn before the list changed, so it can glide from there.</summary>
    private Dictionary<GameId, Point> _before = [];
    private bool _dealing;

    private readonly ItemsRepeater _grid;
    private readonly ScrollViewer _scroller;
    private readonly TextBox _search;
    private readonly Border _pane;

    public LibraryPage()
    {
        _search = new TextBox
        {
            Width = 300,
            PlaceholderText = "Search your library",
            InnerLeftContent = Icons.Glyph(Icons.Search, 14, Palette.Brush(Palette.TextFaint)).Also(icon => icon.Margin = new Thickness(10, 0, 0, 0)),
            InnerRightContent = Ui.Text("Ctrl+F", "caption", "faint").Also(text => { text.Margin = new Thickness(0, 0, 10, 0); text.VerticalAlignment = VerticalAlignment.Center; }),
        }.Named("LibrarySearch").Labelled("Search your library").Bound(TextBox.TextProperty, B(vm => vm.Search, Avalonia.Data.BindingMode.TwoWay))
         .Bound(Tactile.Typing.FindsNothingProperty, B(vm => vm.IsEmpty));

        var sort = new ComboBox { ItemsSource = SortOption.All, MinWidth = 170 }
            .Labelled("Sort by")
            .Tip("Sort by")
            .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Sort, Avalonia.Data.BindingMode.TwoWay));

        var shuffle = Ui.IconButton(Icons.Shuffle, "Shuffle the library", classes: "subtle").Named("Shuffle")
            .Bound(Button.CommandProperty, B(vm => vm.ShuffleCommand));


        var header = Parts.Header("Library", Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Summary)), _search, sort, shuffle);

        var scope = Ui.Row(2,
            ScopeButton("Library", LibraryScope.Library, B(vm => vm.InPurgatory, purgatory => !purgatory)),
            ScopeButton("Purgatory", LibraryScope.Purgatory, B(vm => vm.InPurgatory))
                .Also(button => button.Bound(ContentControl.ContentProperty, B(vm => vm.PurgatoryCount, count => count > 0 ? $"Purgatory · {count}" : "Purgatory"))));
        var segmented = new Border { Background = Palette.Brush(Palette.Surface), CornerRadius = Radius.Pill, Padding = new Thickness(3), Child = scope };

        var chips = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }),
            ItemTemplate = Ui.Template<StateFilterViewModel>(filter => new ToggleButton
            {
                Content = Ui.Row(6,
                    filter.State is { } state ? Ui.Dot(Palette.For(state), 7) : filter.Label == "Missing DLC" ? Icons.Glyph(Icons.Plus, 10) : null,
                    Ui.Text(filter.Label),
                    Ui.Text(null, "faint").Bound(TextBlock.TextProperty, Bindings.Of((StateFilterViewModel f) => f.Count, count => count.ToString(System.Globalization.CultureInfo.CurrentCulture))).HopsWith(TextBlock.TextProperty)),
                Command = filter.ChooseCommand,
            }.Styled("chip").Sparkling(filter.State is { } own ? Palette.For(own) : Palette.AccentHover)
             .Bound(ToggleButton.IsCheckedProperty, Bindings.Of((StateFilterViewModel f) => f.IsSelected))
             .Bound(IsVisibleProperty, Bindings.Of((StateFilterViewModel f) => f.Count, count => count > 0 || filter.Label == "All" || filter.IsSelected))),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Chips));

        var filters = Ui.Columns("Auto,*",
            segmented.Also(border => border.VerticalAlignment = VerticalAlignment.Top),
            chips.Also(control => control.Margin = new Thickness(Space.L, 0, 0, 0)));

        _layout = new UniformGridLayout
        {
            MinItemWidth = _cardSize.Width,
            MinItemHeight = _cardSize.Height,
            MinColumnSpacing = Gap,
            MinRowSpacing = Gap,
            ItemsStretch = UniformGridLayoutItemsStretch.None,
        };
        _grid = new ItemsRepeater
        {
            Layout = _layout,
            ItemTemplate = new FuncDataTemplate<GameCardViewModel>((_, _) => new GameCardView(), supportsRecycling: true),
            Margin = new Thickness(Space.XXL, Space.M + Space.XS, Space.XXL - 8, Space.XL),
            ClipToBounds = false,
        }.Bound(ItemsRepeater.ItemsSourceProperty, B(vm => vm.Items));
        _grid.ContextRequested += OnContextRequested;
        _grid.ElementPrepared += (_, e) => (e.Element.Width, e.Element.Height) = (_cardSize.Width, _cardSize.Height);
        // A card leaving the screen is given to another game, which must not inherit its journey.
        _grid.ElementClearing += (_, e) =>
        {
            if (e.Element is not GameCardView card) return;
            card.ShowPrevious(null);
            card.ResetWind();
            card.Tilt.Still();
        };
        _grid.PropertyChanged += (_, e) =>
        {
            if (e.Property == ItemsRepeater.ItemsSourceProperty)
                Rearrange();
        };
        _grid.SizeChanged += (_, e) => FitCards(e.NewSize.Width);

        _scroller = new ScrollViewer
        {
            Content = _grid,
            Focusable = true,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            // The grid's own margin, not padding here, makes the room around it: what scrolls is cut off at the padding,
            // and a card at the edge rises and leans past its place.
            Margin = new Thickness(0, -Space.M, 0, 0),
        }.Named("LibraryGrid").Labelled("Games");
        // On the way down, because a scroller answers the arrow keys itself before anyone listening to it hears of them.
        _scroller.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        // Listening on the scroller (with a hit-testable background) lets a click between or below cards close the pane.
        _scroller.Background = Brushes.Transparent;
        _scroller.AddHandler(PointerPressedEvent, OnGridPressed, handledEventsToo: true);

        var empty = Parts.Empty(Icons.Library, Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.EmptyMessage)))
            .VisibleWhen((LibraryViewModel vm) => vm.IsEmpty);

        var main = Ui.Table("*", "Auto,Auto,*",
            header.Also(grid => grid.Margin = new Thickness(Space.XXL, Space.XXL, Space.XXL, Space.L)).Cell(row: 0),
            filters.Also(grid => grid.Margin = new Thickness(Space.XXL, 0, Space.XXL, Space.L)).Cell(row: 1),
            new Panel { Children = { _scroller, empty } }.Cell(row: 2));

        var close = Ui.IconButton(Icons.Close, "Close (Esc)", classes: "pane-close")
            .Bound(Button.CommandProperty, B(vm => vm.ClearSelectionCommand))
            .VisibleWhen((LibraryViewModel vm) => vm.HasPane)
            .Named("ClosePane");
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(0, Space.M, Space.M, 0);

        _pane = new Border
        {
            Width = 420,
            Background = Palette.Brush(Palette.Surface),
            BorderBrush = Palette.Brush(Palette.Divider),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = new Panel
            {
                Children =
                {
                    new ContentControl
                    {
                        DataTemplates =
                        {
                            new FuncDataTemplate<GameDetailViewModel>((_, _) => new GameDetailView(), supportsRecycling: true),
                            new FuncDataTemplate<BulkActionsViewModel>((_, _) => new BulkActionsView()),
                        },
                    }.Bound(ContentControl.ContentProperty, B(vm => vm.Pane)),
                    Overview().HiddenWhen((LibraryViewModel vm) => vm.HasPane),
                    close,
                },
            },
        }.Named("DetailPane");

        Content = new Panel { Children = { _glow, Ui.Columns("*,Auto", main, _pane) } };
        InstallReactions();
    }

    /// <summary>
    /// What the pane shows while nothing is selected. The pane never collapses: if it did, the grid would gain
    /// width, change its column count, and every card would jump to a new place each time a selection changed.
    /// </summary>
    private static ScrollViewer Overview()
    {
        var states = new ItemsControl
        {
            ItemTemplate = Ui.Template<StateFilterViewModel>(filter => new Button
            {
                Command = filter.ChooseCommand,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(Space.M, Space.S),
                Content = Ui.Columns("*,Auto",
                    Parts.State(filter.State!.Value, filter.Label, "body"),
                    Ui.Text(null, "body", "muted").Bound(TextBlock.TextProperty, Bindings.Of((StateFilterViewModel f) => f.Count, count => count.ToString("N0", System.Globalization.CultureInfo.CurrentCulture)))),
            }.Styled("ghost").Tip($"Show only {filter.Label.ToLowerInvariant()} games")),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.StateBreakdown));

        return new ScrollViewer
        {
            Content = Ui.Column(Space.XL,
                Ui.Column(Space.XS,
                    Ui.Text("Your library", "title"),
                    Ui.Text(null, "caption", "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Summary))),
                Parts.Section("By status", states),
                Parts.Section("How games play",
                    Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Readiness)).Named("Readiness"),
                    Ui.Text("Each game is placed on six scales, such as thinking or vibing, from Steam's player tags, Wikidata's genres and, if you connect it, IGDB. Research runs in the background after each launch, a little at a time.", "caption", "faint", "wrap"),
                    new ProgressBar { Minimum = 0, Maximum = 100 }
                        .Bound(ProgressBar.ValueProperty, B(vm => vm.ResearchProgress, progress => progress ?? 0))
                        .Bound(ProgressBar.IsIndeterminateProperty, B(vm => vm.ResearchProgress, progress => progress is null))
                        .VisibleWhen((LibraryViewModel vm) => vm.IsResearching),
                    Ui.Text(null, "caption", "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.ResearchStatus)).Named("ResearchStatus"),
                    Ui.Button(Icons.Sparkle, "Research now", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.ResearchNowCommand))
                        .Tip("Ask the research sources about games not yet described").Named("ResearchNow")
                        .Also(button => button.HorizontalAlignment = HorizontalAlignment.Left)),
                Parts.Section("DLC",
                    Ui.Text("Steam's store is asked about one game at a time, and again after a month. Which DLC you own is yours to tick.", "caption", "faint", "wrap"),
                    new ProgressBar { Minimum = 0, Maximum = 100 }
                        .Bound(ProgressBar.ValueProperty, B(vm => vm.DlcProgress, progress => progress ?? 0))
                        .VisibleWhen((LibraryViewModel vm) => vm.IsCheckingDlc),
                    Ui.Text(null, "caption", "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.DlcStatus)).Named("DlcRefreshStatus"),
                    Ui.Button(Icons.Sync, "Check all for DLC", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.CheckAllDlcCommand))
                        .Named("CheckAllDlc").VisibleWhen((LibraryViewModel vm) => !vm.IsCheckingDlc)
                        .Also(button => button.HorizontalAlignment = HorizontalAlignment.Left),
                    Ui.Button(Icons.Pause, "Stop checking", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.StopDlcCommand))
                        .Named("StopDlc").VisibleWhen((LibraryViewModel vm) => vm.IsCheckingDlc)
                        .Also(button => button.HorizontalAlignment = HorizontalAlignment.Left)),
                Ui.Text("Select a game to see its copies, status and place in the backlog. Ctrl-click or Shift-click to select several.", "caption", "faint", "wrap"))
                .Also(column => column.Margin = new Thickness(Space.XL, Space.XXL, Space.XL, Space.XL)),
        }.Named("LibraryOverview");
    }

    private static ToggleButton ScopeButton(string label, LibraryScope scope, Avalonia.Data.BindingBase isChecked) => new ToggleButton
    {
        Content = label,
        CommandParameter = scope,
        Padding = new Thickness(14, 5),
        CornerRadius = Radius.Pill,
        BorderThickness = new Thickness(0),
        FontSize = TypeScale.Caption,
    }.Styled("nav").Bound(ToggleButton.IsCheckedProperty, isChecked).Bound(Button.CommandProperty, B(vm => vm.ShowScopeCommand));

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top)
            top.KeyDown += OnWindowKeyDown;
        if (ViewModel is { } vm)
        {
            vm.PropertyChanged += OnViewModelChanged;
            vm.PropertyChanging += OnViewModelChanging;
            _watched = vm;
            vm.Shuffling += Gather;
        }
        Illuminate();
        Post(Rearrange);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top)
            top.KeyDown -= OnWindowKeyDown;
        if (_watched is { } vm)
        {
            vm.Shuffling -= Gather;
            vm.PropertyChanged -= OnViewModelChanged;
            vm.PropertyChanging -= OnViewModelChanging;
        }
        _watched = null;
        _shuffle.Stop();
    }

    private void OnViewModelChanging(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryViewModel.Items))
            _before = Cards().ToDictionary(card => card.Game, card => card.Place + card.View.Tilt.Away);
    }

    /// <summary>The cards on screen, and where each belongs there. Cards kept for reuse are not on screen.</summary>
    private IEnumerable<(GameCardView View, GameId Game, Point Place)> Cards()
    {
        foreach (var child in _grid.Children)
        {
            if (child is not GameCardView { DataContext: GameCardViewModel game } view || _grid.GetElementIndex(view) < 0)
                continue;
            var place = view.Bounds.Position - (_scroller?.Offset ?? default);
            if (place.Y > -view.Bounds.Height && place.Y < _scroller?.Viewport.Height + view.Bounds.Height)
                yield return (view, game.Id, place);
        }
    }

    /// <summary>The list changed: cards still on screen glide to their new places, and new ones are dealt in.</summary>
    private void Rearrange()
    {
        var (before, dealing) = (_before, _dealing);
        (_before, _dealing) = ([], false);
        if (!Motion.IsEnabled || !this.IsAttachedToVisualTree() || _scroller is null)
            return;
        if (_shuffle.IsPlaying)
        {
            _shuffle.Stop();
            foreach (var card in Cards())
            {
                card.View.ShowPrevious(null);
                card.View.Tilt.Still();
            }
        }
        _scroller.UpdateLayout();
        if (dealing)
        {
            Riffle();
            return;
        }
        var dealt = 0;
        foreach (var (view, game, place) in Cards().OrderBy(card => card.Place.Y).ThenBy(card => card.Place.X).ToList())
        {
            if (!before.TryGetValue(game, out var was))
                view.Tilt.Deal(TimeSpan.FromMilliseconds(Math.Min(18 * dealt++, 400)), new Vector(0, 40));
            else if ((Vector)(was - place) is { Length: > 0.5 } away)
                view.Tilt.GlideFrom(away);
        }
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LibraryViewModel.Detail) or nameof(LibraryViewModel.InPurgatory)) Illuminate();
        if (e.PropertyName == nameof(LibraryViewModel.Bulk) && ViewModel?.HasBulk == true) Wave();
        if (e.PropertyName == nameof(LibraryViewModel.FocusIndex) && ViewModel is { FocusIndex: >= 0 } vm)
            Post(() => BringIntoView(vm.FocusIndex));
    }

    private LibraryViewModel? _watched;

    private static void Post(Action action) => Avalonia.Threading.Dispatcher.UIThread.Post(action, Avalonia.Threading.DispatcherPriority.Background);

    /// <summary>Ctrl+F searches, Ctrl+A selects everything shown, Escape clears the selection.</summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (!IsEffectivelyVisible || ViewModel is not { } vm)
            return;
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            _search.Focus();
            _search.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _search.IsFocused && vm.Search.Length > 0)
        {
            vm.Search = string.Empty;
            e.Handled = true;
        }
        else if (e.Key == Key.Down && _search.IsFocused && vm.Items.Count > 0)
        {
            _scroller.Focus();
            BringIntoView(vm.Move(0, extend: false));
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && vm.HasPane && e.Source is not TextBox)
        {
            // Wherever focus is on the page (the pane's own buttons included), Escape closes the pane.
            vm.ClearSelection();
            _scroller.Focus();
            e.Handled = true;
        }
    }

    private void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewModel is not { } vm)
            return;
        var columns = Columns();
        var extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        int? delta = e.Key switch
        {
            Key.Left => -1,
            Key.Right => 1,
            Key.Up => -columns,
            Key.Down => columns,
            Key.Home => -vm.Items.Count,
            Key.End => vm.Items.Count,
            _ => null,
        };
        if (delta is { } move)
        {
            Sound.Play(Cue.Pick);
            BringIntoView(vm.Move(move, extend));
            e.Handled = true;
        }
        else if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            vm.SelectAll();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && vm.Selected.Count > 0)
        {
            vm.ClearSelection();
            e.Handled = true;
        }
    }

    private int Columns() => _columns;

    /// <summary>
    /// Sizes cards so whole columns exactly fill the width, keeping each cover at its true proportions.
    /// The grid measures items against the full width, so cards are given an explicit size instead.
    /// </summary>
    private void FitCards(double width)
    {
        if (width <= 0)
            return;
        _columns = Math.Max(1, (int)((width + Gap) / (CardWidth + Gap)));
        var cardWidth = Math.Floor((width - Gap * (_columns - 1)) / _columns);
        var size = new Size(cardWidth, Math.Round(cardWidth / CoverRatio + CardText));
        if (size == _cardSize)
            return;
        _cardSize = size;
        (_layout.MinItemWidth, _layout.MinItemHeight) = (size.Width, size.Height);
        foreach (var card in _grid.Children)
            (card.Width, card.Height) = (size.Width, size.Height);
    }

    private void BringIntoView(int index)
    {
        if (index >= 0 && _grid.GetOrCreateElement(index) is { } element)
            element.BringIntoView();
    }

    private void OnGridPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ViewModel is not { } vm || (e.Source as Visual)?.GetSelfAndVisualAncestors().OfType<ScrollBar>().Any() == true)
            return;
        var point = e.GetCurrentPoint(this);
        if (CardAt(e.Source) is not { } card)
        {
            // A click on empty space, as on a desktop, clears the selection and with it the pane.
            if (point.Properties.IsLeftButtonPressed && !e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
                vm.ClearSelection();
            _scroller.Focus();
            return;
        }
        if (point.Properties.IsRightButtonPressed && card.IsSelected)
            return;
        var gesture = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? SelectionGesture.Extend
            : e.KeyModifiers.HasFlag(KeyModifiers.Control) ? SelectionGesture.Toggle
            : SelectionGesture.Replace;
        var shown = vm.Detail?.Id;
        vm.Select(card, gesture);
        _scroller.Focus();
        if (!point.Properties.IsLeftButtonPressed || (e.Source as Visual)?.FindAncestorOfType<GameCardView>(includeSelf: true) is not { } view)
            return;
        Ripple(view);
        SparkLayer.At(view, e.GetPosition(view), Impact.Firm, card.Accent is { } argb ? Palette.Lighter(Color.FromUInt32(argb)) : Palette.AccentHover);
        if (vm.Detail is { } detail && detail.Id != shown)
            FlyToPane(view);
    }

    /// <summary>The clicked cover itself travels to the pane, so it is plain where the pane's game came from.</summary>
    private void FlyToPane(GameCardView card)
    {
        _pane.UpdateLayout();
        if (_pane.GetVisualDescendants().OfType<GameDetailView>().FirstOrDefault(view => view.IsEffectivelyVisible) is { } detail)
            FlightLayer.Fly(card.Cover, detail.Cover, detail.CoverSurface, detail.Land);
    }

    private static GameCardViewModel? CardAt(object? source)
        => (source as Visual)?.GetSelfAndVisualAncestors().OfType<GameCardView>().FirstOrDefault()?.DataContext as GameCardViewModel;

    /// <summary>A right-click menu offering the same decisions as the pane, for the card or the whole selection.</summary>
    private void OnContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        if (ViewModel is not { } vm || CardAt(e.Source) is null)
            return;
        var menu = Actions(vm);
        menu.Open(e.Source as Control ?? this);
        e.Handled = true;
    }

    internal static ContextMenu Actions(LibraryViewModel vm)
    {
        var menu = new ContextMenu();
        if (vm.Detail is { } detail)
        {
            menu.Items.Add(LifecycleMenu(detail.Lifecycle));
            menu.Items.Add(new Separator());
            if (detail.HasSuggestion)
                menu.Items.Add(Item($"Accept: {detail.Suggestion}", detail.AcceptSuggestionCommand, Icons.Sparkle));
            if (detail.CanPin)
                menu.Items.Add(Item("Pin to the top of the backlog", detail.PinCommand, Icons.Pin));
            if (detail.IsPinned)
                menu.Items.Add(Item("Unpin", detail.UnpinCommand, Icons.Pin));
            if (detail.CanRemoveFromBacklog)
                menu.Items.Add(Item("Remove from the backlog", detail.RemoveFromBacklogCommand, Icons.Close));
            if (detail.CanRestoreToBacklog)
                menu.Items.Add(Item("Restore to the backlog", detail.RestoreToBacklogCommand, Icons.Undo));
            menu.Items.Add(new Separator());
            menu.Items.Add(Item("Relate to another game…", detail.RelateCommand, Icons.Link));
            menu.Items.Add(Item("Merge into another game…", detail.MergeIntoCommand, Icons.Merge));
            menu.Items.Add(new Separator());
            menu.Items.Add(detail.IsExcluded
                ? Item("Restore from purgatory", detail.RestoreFromPurgatoryCommand, Icons.Undo)
                : Item("Send to purgatory", detail.SendToPurgatoryCommand, Icons.Archive));
        }
        else if (vm.Bulk is { } bulk)
        {
            menu.Items.Add(LifecycleMenu(bulk.Lifecycle));
            menu.Items.Add(new Separator());
            if (bulk.InLibrary)
            {
                menu.Items.Add(Item("Pin all to the backlog", bulk.PinCommand, Icons.Pin));
                menu.Items.Add(Item("Remove all from the backlog", bulk.RemoveFromBacklogCommand, Icons.Close));
                menu.Items.Add(Item("Send all to purgatory", bulk.SendToPurgatoryCommand, Icons.Archive));
            }
            else
            {
                menu.Items.Add(Item("Restore all from purgatory", bulk.RestoreFromPurgatoryCommand, Icons.Undo));
            }
        }

        MenuFeedback.Dress(menu);
        return menu;
    }

    private static MenuItem LifecycleMenu(IReadOnlyList<LifecycleOption> options)
    {
        var item = new MenuItem { Header = "Mark as" };
        foreach (var option in options)
            item.Items.Add(new MenuItem { Header = option.Name, Command = option.Choose, Icon = Ui.Dot(Palette.For(option.State)), FontWeight = option.IsCurrent ? FontWeight.SemiBold : FontWeight.Normal });
        return item;
    }

    private static MenuItem Item(string header, System.Windows.Input.ICommand command, Geometry icon)
        => new() { Header = header, Command = command, Icon = Icons.Glyph(icon, 14) };
}
