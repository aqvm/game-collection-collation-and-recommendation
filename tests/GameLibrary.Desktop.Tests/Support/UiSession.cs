using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Composition;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;
using GameLibrary.Infrastructure;

namespace GameLibrary.Desktop.Tests.Support;

/// <summary>
/// The whole application in a temporary sandbox profile: real database, real services, the real window,
/// with Steam and the network replaced by synthetic stand-ins.
/// </summary>
internal sealed class UiSession : IAsyncDisposable
{
    private readonly string _directory;

    private UiSession(string directory, ShellViewModel shell, MainWindow window, FakeSteam steam, OfflineNetwork network)
    {
        (_directory, Shell, Window, Steam, Network) = (directory, shell, window, steam, network);
    }

    public ShellViewModel Shell { get; }

    public MainWindow Window { get; }

    public FakeSteam Steam { get; }

    public OfflineNetwork Network { get; }

    public Workspace Workspace => Shell.Workspace!;

    public AppServices Services => Shell.Services!;

    public static string ScreenshotDirectory { get; } = Environment.GetEnvironmentVariable("GAMELIBRARY_SCREENSHOTS")
        ?? Path.Combine(AppContext.BaseDirectory, "screenshots");

    /// <summary>Opens the app. With <paramref name="seed"/>, connects the synthetic Steam account and adds a few games by hand first.</summary>
    public static async Task<UiSession> OpenAsync(bool seed = true, bool useDefaults = false, Destination startPage = Destination.Library,
        Func<AppOptions, AppOptions>? configure = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "game-library-ui-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var steam = new FakeSteam();
        var network = new OfflineNetwork(SyntheticLibrary.DrawCovers());
        var options = new AppOptions
        {
            InitialSettings = useDefaults ? null : new AppSettings(MotionPreference.System, JuiceLevel.Standard, false),
            Time = new FrozenClock(SyntheticLibrary.Now),
            Steam = steam,
            Network = network,
            FetchArtworkInBackground = false,
            ResearchInBackground = false,
            DlcInBackground = false,
            StartPage = startPage,
            DlcRefresh = new Application.Dlc.DlcRefreshOptions { PauseBetweenGames = TimeSpan.Zero, BusyWait = TimeSpan.Zero },
            ResearchSources = [new SyntheticResearch()],
            Dlc = new SyntheticDlc(),
            VerifyIgdb = (credentials, _) => credentials.ClientSecret == "wrong" ? throw new Application.Research.IgdbCredentialsRejectedException() : Task.CompletedTask,
        };
        var shell = new ShellViewModel(LibraryProfile.Sandbox(directory), configure?.Invoke(options) ?? options);

        await shell.OpenAsync();
        Assert.True(shell.IsReady, shell.StartupError);

        if (seed)
        {
            var services = shell.Services!;
            await services.Steam.ConnectAsync("https://steamcommunity.com/id/synthetic", "SYNTHETIC-KEY");
            await services.Steam.SyncAsync();
            await services.Artwork.FetchMissingAsync();
            await services.Research.RunAsync();
            var preview = await services.Import.PreviewAsync(SyntheticLibrary.Manual);
            Assert.True(preview.CanCommit, string.Join("; ", preview.Problems.Select(problem => problem.Message)));
            await services.Import.CommitAsync(preview);
            var view = services.Library.Current;
            await services.Curation.PinAsync([view.Entries.Single(entry => entry.Title == "Gloamwood").Id]);
            await services.Curation.SendToPurgatoryAsync([view.Entries.Single(entry => entry.Title == "Thornwick").Id]);
            await shell.Connections!.LoadAsync();
        }

        var window = new MainWindow(shell);
        window.Show();
        var session = new UiSession(directory, shell, window, steam, network);
        await session.SettleAsync();
        shell.Workspace!.Notifications.Clear();
        return session;
    }

    /// <summary>Lets posted work, bindings, layout and rendering catch up.</summary>
    public async Task SettleAsync(Func<bool>? until = null, int timeoutMs = 5000)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(15);
            Dispatcher.UIThread.RunJobs();
        }
        while ((until is not null && !until()) && Environment.TickCount64 < deadline);

        for (var pass = 0; pass < 3; pass++)
        {
            Dispatcher.UIThread.RunJobs();
            Window.UpdateLayout();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }

        if (until is not null)
            Assert.True(until(), "The interface did not reach the expected state in time.");
    }

    public async Task GoAsync(Destination page)
    {
        Shell.NavigateCommand.Execute(page);
        await SettleAsync();
    }

    public GameId Game(string title) => Workspace.View.Entries.Single(entry => entry.Title == title).Id;

    public T Find<T>(string name) where T : Control
        => Window.GetVisualDescendants().OfType<T>().FirstOrDefault(control => control.Name == name && control.IsEffectivelyVisible)
           ?? throw new InvalidOperationException($"No visible {typeof(T).Name} named {name}.");

    public IEnumerable<T> All<T>() where T : Control => Window.GetVisualDescendants().OfType<T>().Where(control => control.IsEffectivelyVisible);

    public TextBlock Text(string text) => All<TextBlock>().FirstOrDefault(block => block.Text == text)
        ?? throw new InvalidOperationException($"No visible text “{text}”.");

    /// <summary>Whether the text is on screen. What the announcer holds is only spoken, never drawn.</summary>
    public bool Shows(string text) => All<TextBlock>().Any(block => block.Text == text && block.Parent is not Announcer);

    /// <summary>Renders the window and saves it as a PNG for review.</summary>
    public async Task<string> CaptureAsync(string name)
    {
        await SettleAsync();
        Directory.CreateDirectory(ScreenshotDirectory);
        var path = Path.Combine(ScreenshotDirectory, $"{name}.png");
        using var frame = Window.CaptureRenderedFrame() ?? throw new InvalidOperationException("Nothing was rendered.");
        frame.Save(path, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return path;
    }

    public async ValueTask DisposeAsync()
    {
        Window.Close();
        Shell.Dispose();
        await Task.Delay(50);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { /* A lingering handle only leaks a temporary folder. */ }
        catch (UnauthorizedAccessException) { /* As above. */ }
    }
}
