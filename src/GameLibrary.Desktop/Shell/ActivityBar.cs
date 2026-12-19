using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;

namespace GameLibrary.Desktop.Shell;

/// <summary>A slim status bar for background work, with its recent history a click away.</summary>
internal sealed class ActivityBar : View<ActivityViewModel>
{
    private static Avalonia.Data.BindingBase Item<TValue>(System.Linq.Expressions.Expression<Func<ActivityItemViewModel, TValue>> path) => Bindings.Of(path);

    public ActivityBar(Notifications notifications)
    {
        // The current activity's controls bind to the activity itself, so nothing binds through a missing one.
        var progress = new ProgressBar { Width = 120, Minimum = 0, Maximum = 100, VerticalAlignment = VerticalAlignment.Center }
            .Bound(ProgressBar.ValueProperty, Item(item => item.Progress))
            .Bound(ProgressBar.IsIndeterminateProperty, Bindings.Of((ActivityItemViewModel item) => item.HasProgress, known => !known))
            .Bound(IsVisibleProperty, Item(item => item.IsRunning));

        var icon = Icons.Glyph(Icons.Check, 13, Palette.Brush(Palette.Positive))
            .Bound(PathIcon.DataProperty, Bindings.Of((ActivityItemViewModel item) => item.Failed, failed => failed ? Icons.Warning : Icons.Check))
            .Bound(ForegroundProperty, Bindings.Of((ActivityItemViewModel item) => item.Failed, failed => Palette.Brush(failed ? Palette.Danger : Palette.Positive)))
            .HiddenWhen((ActivityItemViewModel item) => item.IsRunning);

        var text = Ui.Row(Space.S,
            Ui.Text(null, "caption", "strong").Bound(TextBlock.TextProperty, Item(item => item.Title)),
            Ui.Text(null, "caption", "trim").Bound(TextBlock.TextProperty, Item(item => item.Line)),
            Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, Item(item => item.When))
                .HiddenWhen((ActivityItemViewModel item) => item.IsRunning));

        var cancel = Ui.Button("Cancel", classes: ["ghost", "small"])
            .Bound(Button.CommandProperty, Item(item => item.CancelCommand))
            .Bound(IsVisibleProperty, Item(item => item.IsRunning));

        var history = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
            ItemTemplate = Ui.Template<ActivityItemViewModel>(item => Ui.Columns("*,Auto",
                Ui.Column(0,
                    Ui.Text(item.Title, "caption", "strong"),
                    Ui.Text(item.Line, "caption", "wrap", item.Failed ? "danger" : "muted")),
                Ui.Text(item.When, "caption", "faint").Also(t => t.Margin = new Thickness(Space.M, 0, 0, 0)))),
        }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.History));

        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = new Border
            {
                Width = 380,
                MaxHeight = 420,
                Child = new ScrollViewer { Content = Ui.Column(Space.M, Parts.Overline("Recent activity"), history) },
            },
        };
        var historyButton = Ui.IconButton(Icons.Activity, "Recent activity", classes: "ghost");
        historyButton.Flyout = flyout;

        // Visibility is decided by the bar; the row inside reads from the activity it shows.
        var current = new Panel
        {
            Children = { Ui.Row(Space.M, progress, icon, text, cancel).Bound(DataContextProperty, B(vm => vm.Current)) },
        }.VisibleWhen((ActivityViewModel vm) => vm.HasCurrent);
        var idle = Ui.Text("Nothing running in the background", "caption", "faint").HiddenWhen((ActivityViewModel vm) => vm.HasCurrent);

        Content = new Border
        {
            Height = 40,
            Background = Palette.Brush(Palette.Canvas),
            BorderBrush = Palette.Brush(Palette.Divider),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(Space.XL, 0, Space.M, 0),
            Child = Ui.Columns("*,Auto", new Panel { Children = { current, idle }, VerticalAlignment = VerticalAlignment.Center, ClipToBounds = true }, Ui.Row(Space.XS, historyButton, Inbox(notifications))),
        }.Named("ActivityBar");
    }

    private static Button Inbox(Notifications queue)
    {
        var button = Ui.IconButton(Icons.Bell, "Notifications", classes: "ghost").Named("Notifications");
        var badge = Ui.Text("", "caption", "strong").Also(text => text.Foreground = Palette.Brush(Palette.AccentText));
        var dot = new Border
        {
            Child = badge,
            Background = Palette.Brush(Palette.Accent),
            Padding = new Thickness(5, 0),
            CornerRadius = Radius.Pill,
            VerticalAlignment = VerticalAlignment.Center,
            IsVisible = false,
        };
        button.Content = Ui.Row(Space.XS, Icons.Glyph(Icons.Bell, 16), dot);
        button.Width = 64;
        var list = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.S }),
            ItemTemplate = Ui.Template<ToastViewModel>(MainWindow.Toast),
        }.Named("NotificationList");
        var clear = Ui.Button("Clear all", classes: ["ghost", "small"]).Named("ClearNotifications");
        clear.Click += (_, _) => queue.Clear();
        var empty = Ui.Text("You're all caught up.", "muted");
        var scroll = new ScrollViewer { MaxHeight = 360, Content = list };
        var flyout = new Flyout
        {
            Placement = PlacementMode.BottomEdgeAlignedRight,
            Content = Ui.Column(Space.M, Ui.Columns("*,Auto", Parts.Overline("Notifications"), clear), empty, scroll)
                .Also(panel => panel.Width = 400),
        };
        void Update()
        {
            empty.IsVisible = queue.Items.Count == 0;
            clear.IsVisible = scroll.IsVisible = !empty.IsVisible;
        }
        // An unread failure turns the badge red until the list is opened, so it still shows with motion reduced.
        var unreadFailure = false;
        void Badge()
        {
            dot.IsVisible = queue.Unread > 0;
            dot.Background = Palette.Brush(unreadFailure && queue.Unread > 0 ? Palette.Danger : Palette.Accent);
            badge.Text = queue.Unread.ToString(System.Globalization.CultureInfo.CurrentCulture);
            button.Labelled(queue.Unread == 0 ? "Notifications" : $"Notifications, {queue.Unread} unread");
        }
        Badge();
        queue.PropertyChanged += (_, _) => Badge();
        queue.Items.CollectionChanged += (_, change) =>
        {
            if (queue.IsOpen) Update();
            else if (change.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
            {
                Touch.For(button)?.Knock(0.85);
                var failed = queue.Items[0].Kind == ToastKind.Error;
                Sound.Play(failed ? Cue.Warning : Cue.Notify);
                if (failed)
                {
                    unreadFailure = true;
                    Badge();
                    Refuse.Shake(button, 1.3);
                }
            }
        };
        flyout.Opening += (_, _) =>
        {
            unreadFailure = false;
            queue.SetOpen(true);
            list.ItemsSource = queue.Items;
            scroll.Offset = default;
            Update();
        };
        flyout.Closed += (_, _) =>
        {
            queue.SetOpen(false);
            list.ItemsSource = null;
        };
        button.Flyout = flyout;
        return button;
    }
}
