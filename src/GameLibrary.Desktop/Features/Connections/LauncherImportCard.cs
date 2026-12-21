using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Connections;

/// <summary>The card on Connections for Epic and GOG.</summary>
internal static class LauncherImportCard
{
    public static Border Create()
    {
        var list = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = Ui.Template<LauncherPickViewModel>(pick => new CheckBox
            {
                Content = Ui.Row(Space.S, Ui.Text(pick.Title, "body"), Ui.Text(pick.Platform, "caption", "faint").Also(text => text.VerticalAlignment = VerticalAlignment.Center)),
            }.Named("LauncherPick").Labelled($"{pick.Title}, {pick.Platform}")
             .Bound(ToggleButton.IsCheckedProperty, Bindings.Of((LauncherPickViewModel vm) => vm.IsPicked, Avalonia.Data.BindingMode.TwoWay))),
        }.Named("LauncherGames").Bound(ItemsControl.ItemsSourceProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.Shown));

        var games = Ui.Column(Space.S,
            new TextBox { PlaceholderText = "Find a game in this list" }.Named("LauncherFilter").Labelled("Find a game in this list")
                .Bound(TextBox.TextProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.Filter, Avalonia.Data.BindingMode.TwoWay)),
            Ui.Row(Space.S,
                Ui.Button("Tick all shown", classes: ["ghost", "small"]).Bound(Button.CommandProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.PickShownCommand)).Named("PickShown"),
                Ui.Button("Untick all shown", classes: ["ghost", "small"]).Bound(Button.CommandProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.UnpickShownCommand)).Named("UnpickShown")),
            new Border { Child = new ScrollViewer { MaxHeight = 320, Content = list } }.Styled("well"),
            Ui.Row(Space.S,
                Ui.Button("Import", classes: ["primary"])
                    .Bound(ContentControl.ContentProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.ImportLabel))
                    .Bound(Button.CommandProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.ImportCommand)).Named("LauncherImport"),
                Ui.Button("Cancel", classes: ["ghost"]).Bound(Button.CommandProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.ClearCommand))))
            .VisibleWhen((ConnectionsViewModel vm) => vm.Launchers.HasGames);

        return Ui.Card(Ui.Column(Space.L,
            Ui.Column(2,
                Ui.Text("Epic Games and GOG", "title"),
                Ui.Text("Neither lets another app connect to your account. Instead, their launchers' own lists on this computer can be read. Nothing is read until you ask, and no sign-in or password is touched. Covers for imported games are then downloaded from Epic and GOG.", "caption", "wrap")),
            Ui.Button(Icons.Search, "Look for games", classes: ["subtle"]).Bound(Button.CommandProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.LookCommand))
                .Named("LookForGames").Also(button => button.HorizontalAlignment = HorizontalAlignment.Left),
            Ui.Text(null, "caption", "wrap").Named("LauncherSources").Bound(TextBlock.TextProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.Sources)),
            Ui.Text(null, "strong", "wrap").Named("LauncherSummary").Bound(TextBlock.TextProperty, Bindings.Of((ConnectionsViewModel vm) => vm.Launchers.Summary)),
            games)).Named("LauncherCard");
    }
}
