using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Shell;

/// <summary>A slim status bar for background work, with its recent history a click away.</summary>
internal sealed class ActivityBar : View<ActivityViewModel>
{
    private static Avalonia.Data.BindingBase Item<TValue>(System.Linq.Expressions.Expression<Func<ActivityItemViewModel, TValue>> path) => Bindings.Of(path);

    public ActivityBar()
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
            Placement = PlacementMode.TopEdgeAlignedRight,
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
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(Space.XL, 0, Space.M, 0),
            Child = Ui.Columns("*,Auto", new Panel { Children = { current, idle }, VerticalAlignment = VerticalAlignment.Center }, historyButton),
        }.Named("ActivityBar");
    }
}
