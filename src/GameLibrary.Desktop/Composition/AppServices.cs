using GameLibrary.Desktop.Shell;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Artwork;
using GameLibrary.Application.Recommendations;
using GameLibrary.Application.Research;
using GameLibrary.Integrations.Igdb;
using GameLibrary.Integrations.Wikidata;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Dlc;
using GameLibrary.Application.Insights;
using GameLibrary.Application.Identity;
using GameLibrary.Application.Import;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Steam;
using GameLibrary.Application.Tags;
using GameLibrary.Domain;
using GameLibrary.Infrastructure;
using GameLibrary.Infrastructure.Artwork;
using GameLibrary.Infrastructure.Backup;
using GameLibrary.Infrastructure.Diagnostics;
using GameLibrary.Infrastructure.Launchers;
using GameLibrary.Infrastructure.Updates;
using GameLibrary.Infrastructure.Logging;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Integrations.Steam;

namespace GameLibrary.Desktop.Composition;

/// <summary>Seams the composition root leaves open, so tests and the sandbox can stand in for the outside world.</summary>
internal sealed record AppOptions
{
    public AppSettings? InitialSettings { get; init; }

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>Replaces the real Steam Web API, for example with a fake in UI tests.</summary>
    public ISteamApiFactory? Steam { get; init; }

    /// <summary>Replaces the network stack used for Steam and cover art.</summary>
    public HttpMessageHandler? Network { get; init; }

    /// <summary>Whether missing cover art is fetched in the background once the window is interactive.</summary>
    public bool FetchArtworkInBackground { get; init; } = true;

    /// <summary>Whether games are researched in the background once the window is interactive.</summary>
    public bool ResearchInBackground { get; init; } = true;

    /// <summary>Whether DLC is checked in the background, after research.</summary>
    public bool DlcInBackground { get; init; } = true;

    /// <summary>Closes the app and opens it again, to finish a restore or an erase.</summary>
    public Action? Restart { get; init; }

    /// <summary>Replaces the look for installed launchers, for tests.</summary>
    public Func<IReadOnlyList<Launcher>>? FindLaunchers { get; init; }

    /// <summary>Where crash reports go; null writes them into the profile.</summary>
    public CrashReports? Crashes { get; init; }

    /// <summary>Replaces reading the Epic and GOG launchers' files, for tests.</summary>
    public Func<Task<IReadOnlyList<LauncherSource>>>? ReadLaunchers { get; init; }

    /// <summary>The page the app opens on.</summary>
    internal Destination StartPage { get; init; } = Destination.Home;

    /// <summary>How politely DLC is refreshed; null for the normal pace.</summary>
    public DlcRefreshOptions? DlcRefresh { get; init; }

    /// <summary>Replaces the research sources, for example with fakes in UI tests.</summary>
    public IReadOnlyList<IMetadataSource>? ResearchSources { get; init; }

    public ResearchOptions? Research { get; init; }

    /// <summary>Replaces Steam's store and local files as the source of DLC, for tests.</summary>
    public IDlcSource? Dlc { get; init; }
    public IDlcExpansions? DlcExpansions { get; init; }

    /// <summary>Stands in for Twitch when checking IGDB credentials; tests use it to stay off the network.</summary>
    public Func<IgdbCredentials, CancellationToken, Task>? VerifyIgdb { get; init; }
}

/// <summary>
/// The composition root: the one place that knows every concrete type. Opening the library migrates the
/// database if needed (with a backup) and loads it; it never contacts Steam.
/// </summary>
internal sealed class AppServices : IAsyncDisposable
{
    private readonly HttpClient _http;

    private AppServices(LibraryProfile profile, AppOptions options, Database database, MigrationReport migration)
    {
        Profile = profile;
        Options = options;
        Migration = migration;
        Time = options.Time;
        Crashes = options.Crashes ?? new CrashReports(profile.CrashDirectory);

        _http = options.Network is null ? new HttpClient() : new HttpClient(options.Network, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("GameLibrary/0.8 (+local desktop app)");

        Log = new RedactedFileLogger(profile.LogDirectory);
        Store = new SqliteLibraryStore(database, Time);
        Library = new LibraryState(Store, Time);
        Activity = new ActivityCenter(Time, Log);
        Curation = new CurationService(Store, Library, Time);
        Identity = new IdentityService(Store, Library);
        Recommendations = new RecommendationService(Store, Library, Time);
        Tags = new TagMeaningService(Store, Library, Time);
        Import = new ManualImportService(Store, Library);
        Settings = Store;
        Vault = profile.CreateVault();
        Steam = new SteamService(options.Steam ?? new SteamWebApiFactory(_http, Time), Vault, Store, Store, Curation, Library, Activity, Time);
        // A sandbox never goes online and never reads the real Steam folder.
        Insights = new InsightService(Store, Time);
        var igdb = new IgdbMetadata(_http, Vault, Time);
        Artwork = new ArtworkService(new ArtworkCache(profile.ArtworkDirectory, _http), [new SteamArtworkSource(), new LauncherArtworkSource(ReadLaunchersAsync)],
            Store, Library, Activity, Time, profile.IsSandbox ? null : igdb);
        Dlc = new DlcService(options.Dlc ?? (profile.IsSandbox ? new OfflineDlc() : new SteamStoreDlc(_http, SteamStoreDlc.FindSteam)), Store, Library, Time,
            options.DlcExpansions ?? (profile.IsSandbox ? null : igdb), Activity, options.DlcRefresh);
        Research = new ResearchService(
            options.ResearchSources ?? [new SteamStoreMetadata(_http, Time), igdb, new WikidataMetadata(_http, Time)],
            Store, Library, Activity, Time, options.Research);
        Igdb = new IgdbConnection(Vault, Store, Library, Activity, options.VerifyIgdb ?? igdb.VerifyAsync);
    }

    public LibraryProfile Profile { get; }

    public AppOptions Options { get; }

    public MigrationReport Migration { get; }

    public TimeProvider Time { get; }

    public IStructuredLogger Log { get; }

    public CrashReports Crashes { get; }

    /// <summary>What happened at launch to a staged restore or erase.</summary>
    public PendingResult Pending { get; private set; } = new(PendingOutcome.None);

    public IReadOnlyList<Launcher> FindLaunchers()
        => Options.FindLaunchers?.Invoke() ?? (Profile.IsSandbox ? [] : Launchers.Find());

    /// <summary>A sandbox never reads the real launchers.</summary>
    public Task<IReadOnlyList<LauncherSource>> ReadLaunchersAsync()
        => Options.ReadLaunchers?.Invoke() ?? (Profile.IsSandbox
            ? Task.FromResult<IReadOnlyList<LauncherSource>>([])
            : LauncherReader.ReadAsync(LauncherPaths.Current));

    public Task RemoveSecretsAsync() => AppLifetime.RemoveSecretsAsync(Vault);

    /// <summary>A sandbox never goes online, unless a test supplies a stand-in network.</summary>
    public Task<Release?> FindNewerReleaseAsync(Version current, CancellationToken cancellationToken = default)
        => Profile.IsSandbox && Options.Network is null
            ? throw new InvalidOperationException("A sandbox never goes online.")
            : ReleaseCheck.FindNewerAsync(_http, current, cancellationToken);

    public SqliteLibraryStore Store { get; }

    public LibraryState Library { get; }

    public ActivityCenter Activity { get; }

    public CurationService Curation { get; }

    public IdentityService Identity { get; }

    public RecommendationService Recommendations { get; }

    public TagMeaningService Tags { get; }

    public ManualImportService Import { get; }

    public ISettingsStore Settings { get; }

    public ISecretVault Vault { get; }

    public SteamService Steam { get; }

    public DlcService Dlc { get; }

    public InsightService Insights { get; }

    public ArtworkService Artwork { get; }

    public ResearchService Research { get; }

    public IgdbConnection Igdb { get; }

    public static async Task<AppServices> OpenAsync(LibraryProfile profile, AppOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new AppOptions();
        System.IO.Directory.CreateDirectory(profile.Directory);

        // SQLite does its work synchronously, so opening (and any migration) runs on the thread pool. The services
        // themselves are built back on the caller's thread: they capture its synchronization context to raise events there.
        var pending = await Task.Run(() => LibraryBackup.ApplyPendingAsync(profile, options.Time.GetUtcNow(), cancellationToken), cancellationToken);
        var (database, migration) = await Task.Run(() => Database.OpenAsync(profile.DatabasePath, cancellationToken), cancellationToken);
        var services = new AppServices(profile, options, database, migration) { Pending = pending };
        await Task.Run(() => services.Library.RefreshAsync(cancellationToken), cancellationToken);
        if (profile.IsSandbox) await Task.Run(() => services.SeedSandboxAsync(cancellationToken), cancellationToken);
        services.Log.Write("app.opened", new Dictionary<string, object?>
        {
            ["fromVersion"] = migration.FromVersion,
            ["toVersion"] = migration.ToVersion,
            ["count"] = services.Library.Current.Entries.Count,
        });
        return services;
    }

    /// <summary>
    /// A sandbox can be prepared for exploratory testing by placing a manual-import file named seed.json in it.
    /// It is imported once, into an empty library, then renamed so it is never applied twice.
    /// </summary>
    private async Task SeedSandboxAsync(CancellationToken cancellationToken)
    {
        var seed = System.IO.Path.Combine(Profile.Directory, "seed.json");
        if (!File.Exists(seed) || Library.Current.Entries.Count > 0) return;
        var preview = await Import.PreviewAsync(await File.ReadAllTextAsync(seed, cancellationToken), cancellationToken);
        if (!preview.CanCommit) throw new InvalidOperationException("The sandbox seed file could not be imported: " + string.Join(" ", preview.Problems.Select(problem => problem.Message)));
        await Import.CommitAsync(preview, cancellationToken);
        File.Move(seed, System.IO.Path.Combine(Profile.Directory, "seed.imported.json"), overwrite: true);
    }

    public ValueTask DisposeAsync()
    {
        Library.Dispose();
        _http.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        return ValueTask.CompletedTask;
    }
}

internal sealed class OfflineDlc : IDlcSource
{
    public Task<IReadOnlyList<DlcItem>> FetchAsync(string appId, CancellationToken cancellationToken)
        => throw new InvalidOperationException("A sandbox never goes online, so DLC cannot be checked here.");
}
