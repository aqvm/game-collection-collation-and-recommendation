using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Support;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Settings;

internal sealed class SettingsPage : View<SettingsViewModel>
{
    public SettingsPage()
    {
        var header = Parts.Header("Settings", Ui.Text("Preferences, storage, and where your data lives.", "caption"));

        var juice = Ui.Card(Ui.Column(Space.S,
            Ui.Text("Juice", "title"),
            new ComboBox { ItemsSource = SettingsViewModel.Levels, MinWidth = 210 }.Named("Juice").Labelled("Juice")
                .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Level, Avalonia.Data.BindingMode.TwoWay)),
            Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Description)),
            Ui.Text("Reduced motion always takes precedence.", "caption"),
            new CheckBox { Content = "Sound effects" }.Named("SoundEnabled")
                .Bound(ToggleButton.IsCheckedProperty, B(vm => vm.SoundEnabled, Avalonia.Data.BindingMode.TwoWay)),
            Ui.Row(Space.M, Ui.Text("Hover music", "strong").Also(text => text.VerticalAlignment = VerticalAlignment.Center),
                new ComboBox { ItemsSource = Songbook.Menu, MinWidth = 335, MaxDropDownHeight = 360 }.Named("HoverMusic").Labelled("Hover music")
                    .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Song, Avalonia.Data.BindingMode.TwoWay))),
            new CheckBox { Content = "Randomize hover music on startup" }.Named("RandomizeTune")
                .Bound(ToggleButton.IsCheckedProperty, B(vm => vm.RandomizeTune, Avalonia.Data.BindingMode.TwoWay)),
            Ui.Text("Turn this off to return to your last manual pick. Choosing Off keeps hover music silent on startup.", "caption", "wrap"),
            Ui.Columns("Auto,*,Auto", Ui.Text("Volume", "strong"),
                new Slider { Minimum = 0, Maximum = 100, TickFrequency = 1, IsSnapToTickEnabled = true, Margin = new Thickness(12, 0) }
                    .Named("Volume").Labelled("Effects volume").Bound(RangeBase.ValueProperty, B(vm => vm.Volume, Avalonia.Data.BindingMode.TwoWay)),
                Ui.Text(null, "caption").Bound(TextBlock.TextProperty, Bindings.Of((SettingsViewModel vm) => vm.Volume, v => $"{v:0}%")))));

        var motion = Ui.Card(Ui.Column(Space.M,
            Ui.Text("Motion", "title"),
            new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new StackPanel { Spacing = Space.XS }),
                ItemTemplate = Ui.Template<MotionOptionViewModel>(option => new RadioButton
                {
                    GroupName = "motion",
                    Content = Ui.Column(0, Ui.Text(option.Label, "strong"), Ui.Text(option.Detail, "caption")),
                    Command = option.ChooseCommand,
                }.Bound(ToggleButton.IsCheckedProperty, Bindings.Of((MotionOptionViewModel o) => o.IsSelected))),
            }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.MotionOptions))));

        var never = Ui.Card(Ui.Column(Space.M,
            Ui.Text("Never recommended", "title"),
            Ui.Text("Tonight never suggests these games. They are still in your library and backlog.", "caption", "wrap"),
            new ItemsControl
            {
                ItemTemplate = Ui.Template<NeverRecommendedViewModel>(game => Ui.Columns("*,Auto",
                    Ui.Text(game.Title, "strong", "trim").Also(text => text.VerticalAlignment = VerticalAlignment.Center),
                    Ui.Button("Allow again", game.AllowCommand, classes: ["ghost", "small"]).Labelled($"Allow {game.Title} again"))),
            }.Named("NeverRecommended").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.NeverRecommended))))
            .VisibleWhen((SettingsViewModel vm) => vm.HasNeverRecommended);

        var covers = Ui.Card(Ui.Column(Space.M,
            Ui.Text("Cover art", "title"),
            Ui.Text("Covers are downloaded from the platforms that sell each game and kept on this computer, up to 256 MB.", "caption", "wrap"),
            Ui.Row(Space.S, Ui.Text("In use:", "caption"), Ui.Text(null, "caption", "strong").Bound(TextBlock.TextProperty, B(vm => vm.CoverCache))),
            Ui.Row(Space.S,
                Ui.Button(Icons.Sync, "Fetch missing covers", classes: ["subtle"]).Bound(Button.CommandProperty, B(vm => vm.FetchCoversCommand)).Named("FetchCovers"),
                Ui.Button("Clear cached covers…", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.ClearCoverCacheCommand))),
            new ProgressBar { Minimum = 0, Maximum = 100, MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left }
                .Bound(ProgressBar.ValueProperty, B(vm => vm.CoverProgress))
                .Bound(ProgressBar.IsIndeterminateProperty, Bindings.Of((SettingsViewModel vm) => vm.CoverProgress, progress => progress is null))
                .VisibleWhen((SettingsViewModel vm) => vm.IsFetchingCovers),
            Ui.Text(null, "caption", "wrap").Named("CoverStatus")
                .Bound(TextBlock.TextProperty, B(vm => vm.CoverStatus))
                .Bound(ForegroundProperty, Bindings.Of((SettingsViewModel vm) => vm.CoverStatusFailed, failed => Palette.Brush(failed ? Palette.Danger : Palette.TextMuted)))
                .Bound(IsVisibleProperty, Bindings.Of((SettingsViewModel vm) => vm.CoverStatus, status => !string.IsNullOrEmpty(status)))));

        var data = Ui.Card(Ui.Column(Space.M,
            Ui.Text("Your data", "title"),
            Ui.Text("Everything stays on this computer: the library file, covers, backups made before upgrades and restores, and a log that records events without titles, accounts, or keys. Your Steam key lives in Windows Credential Manager.", "caption", "wrap"),
            new SelectableTextBlock { FontSize = TypeScale.Caption }.Bound(TextBlock.TextProperty, B(vm => vm.DataFolder)),
            Ui.Button(Icons.Folder, "Open the data folder", classes: ["subtle"]).Bound(Button.CommandProperty, B(vm => vm.OpenDataFolderCommand)).Also(b => b.HorizontalAlignment = HorizontalAlignment.Left)));

        var about = Ui.Card(Ui.Column(Space.S,
            Ui.Text("About", "title"),
            Ui.Row(Space.S, Ui.Text("Game Library", "strong"), Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.Version))),
            Ui.Text(null, "caption").Bound(TextBlock.TextProperty, B(vm => vm.SchemaVersion)),
            Ui.Text("Running in a sandbox profile: the personal library is untouched.", "caption", "positive").VisibleWhen((SettingsViewModel vm) => vm.IsSandbox)));

        var body = Ui.Column(Space.XL, header, juice, motion, never, covers, data, SupportCards.Backup(), SupportCards.Help(), about);
        body.Margin = new Thickness(Space.XXL);
        body.MaxWidth = 760;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        Content = Ui.Scroll(body);
    }
}
