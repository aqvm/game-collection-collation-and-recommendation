using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Features.Connections;

/// <summary>Steam, games added by hand, JSON imports, and an honest note about everything else.</summary>
internal sealed class ConnectionsPage : View<ConnectionsViewModel>
{
    private static readonly Uri ApiKeyPage = new("https://steamcommunity.com/dev/apikey");
    private static readonly Uri ApiTerms = new("https://steamcommunity.com/dev/apiterms");
    private static readonly Uri TwitchConsole = new("https://dev.twitch.tv/console/apps");
    private static readonly Uri IgdbGuide = new("https://api-docs.igdb.com/#account-creation");
    private static readonly Uri TwitchAgreement = new("https://legal.twitch.com/legal/developer-agreement/");

    public ConnectionsPage()
    {
        var header = Parts.Header("Connections", Ui.Text("Where your games come from. Nothing is sent anywhere except the platforms you connect.", "caption", "wrap"));

        var body = Ui.Column(Space.XL, header, SteamCard(), IgdbCard(), LauncherImportCard.Create(), ManualCard(), ImportCard(), OthersCard());
        body.Margin = new Thickness(Space.XXL);
        body.MaxWidth = 860;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        Content = Ui.Scroll(body);
    }

    private Border SteamCard()
    {
        var status = new Border().Styled("pill")
            .Bound(Border.BackgroundProperty, B(vm => vm.SteamHealthy, healthy => Palette.Brush(healthy ? Palette.Positive : Palette.Warning, 0.16)));
        status.Child = Ui.Text(null, "caption", "strong")
            .Bound(TextBlock.TextProperty, B(vm => vm.IsSteamConnected, connected => connected ? "Connected" : "Not connected"))
            .Bound(TextBlock.ForegroundProperty, B(vm => vm.SteamHealthy, healthy => Palette.Brush(healthy ? Palette.Positive : Palette.Warning)));
        status.VerticalAlignment = VerticalAlignment.Center;

        var title = Ui.Columns("*,Auto",
            Ui.Row(Space.M, Icons.Glyph(Icons.Connections, 20, Palette.Brush(Palette.Accent)), Ui.Text("Steam", "title")),
            status);

        var summary = Ui.Column(2,
            Ui.Text(null, "heading").Bound(TextBlock.TextProperty, B(vm => vm.SteamHeadline)).Named("SteamHeadline"),
            Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.SteamDetail)));

        var syncing = Ui.Row(Space.S,
            new ProgressBar { IsIndeterminate = true, Width = 120, VerticalAlignment = VerticalAlignment.Center },
            Ui.Text("Syncing…", "caption"),
            Ui.Button("Cancel", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(vm => vm.CancelSyncCommand)))
            .VisibleWhen((ConnectionsViewModel vm) => vm.IsSyncing);

        var connected = Ui.Row(Space.S,
            Ui.Button(Icons.Sync, "Sync now", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.SyncCommand)).Named("SyncSteam"),
            Ui.Button("Change…", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.EditSteamCommand)),
            Ui.Button("Disconnect…", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.DisconnectCommand)),
            syncing)
            .VisibleWhen((ConnectionsViewModel vm) => vm.IsSteamConnected);

        var setup = Ui.Column(Space.M,
            Ui.Divider(),
            Ui.Text(null, "heading").Bound(TextBlock.TextProperty, B(vm => vm.SetupTitle)),
            Step("1", Ui.Column(Space.XS,
                Ui.Text("Get a Steam Web API key. Steam asks for a domain name; any name, such as “localhost”, will do.", "caption", "wrap"),
                Link("Open steamcommunity.com/dev/apikey", ApiKeyPage))),
            Step("2", Ui.Column(Space.XS,
                Ui.Text("Your Steam profile: its URL, custom URL, or 17-digit SteamID64. Game details must be public in Steam's privacy settings.", "caption", "wrap"),
                new TextBox { PlaceholderText = "https://steamcommunity.com/id/yourname" }.Named("SteamProfile").Labelled("Steam profile")
                    .Bound(TextBox.TextProperty, B(vm => vm.Profile, Avalonia.Data.BindingMode.TwoWay)))),
            Step("3", Ui.Column(Space.XS,
                Ui.Text("Paste the key. It is stored in Windows Credential Manager, never in your library file or logs.", "caption", "wrap"),
                new TextBox { PasswordChar = '•', RevealPassword = false }.Named("SteamKey").Labelled("Steam Web API key")
                    .Bound(TextBox.PlaceholderTextProperty, B(vm => vm.KeyPlaceholder))
                    .Bound(TextBox.TextProperty, B(vm => vm.ApiKey, Avalonia.Data.BindingMode.TwoWay)))),
            new CheckBox { Content = Ui.Text("I have read the Steam Web API Terms of Use and will keep this key private.", "caption", "wrap") }
                .Named("SteamTerms").Bound(ToggleButton.IsCheckedProperty, B(vm => vm.AcceptedTerms, Avalonia.Data.BindingMode.TwoWay)),
            Link("Read the Steam Web API Terms of Use", ApiTerms),
            Ui.Text(null, "caption", "danger", "wrap", "refusal").Bound(TextBlock.TextProperty, B(vm => vm.SetupError))
                .Bound(IsVisibleProperty, B(vm => vm.SetupError, error => error is not null)),
            Ui.Row(Space.S,
                Ui.Button("Connect", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.ConnectSteamCommand)).Named("ConnectSteam"),
                Ui.Button("Cancel", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.CancelEditSteamCommand))
                    .VisibleWhen((ConnectionsViewModel vm) => vm.IsEditingSteam)))
            .VisibleWhen((ConnectionsViewModel vm) => vm.ShowSetup);

        return Ui.Card(Ui.Column(Space.L, title, summary, connected, setup)).Named("SteamCard");
    }

    /// <summary>The optional IGDB link: the person's own Twitch application, used only for research.</summary>
    private Border IgdbCard()
    {
        var status = new Border().Styled("pill")
            .Bound(Border.BackgroundProperty, B(vm => vm.IsIgdbConnected, connected => Palette.Brush(connected ? Palette.Positive : Palette.TextFaint, 0.16)));
        status.Child = Ui.Text(null, "caption", "strong")
            .Bound(TextBlock.TextProperty, B(vm => vm.IsIgdbConnected, connected => connected ? "Connected" : "Optional"))
            .Bound(TextBlock.ForegroundProperty, B(vm => vm.IsIgdbConnected, connected => Palette.Brush(connected ? Palette.Positive : Palette.TextMuted)));
        status.VerticalAlignment = VerticalAlignment.Center;

        var title = Ui.Columns("*,Auto",
            Ui.Row(Space.M, Icons.Glyph(Icons.Sparkle, 20, Palette.Brush(Palette.Accent)), Ui.Text("IGDB", "title")),
            status);

        var summary = Ui.Column(2,
            Ui.Text(null, "heading").Bound(TextBlock.TextProperty, B(vm => vm.IgdbHeadline)).Named("IgdbHeadline"),
            Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.IgdbDetail)));

        var connected = Ui.Column(Space.S,
            Ui.Text("Game data from IGDB.com. Each game's detail pane links to its IGDB page.", "caption", "faint", "wrap"),
            Ui.Button("Disconnect", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.DisconnectIgdbCommand)).Named("DisconnectIgdb")
                .Tip("Forget the credentials and delete everything IGDB told us")
                .Also(button => { button.HorizontalAlignment = HorizontalAlignment.Left; button.Margin = new Thickness(-14, 0, 0, 0); }))
            .VisibleWhen((ConnectionsViewModel vm) => vm.IsIgdbConnected);

        var setup = Ui.Column(Space.M,
            Ui.Divider(),
            Step("1", Ui.Column(Space.XS,
                Ui.Text("In the Twitch developer console, register an application. Any name will do; set the OAuth redirect URL to “http://localhost”, the category to “Application Integration”, and the client type to Confidential. Twitch requires two-factor authentication on your account first.", "caption", "wrap"),
                Ui.Row(Space.L, Link("Open the Twitch developer console", TwitchConsole), Link("IGDB's instructions", IgdbGuide)))),
            Step("2", Ui.Column(Space.XS,
                Ui.Text("Copy the application's client ID, and generate a new client secret.", "caption", "wrap"),
                new TextBox { PlaceholderText = "Client ID" }.Named("IgdbClientId").Labelled("IGDB client ID")
                    .Bound(TextBox.TextProperty, B(vm => vm.IgdbClientId, Avalonia.Data.BindingMode.TwoWay)),
                new TextBox { PasswordChar = '•', RevealPassword = false, PlaceholderText = "Client secret" }.Named("IgdbSecret").Labelled("IGDB client secret")
                    .Bound(TextBox.TextProperty, B(vm => vm.IgdbSecret, Avalonia.Data.BindingMode.TwoWay)))),
            Step("3", Ui.Text("Both are checked with Twitch, then stored in Windows Credential Manager, never in your library file or logs. IGDB is free for non-commercial use like this.", "caption", "wrap")),
            new CheckBox { Content = Ui.Text("I have read the Twitch Developer Services Agreement and will keep this secret private.", "caption", "wrap") }
                .Named("IgdbTerms").Bound(ToggleButton.IsCheckedProperty, B(vm => vm.AcceptedIgdbTerms, Avalonia.Data.BindingMode.TwoWay)),
            Link("Read the Twitch Developer Services Agreement", TwitchAgreement),
            Ui.Text(null, "caption", "danger", "wrap", "refusal").Bound(TextBlock.TextProperty, B(vm => vm.IgdbError)).Named("IgdbError")
                .Bound(IsVisibleProperty, B(vm => vm.IgdbError, error => error is not null)),
            Ui.Button("Connect", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.ConnectIgdbCommand)).Named("ConnectIgdb")
                .Also(button => button.HorizontalAlignment = HorizontalAlignment.Left))
            .VisibleWhen((ConnectionsViewModel vm) => vm.ShowIgdbSetup);

        return Ui.Card(Ui.Column(Space.L, title, summary, connected, setup)).Named("IgdbCard");
    }

    private static Border ManualCard()
    {
        static StackPanel Field(string label, Control input) => Ui.Column(Space.XS, Ui.Text(label, "caption"), input);

        var platform = new AutoCompleteBox { FilterMode = AutoCompleteFilterMode.StartsWith, MinimumPrefixLength = 0, PlaceholderText = "GOG, PlayStation, Physical…" }
            .Labelled("Platform")
            .Bound(AutoCompleteBox.ItemsSourceProperty, B(vm => vm.PlatformSuggestions))
            .Bound(AutoCompleteBox.TextProperty, B(vm => vm.ManualPlatform, Avalonia.Data.BindingMode.TwoWay));

        var form = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("2*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
            ColumnSpacing = Space.L,
            RowSpacing = Space.M,
            Children =
            {
                Field("Title", new TextBox { PlaceholderText = "The game's name" }.Named("ManualTitle").Labelled("Title")
                    .Bound(TextBox.TextProperty, B(vm => vm.ManualTitle, Avalonia.Data.BindingMode.TwoWay))).Cell(0, 0),
                Field("Platform", platform).Cell(0, 1),
                Field("Status", new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch }.Labelled("Status")
                    .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.States))
                    .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.ManualState, Avalonia.Data.BindingMode.TwoWay))).Cell(1, 0),
                Field("Hours played (optional)", new TextBox { PlaceholderText = "e.g. 12.5" }.Labelled("Hours played")
                    .Bound(TextBox.TextProperty, B(vm => vm.ManualHours, Avalonia.Data.BindingMode.TwoWay))).Cell(1, 1),
                Field("How you have it", new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch }.Labelled("Ownership")
                    .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Ownerships))
                    .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.ManualOwnership, Avalonia.Data.BindingMode.TwoWay))).Cell(2, 0),
                Field("Note (optional)", new TextBox().Labelled("Note")
                    .Bound(TextBox.TextProperty, B(vm => vm.ManualNote, Avalonia.Data.BindingMode.TwoWay))).Cell(2, 1),
            },
        };

        return Ui.Card(Ui.Column(Space.L,
            Ui.Column(2, Ui.Text("Add a game", "title"), Ui.Text("For games on platforms that cannot be connected yet, or on a shelf.", "caption", "wrap")),
            form,
            Ui.Text(null, "caption", "danger", "wrap", "refusal").Bound(TextBlock.TextProperty, B(vm => vm.ManualError))
                .Bound(IsVisibleProperty, B(vm => vm.ManualError, error => error is not null)),
            Ui.Row(Space.S,
                Ui.Button(Icons.Plus, "Add to library", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.AddGameCommand)).Named("AddGame"),
                Ui.Button("Show it", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.ShowLastAddedCommand))
                    .VisibleWhen((ConnectionsViewModel vm) => vm.HasLastAdded))));
    }

    private Border ImportCard()
    {
        var text = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            Height = 150,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = TypeScale.Caption,
            PlaceholderText = "{ \"version\": 1, \"games\": [ … ] }",
        }.Named("ImportText").Labelled("JSON to import").Bound(TextBox.TextProperty, B(vm => vm.ImportText, Avalonia.Data.BindingMode.TwoWay));

        var choose = Ui.Button(Icons.Folder, "Choose a file…", classes: ["subtle"]);
        choose.Click += async (_, _) => await ChooseFileAsync();

        var preview = Ui.Column(Space.S,
            Ui.Text(null, "strong", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.PreviewSummary)),
            new Border
            {
                MaxHeight = 260,
                Child = new ScrollViewer
                {
                    Content = new ItemsControl
                    {
                        ItemTemplate = Ui.Template<ImportLine>(line => Ui.Columns("44,72,*",
                            Ui.Text(line.Record, "caption", "faint"),
                            Ui.Text(line.Action, "caption", "strong", line.IsProblem ? "danger" : "positive"),
                            Ui.Column(0, Ui.Text(line.Title, "caption", "strong"), Ui.Text(line.Message, "caption", "wrap")))
                            .Also(grid => grid.Margin = new Thickness(0, 3))),
                    }.Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.PreviewLines)),
                },
            }.Styled("well"))
            .Named("ImportPreview")
            .VisibleWhen((ConnectionsViewModel vm) => vm.HasPreview);

        return Ui.Card(Ui.Column(Space.L,
            Ui.Column(2,
                Ui.Text("Import from JSON", "title"),
                Ui.Text("Bring in many games at once, in the format described in docs/Manual Import.md. You see exactly what will change before anything is written.", "caption", "wrap")),
            Ui.Row(Space.S, choose, Ui.Text(null, "caption", "faint").Bound(TextBlock.TextProperty, B(vm => vm.ImportSource))),
            text,
            Ui.Row(Space.S,
                Ui.Button("Preview", classes: ["subtle"]).Bound(Button.CommandProperty, B(vm => vm.PreviewImportCommand)).Named("PreviewImport"),
                Ui.Button(Icons.Upload, "Import", classes: ["primary"]).Bound(Button.CommandProperty, B(vm => vm.CommitImportCommand)).Named("CommitImport"),
                Ui.Button("Clear", classes: ["ghost"]).Bound(Button.CommandProperty, B(vm => vm.ClearImportCommand))),
            preview));
    }

    private static Border OthersCard() => Ui.Card(Ui.Column(Space.M,
        Ui.Text("Other platforms", "title"),
        Ui.Text(
            "Xbox, PlayStation, Nintendo, itch.io and others cannot be connected automatically yet. Add their games by hand or import them as JSON; when connections arrive, those games will be matched rather than duplicated.",
            "caption", "wrap")));

    private static Grid Step(string number, Control content) => Ui.Columns("28,*",
        new Border
        {
            Width = 20,
            Height = 20,
            CornerRadius = Radius.Pill,
            Background = Palette.Brush(Palette.Raised),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = Ui.Text(number, "caption", "strong").Also(text => { text.HorizontalAlignment = HorizontalAlignment.Center; text.VerticalAlignment = VerticalAlignment.Center; }),
        },
        content);

    private Button Link(string text, Uri uri)
    {
        var button = new Button { Content = text, Padding = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Left, Foreground = Palette.Brush(Palette.AccentHover) }.Styled("ghost").Named("Source");
        button.Click += async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is { } top)
                await top.Launcher.LaunchUriAsync(uri);
        };
        return button;
    }

    private async Task ChooseFileAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } top || ViewModel is not { } vm)
            return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a JSON file to import",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
        });
        if (files.Count == 0)
            return;
        await using var stream = await files[0].OpenReadAsync();
        await vm.LoadImportFileAsync(files[0].Name, stream);
    }
}
