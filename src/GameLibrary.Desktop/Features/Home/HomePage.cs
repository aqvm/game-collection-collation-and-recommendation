using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Home;

/// <summary>One insight, the games behind it, and the way to Tonight.</summary>
internal sealed class HomePage : View<HomeViewModel>
{
    private const double CoverWidth = 140;

    public HomePage()
    {
        var header = Parts.Header("Home", Ui.Text("Something about your collection", "caption"));

        var headline = Ui.Text(null, "display", "wrap").Named("InsightHeadline").Bound(TextBlock.TextProperty, B(vm => vm.Headline));
        var evidence = Ui.Text(null, "muted", "wrap").Named("InsightEvidence").Bound(TextBlock.TextProperty, B(vm => vm.Evidence));
        var games = new ItemsControl
        {
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { ItemSpacing = Space.M, LineSpacing = Space.M }),
            ItemTemplate = Ui.Template<HomeGameViewModel>(Game),
        }.Named("InsightGames").Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Games));
        var another = Ui.Button(Icons.Shuffle, "Show me another", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(vm => vm.AnotherCommand))
            .Named("AnotherInsight").VisibleWhen((HomeViewModel vm) => vm.CanAskForAnother)
            .Also(button => button.HorizontalAlignment = HorizontalAlignment.Left);

        var insight = Ui.Card(Ui.Column(Space.L, headline, evidence, games, another))
            .Also(card => card.Padding = new Thickness(Space.XL))
            .VisibleWhen((HomeViewModel vm) => vm.HasInsight);
        var nothing = Ui.Card(Ui.Text(null, "muted", "wrap").Named("InsightNothing").Bound(TextBlock.TextProperty, B(vm => vm.Nothing)))
            .VisibleWhen((HomeViewModel vm) => vm.HasNothing);

        var welcome = Ui.Card(Ui.Column(Space.M,
            Ui.Text("Welcome. Let's gather your games.", "heading", "wrap"),
            Ui.Text(null, "muted", "wrap").Named("FoundLaunchers").Bound(TextBlock.TextProperty, B(vm => vm.Found)),
            Ui.Text("Choose what to connect. Everything stays on this computer. Motion and sound are on the Settings page.", "caption", "wrap"),
            Ui.Row(Space.S,
                Ui.Button(Icons.Connections, "Connect Steam or add games", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.ConnectCommand)).Named("WelcomeConnect"),
                Ui.Button("Restore a backup", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.RestoreBackupCommand)).Named("WelcomeRestore"))))
            .Also(card => card.Padding = new Thickness(Space.XL))
            .VisibleWhen((HomeViewModel vm) => vm.IsWelcome);

        var tonight = Ui.Card(Ui.Column(Space.M,
            Ui.Text("What shall we play tonight?", "heading", "wrap"),
            Ui.Text("Set your mood and reveal one game.", "caption", "wrap"),
            Ui.Button(Icons.Moon, "Go to Tonight", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.GoTonightCommand))
                .Named("GoTonight").Also(button => button.HorizontalAlignment = HorizontalAlignment.Left)))
            .Also(card => card.Padding = new Thickness(Space.XL))
            .VisibleWhen((HomeViewModel vm) => vm.ShowsTonight);

        var body = Ui.Column(Space.L, header, welcome, insight, nothing, tonight);
        body.Margin = new Thickness(Space.XXL);
        body.MaxWidth = 860;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        Content = Ui.Scroll(body);
    }

    private static Button Game(HomeGameViewModel game) => Ui.Button(
            Ui.Column(Space.S,
                new AspectBox { Child = new CoverView { Title = game.Title, Source = game.CoverPath, Accent = game.Accent, CornerRadius = Radius.Medium } },
                Ui.Text(game.Title, "caption", "trim")),
            game.Open, classes: ["ghost"])
        .Named("OpenGame").Labelled($"Open {game.Title} in the library").Tip(game.Title)
        .Also(button => button.Width = CoverWidth);
}
