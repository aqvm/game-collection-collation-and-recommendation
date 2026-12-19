using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;

namespace GameLibrary.Desktop.Features.Backlog;

/// <summary>
/// The backlog page: the game at the top, explained, then the whole order. Pinned rows can be dragged by
/// their handle or moved with Alt+Up and Alt+Down.
/// </summary>
internal sealed class BacklogPage : View<BacklogViewModel>
{
    private readonly ListBox _list;
    private const double DragThreshold = 4;

    private readonly RowMotions _rows = new();
    private BacklogViewModel? _watched;
    private BacklogRowViewModel? _grabbed;
    private double _grabbedAt;
    private double _scrolledTo;
    private string _filteredBy = string.Empty;

    public BacklogPage()
    {
        var filter = new TextBox
        {
            Width = 260,
            PlaceholderText = "Filter the backlog",
            InnerLeftContent = Icons.Glyph(Icons.Search, 14, Palette.Brush(Palette.TextFaint)).Also(icon => icon.Margin = new Thickness(10, 0, 0, 0)),
        }.Named("BacklogFilter").Labelled("Filter the backlog").Bound(TextBox.TextProperty, B(vm => vm.Filter, Avalonia.Data.BindingMode.TwoWay))
         .Bound(Tactile.Typing.FindsNothingProperty, B(vm => vm.IsEmpty));

        var removed = new ToggleButton().Styled("chip").Named("ShowRemoved")
            .Bound(ContentControl.ContentProperty, B(vm => vm.RemovedLabel))
            .Bound(ToggleButton.IsCheckedProperty, B(vm => vm.ShowRemoved, Avalonia.Data.BindingMode.TwoWay))
            .VisibleWhen((BacklogViewModel vm) => vm.HasRemoved);
        removed.VerticalAlignment = VerticalAlignment.Center;

        var header = Parts.Header("Backlog", Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Summary)), removed, filter);

        var hero = new ContentControl { DataTemplates = { Ui.Template<BacklogRowViewModel>(row => Hero(row)) } }
            .Bound(ContentControl.ContentProperty, B(vm => vm.Top))
            .VisibleWhen((BacklogViewModel vm) => vm.HasTop);

        _list = new ListBox
        {
            Background = Brushes.Transparent,
            ItemTemplate = Ui.Template<BacklogRowViewModel>(row => Row(row)),
            Padding = new Thickness(Space.XXL - 12, 0, Space.XXL - 12, Space.XL),
        }.Named("BacklogList").Labelled("Backlog")
         .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Rows))
         .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Selected, Avalonia.Data.BindingMode.TwoWay));
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>())
        {
            Setters =
            {
                new Setter(PaddingProperty, new Thickness(0)),
                new Setter(CornerRadiusProperty, Radius.Medium),
                new Setter(MarginProperty, new Thickness(0, 1)),
                // A row in hand, or gliding to its place, is drawn outside its own slot.
                new Setter(ClipToBoundsProperty, false),
            },
        });
        _list.Styles.Add(new Style(x => x.OfType<ListBoxItem>().Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ClipToBoundsProperty, false) },
        });
        // While a row is in hand, its empty slot is a gap rather than a highlighted row.
        _list.Styles.Add(new Style(x => x.OfType<ListBox>().Class("dragging").Descendant().OfType<ListBoxItem>().Template().OfType<ContentPresenter>())
        {
            Setters = { new Setter(ContentPresenter.BackgroundProperty, Brushes.Transparent) },
        });
        _list.KeyDown += OnListKeyDown;
        _list.SelectionChanged += (_, e) =>
        {
            if (_list.IsKeyboardFocusWithin && e.AddedItems.Count > 0) Sound.Play(Cue.Row);
        };
        _list.AddHandler(PointerCaptureLostEvent, (_, _) => Dispatcher.UIThread.Post(Abandon), handledEventsToo: true);
        _list.PropertyChanged += (_, e) =>
        {
            if (e.Property == ItemsControl.ItemsSourceProperty)
                OnRowsReplaced();
        };
        _list.AddHandler(PointerReleasedEvent, OnPointerReleased, handledEventsToo: true);
        _list.AddHandler(PointerMovedEvent, OnPointerMoved, handledEventsToo: true);

        var empty = Parts.Empty(Icons.Backlog, Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.EmptyMessage)))
            .VisibleWhen((BacklogViewModel vm) => vm.IsEmpty);

        Content = Ui.Table("*", "Auto,Auto,*",
            header.Also(grid => grid.Margin = new Thickness(Space.XXL, Space.XXL, Space.XXL, Space.L)).Cell(row: 0),
            hero.Also(control => control.Margin = new Thickness(Space.XXL, 0, Space.XXL, Space.L)).Cell(row: 1),
            new Panel { Children = { _list, empty } }.Cell(row: 2));
    }

    /// <summary>The game at the top of the backlog, with every reason for its place.</summary>
    private static Border Hero(BacklogRowViewModel row)
    {
        var cover = new CoverView { Source = row.CoverPath, Title = row.Title, Accent = row.Accent, CornerRadius = Radius.Medium, MonogramSize = 36, Game = row.Id, BoxShadow = Shadows.Lifted };
        var surface = new Panel { Children = { cover } };
        surface.Children.Add(new Tilt(surface, Radius.Medium).Light);
        var accent = row.Accent is { } argb ? Color.FromUInt32(argb) : Palette.Accent;

        var reasons = row.IsPinned
            ? (Control)Ui.Text("You pinned this to the top, so it stays here until you move it.", "caption", "wrap")
            : new ItemsControl
            {
                ItemsSource = row.Reasons,
                ItemTemplate = Ui.Template<ScoreLine>(line => Ui.Columns("Auto,*",
                    Ui.Text(line.Points, "caption", "strong", line.IsPositive ? "positive" : "danger").Also(text => { text.Width = 40; }),
                    Ui.Text(line.Reason, "caption", "wrap")).Also(grid => grid.Margin = new Thickness(0, 2))),
            };

        var details = Ui.Column(Space.S,
            Parts.Overline("Top of your backlog"),
            Ui.Text(row.Title, "title", "wrap"),
            Ui.Row(Space.M, Parts.State(row.State, row.StateName), Ui.Text(row.Facts, "caption", "faint")),
            reasons.Also(control => control.Margin = new Thickness(0, Space.S, 0, Space.S)),
            Ui.Row(Space.S,
                Ui.Button(Icons.Library, "Open in library", row.ShowInLibraryCommand, classes: ["subtle", "small"]),
                row.IsCalculated ? Ui.Button(Icons.Pin, "Pin here", row.PinCommand, classes: ["ghost", "small"]) : null,
                Ui.Button(Icons.Close, "Not now", row.RemoveCommand, classes: ["ghost", "small"]).Tip("Remove it from the backlog. It stays in your library.")));
        details.VerticalAlignment = VerticalAlignment.Center;

        return new Border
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
                    new GradientStop(Color.FromArgb(60, accent.R, accent.G, accent.B), 0),
                    new GradientStop(Palette.Surface, 0.65),
                },
            },
            Child = Ui.Columns("340,*",
                new AspectBox { Child = surface, VerticalAlignment = VerticalAlignment.Center },
                details.Also(panel => panel.Margin = new Thickness(Space.XL, 0, 0, 0))),
        }.Named("BacklogHero");
    }

    private Control Row(BacklogRowViewModel row)
    {
        var grip = new Border
        {
            Width = 22,
            Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.SizeNorthSouth),
            Child = Icons.Glyph(Icons.Grip, 14, Palette.Brush(Palette.TextFaint)),
            Opacity = row.IsPinned ? 1 : 0,
            IsHitTestVisible = row.IsPinned,
        };
        grip.SetValue(Touch.IsStillProperty, true);
        if (row.IsPinned)
            grip.Tip("Drag to reorder (or Alt+Up / Alt+Down)");
        grip.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grip).Properties.IsLeftButtonPressed)
                return;
            ToolTip.SetIsOpen(grip, false);
            // For the whole list, because the pointer also passes over the handles of other rows.
            ToolTip.SetServiceEnabled(_list, false);
            _grabbed = row;
            _grabbedAt = e.GetPosition(_list).Y;
            _scrolledTo = Scroll?.Offset.Y ?? 0;
            e.Handled = true;
        };

        grip.PointerReleased += (_, _) => ToolTip.SetServiceEnabled(_list, true);
        grip.PointerCaptureLost += (_, _) => ToolTip.SetServiceEnabled(_list, true);

        var rank = Ui.Text(row.Rank, "heading", "faint").Also(text =>
        {
            text.Width = 44;
            text.TextAlignment = TextAlignment.Right;
            text.FontFeatures = FontFeatureCollection.Parse("tnum");
        });

        var cover = new Border
        {
            Width = 104,
            CornerRadius = Radius.Small,
            ClipToBounds = true,
            Child = new AspectBox { Child = new CoverView { Source = row.CoverPath, Title = row.Title, Accent = row.Accent, MonogramSize = 14, Game = row.Id } },
        };

        var text = Ui.Column(2,
            Ui.Text(row.Title, "strong", "trim"),
            Ui.Row(Space.M, Parts.State(row.State, row.StateName), Ui.Text(row.Facts, "caption", "faint", "trim")),
            Ui.Text(row.Explanation, "caption", "trim").Tip(string.Join(Environment.NewLine, row.Reasons.Select(line => $"{line.Points}  {line.Reason}"))));
        text.VerticalAlignment = VerticalAlignment.Center;

        var score = row.Score.Length == 0
            ? new Panel()
            : (Control)new Border
            {
                Background = Palette.Brush(row.IsPinned ? Palette.AccentSoft : Palette.Raised),
                Child = Ui.Text(row.Score, "caption", "strong").Also(t => t.Foreground = Palette.Brush(row.IsPinned ? Palette.AccentHover : Palette.TextMuted)),
                VerticalAlignment = VerticalAlignment.Center,
            }.Styled("pill");

        var actions = Ui.Row(2,
            row.IsPinned ? Ui.IconButton(Icons.ArrowUp, "Move up", row.MoveUpCommand, classes: "ghost").Also(b => b.IsEnabled = row.CanMoveUp) : null,
            row.IsPinned ? Ui.IconButton(Icons.ArrowDown, "Move down", row.MoveDownCommand, classes: "ghost").Also(b => b.IsEnabled = row.CanMoveDown) : null,
            row.IsCalculated ? Ui.IconButton(Icons.Pin, "Pin to the top", row.PinCommand, classes: "ghost") : null,
            row.IsPinned ? Ui.IconButton(Icons.Pin, "Unpin", row.UnpinCommand, classes: "ghost") : null,
            row.IsRemoved
                ? Ui.Button(Icons.Undo, "Restore", row.RestoreCommand, classes: ["subtle", "small"])
                : Ui.IconButton(Icons.Close, "Remove from the backlog", row.RemoveCommand, classes: "ghost"),
            Ui.IconButton(Icons.ChevronRight, "Open in library", row.ShowInLibraryCommand, classes: "ghost"));
        actions.Opacity = row.IsRemoved ? 1 : 0;

        var line = Ui.Columns("Auto,Auto,Auto,*,Auto,Auto", grip, rank, cover, text, score, actions);
        line.ColumnSpacing = Space.M;
        line.Margin = new Thickness(Space.S, Space.S, Space.M, Space.S);
        line.Opacity = row.IsRemoved ? 0.7 : 1;

        var item = new Border { Background = Brushes.Transparent, Child = line };
        if (!row.IsRemoved)
            _rows.Add(row, item);
        // What a row offers shows while it is pointed at, and while the keyboard is on the row or one of the buttons.
        ListBoxItem? container = null;
        void Offer() => actions.Toward(OpacityProperty, row.IsRemoved || item.IsPointerOver || container?.IsKeyboardFocusWithin == true ? 1 : 0, Feel.Responsive);
        void OnFocusMoved(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == IsKeyboardFocusWithinProperty)
                Offer();
        }

        item.PointerEntered += (_, _) => Offer();
        item.PointerExited += (_, _) => Offer();
        item.AttachedToVisualTree += (_, _) =>
        {
            container = item.FindAncestorOfType<ListBoxItem>();
            if (container is not null)
                container.PropertyChanged += OnFocusMoved;
            Offer();
        };
        item.DetachedFromVisualTree += (_, _) =>
        {
            if (container is not null)
                container.PropertyChanged -= OnFocusMoved;
            container = null;
        };

        if (!row.HasHeader)
            return item;
        var heading = Parts.Overline(row.Header!).Also(text => text.Margin = new Thickness(Space.M, Space.L, 0, Space.S));
        return Ui.Column(0, heading, item);
    }

    /// <summary>
    /// The list is a single stop for Tab, so from a row Tab goes on into that row's buttons, and leaves the list
    /// after the last one.
    /// </summary>
    private static void TabWithinRow(KeyEventArgs e)
    {
        if (e.Source is not Visual from || from.FindAncestorOfType<ListBoxItem>(includeSelf: true) is not { } row)
            return;
        var buttons = row.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled).ToList();
        var back = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var at = from is Button button ? buttons.IndexOf(button) : -1;
        var next = back ? at - 1 : at + 1;
        var target = next >= 0 && next < buttons.Count ? buttons[next]
            : back && at == 0 ? (InputElement)row
            : null;
        if (target is null)
            return;
        target.Focus(NavigationMethod.Tab, e.KeyModifiers);
        e.Handled = true;
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab)
        {
            TabWithinRow(e);
            return;
        }

        if (ViewModel?.Selected is not { IsPinned: true } row || !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            return;
        if (e.Key == Key.Up && row.CanMoveUp)
        {
            row.MoveUpCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Down && row.CanMoveDown)
        {
            row.MoveDownCommand.Execute(null);
            e.Handled = true;
        }
    }

    /// <summary>Starts a drag once the hand has really moved, so a click on the handle does nothing.</summary>
    private readonly Tactile.Shake _shake = new();

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_grabbed is not { } row)
            return;
        var moved = e.GetPosition(_list).Y - _grabbedAt;
        if (!_rows.IsDragging)
        {
            if (Math.Abs(moved) < DragThreshold)
                return;
            _shake.Reset();
            Sound.Play(Cue.Paper);
            _rows.PickUp(row, ViewModel!.Rows);
            _list.Classes.Set("dragging", true);
        }
        _shake.Track(_list, e.GetPosition(_list));
        _rows.Carry(moved + (Scroll?.Offset.Y ?? 0) - _scrolledTo);
    }

    private async void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var dragged = _grabbed;
        _grabbed = null;
        _list.Classes.Set("dragging", false);
        // The row glides into its place at once; when the order is saved, the list is rebuilt around it. If it could
        // not be saved, everything returns to where it really is.
        if (dragged is not null && _rows.Release() is { } position)
        {
            Sound.Play(Cue.Land);
            if (!await dragged.MoveTo(position)) _rows.Restore();
        }
    }

    private void Abandon()
    {
        if (_grabbed is null)
            return;
        _grabbed = null;
        _list.Classes.Set("dragging", false);
        _rows.Restore();
    }

    private ScrollViewer? Scroll => _list.Scroll as ScrollViewer;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (ViewModel is { } vm)
            vm.PropertyChanging += OnViewModelChanging;
        _watched = ViewModel;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_watched is { } vm)
            vm.PropertyChanging -= OnViewModelChanging;
        _watched = null;
    }

    private void OnViewModelChanging(object? sender, System.ComponentModel.PropertyChangingEventArgs e)
    {
        if (e.PropertyName == nameof(BacklogViewModel.Rows))
            _rows.Remember(_list);
    }

    /// <summary>The order changed: rows glide to their new places. While filtering they do not, because that is a new list.</summary>
    private void OnRowsReplaced()
    {
        _grabbed = null;
        _list.Classes.Set("dragging", false);
        var filter = ViewModel?.Filter ?? string.Empty;
        if (filter == _filteredBy)
        {
            _list.UpdateLayout();
            _rows.Glide(_list);
        }
        _filteredBy = filter;
    }
}
