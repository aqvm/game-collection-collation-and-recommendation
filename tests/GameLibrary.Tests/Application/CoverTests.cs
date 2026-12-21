using System.Net;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Artwork;
using GameLibrary.Application.Import;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Artwork;
using GameLibrary.Infrastructure.Launchers;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Infrastructure.Security;
using GameLibrary.Integrations.Igdb;
using GameLibrary.Integrations.Steam;
using GameLibrary.Tests.Support;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Application;

/// <summary>Covers for games Steam publishes none for.</summary>
public sealed class CoverTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));

    private LauncherPaths Paths => new(Path.Combine(_root, "local"), Path.Combine(_root, "common"));

    private static PlatformCopy Copy(string platform, string product, string title)
        => new(new CopyKey(platform, product), GameId.New(), title, OwnershipNature.Owned, CopyOrigin.Manual, 0, "Test", DateTimeOffset.UnixEpoch);

    private void Launchers()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.EpicCatalog)!);
        File.WriteAllText(Paths.EpicCatalog, """
            {"items":{
              "a":{"item":{"id":"a","title":"Lantern Deep","categories":[{"path":"games"}],"releaseInfo":[{"appId":"app-lantern"}],
                "keyImages":[{"type":"DieselGameBoxTall","url":"https://cdn1.epicgames.com/tall.jpg"},{"type":"DieselGameBox","url":"https://cdn1.epicgames.com/wide.jpg"}]}},
              "b":{"item":{"id":"b","title":"Moth Harbour","categories":[{"path":"games"}],
                "keyImages":[{"type":"DieselGameBox","url":"https://somewhere-else.example/wide.jpg"}]}}
            }}
            """);
        Directory.CreateDirectory(Path.GetDirectoryName(Paths.GalaxyDatabase)!);
        using var db = new SqliteConnection($"Data Source={Paths.GalaxyDatabase};Pooling=False");
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE LibraryReleases (id INTEGER PRIMARY KEY, userId INTEGER, releaseKey TEXT);
            CREATE TABLE LicensedReleases (libraryId INTEGER, isOwned INTEGER);
            CREATE TABLE ReleaseProperties (releaseKey TEXT, isDlc INTEGER, isVisibleInLibrary INTEGER);
            CREATE TABLE GamePieceTypes (id INTEGER PRIMARY KEY, type TEXT);
            CREATE TABLE GamePieces (releaseKey TEXT, gamePieceTypeId INTEGER, value TEXT);
            CREATE TABLE GameTimes (releaseKey TEXT, minutesInGame INTEGER);
            INSERT INTO GamePieceTypes VALUES (1, 'title'), (2, 'originalImages');
            INSERT INTO LibraryReleases VALUES (1,1,'gog_100'), (2,1,'gog_200');
            INSERT INTO LicensedReleases VALUES (1,1), (2,1);
            INSERT INTO GamePieces VALUES ('gog_100', 1, '{"title":"Kite and Cairn"}'), ('gog_200', 1, '{"title":"Upright Only"}'),
                ('gog_100', 2, '{"background":"https://images.gog.com/wide.webp","verticalCover":"https://images.gog.com/tall.webp"}'),
                ('gog_200', 2, '{"background":"http://images.gog.com/insecure.webp","verticalCover":"https://images.gog.com/upright.webp"}');
            """;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task Launcher_art_is_found_by_id_or_title_and_only_at_the_stores_own_hosts()
    {
        Launchers();
        var reads = 0;
        var source = new LauncherArtworkSource(() => { reads++; return LauncherReader.ReadAsync(Paths); });

        await source.PrepareAsync([Copy("Steam", "10", "Anything")], default);
        Assert.Equal(0, reads);

        await source.PrepareAsync([Copy("GOG", "100", "Kite and Cairn")], default);
        string? At(string platform, string product, string title) => source.Locate(Copy(platform, product, title))?.AbsoluteUri;
        Assert.Equal("https://cdn1.epicgames.com/wide.jpg?w=640&resize=1&quality=medium", At(LauncherReader.Epic, "app-lantern", "Renamed"));
        Assert.Equal("https://cdn1.epicgames.com/wide.jpg?w=640&resize=1&quality=medium", At(LauncherReader.Epic, "manual:1", "lantern deep!"));
        Assert.Null(At(LauncherReader.Epic, "b", "Moth Harbour"));
        Assert.Equal("https://images.gog.com/wide.webp", At("GOG", "100", "Kite and Cairn"));
        Assert.Equal("https://images.gog.com/upright.webp", At("GOG", "200", "Upright Only"));
        Assert.Null(At("Another Store", "100", "Kite and Cairn"));
    }

    [Fact]
    public void Titles_cannot_break_out_of_the_cover_query_and_the_best_known_match_wins()
    {
        Assert.EndsWith("""where name ~ "Say Cheese; limit 1;" | name ~ "Ember"; limit 500;""",
            IgdbMetadata.CoversQuery(["Say \"Cheese\"; limit 1;\\", "Ember™"]));

        var covers = IgdbMetadata.ParseCovers("""
            [{"name":"Ember","total_rating_count":2,"cover":{"image_id":"co1"}},
             {"name":"Ember","total_rating_count":90,"screenshots":[{"image_id":"sc1"}],"cover":{"image_id":"co2"}},
             {"name":"Slate","artworks":[{"image_id":"../x"}],"cover":{"image_id":"co3"}}]
            """);
        Assert.Equal("https://images.igdb.com/igdb/image/upload/t_screenshot_big/sc1.jpg", covers["EMBER"].AbsoluteUri);
        Assert.Equal("https://images.igdb.com/igdb/image/upload/t_screenshot_big/co3.jpg", covers["SLATE"].AbsoluteUri);
    }

    [Fact]
    public async Task A_game_no_platform_has_art_for_is_looked_up_by_title()
    {
        var requests = new List<string>();
        using var client = new HttpClient(new StubHandler(request =>
        {
            var address = request.RequestUri!.AbsoluteUri;
            requests.Add(address);
            var body = address.Contains("oauth2", StringComparison.Ordinal) ? """{"access_token":"t","expires_in":5000000}"""
                : address.EndsWith("/games", StringComparison.Ordinal) ? """[{"name":"Ember","cover":{"image_id":"co9"}}]"""
                : "picture";
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }));
        var vault = new InMemoryVault();
        var (database, _) = await Database.OpenAsync(Path.Combine(_root, "library.db"));
        var store = new SqliteLibraryStore(database, TimeProvider.System);
        using var library = new LibraryState(store, TimeProvider.System);
        var import = new ManualImportService(store, library);
        await import.CommitAsync(await import.PreviewAsync([new ManualCopyEntry("Ember", "Cartridge", null, OwnershipNature.Owned, null, null, LifecycleState.Unknown, false)]));
        var service = new ArtworkService(new ArtworkCache(Path.Combine(_root, "covers"), client), [new SteamArtworkSource()], store, library,
            new ActivityCenter(TimeProvider.System, new NullLogger()), TimeProvider.System, new IgdbMetadata(client, vault, TimeProvider.System));

        // Without IGDB connected, nothing is sent anywhere.
        await service.FetchMissingAsync();
        Assert.Empty(requests);

        await vault.StoreAsync(IgdbCredentials.ClientIdReference, "test-client", default);
        await vault.StoreAsync(IgdbCredentials.SecretReference, "test-secret", default);
        await service.FetchMissingAsync();

        Assert.NotNull(service.PathFor(Assert.Single(library.Current.Entries)));
        Assert.Contains("https://images.igdb.com/igdb/image/upload/t_screenshot_big/co9.jpg", requests);
        SqliteConnection.ClearAllPools();
    }

    [Fact]
    public async Task A_game_added_while_covers_are_being_fetched_still_gets_one()
    {
        using var downloading = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var client = new HttpClient(new StubHandler(_ =>
        {
            downloading.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("picture") };
        }));
        var (database, _) = await Database.OpenAsync(Path.Combine(_root, "library.db"));
        var store = new SqliteLibraryStore(database, TimeProvider.System);
        using var library = new LibraryState(store, TimeProvider.System);
        var import = new ManualImportService(store, library);
        async Task Add(string title, string app)
            => await import.CommitAsync(await import.PreviewAsync([new ManualCopyEntry(title, "Steam", app, OwnershipNature.Owned, null, null, LifecycleState.Unknown, false)]));
        var service = new ArtworkService(new ArtworkCache(Path.Combine(_root, "covers"), client), [new SteamArtworkSource()], store, library,
            new ActivityCenter(TimeProvider.System, new NullLogger()), TimeProvider.System);

        await Add("First", "10");
        var running = service.FetchMissingAsync();
        Assert.True(downloading.Wait(TimeSpan.FromSeconds(10)));
        await Add("Late", "20");
        var again = service.FetchMissingAsync();
        release.Set();
        await Task.WhenAll(running, again);

        Assert.All(library.Current.Entries, entry => Assert.NotNull(service.PathFor(entry)));
        Assert.Equal(2, library.Current.Entries.Count);
        SqliteConnection.ClearAllPools();
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
