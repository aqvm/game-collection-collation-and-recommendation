using System.Text;
using GameLibrary.Infrastructure.Launchers;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Persistence;

/// <summary>Reading the launchers' files, built here from invented games in the shapes seen on a real computer.</summary>
public sealed class LauncherReaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));

    private LauncherPaths Paths => new(Path.Combine(_root, "local"), Path.Combine(_root, "common"));

    private static string Item(string id, string title, string app, string categories, string extra = "")
        => $$"""{"id":"{{id}}","title":"{{title}}","releaseInfo":[{"appId":"{{app}}"}],"categories":[{{categories}}]{{extra}}}""";

    private const string Game = """{"path":"games"},{"path":"applications"}""";

    private static string[] Items =>
    [
        Item("c1", "Lantern Deep", "app-lantern", Game),
        Item("c2", "Moth Harbour", "app-moth", Game),
        Item("c3", "Moth Harbour: Night Tides", "app-tides", Game + """,{"path":"addons"}""", ""","mainGameItem":{"id":"c2"}"""),
        Item("c4", "Some Engine", "app-engine", """{"path":"engines"}"""),
    ];

    private static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private void Galaxy()
    {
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
            INSERT INTO GamePieceTypes VALUES (1, 'originalTitle'), (2, 'title');
            INSERT INTO LibraryReleases VALUES (1,1,'gog_100'), (2,1,'epic_app-lantern'), (3,1,'steam_5'), (4,1,'gog_200'), (5,1,'gog_300'), (6,1,'epic_app-old');
            INSERT INTO LicensedReleases VALUES (1,1), (2,1), (3,1), (4,1), (5,0), (6,1);
            INSERT INTO ReleaseProperties VALUES ('gog_200', 1, 1);
            INSERT INTO GamePieces VALUES ('gog_100', 1, '{"title":"Old Name"}'), ('gog_100', 2, '{"title":"Kite and Cairn"}'),
                ('epic_app-lantern', 1, '{"title":"Lantern Deep"}'), ('steam_5', 1, '{"title":"Steam Only"}'),
                ('gog_200', 1, '{"title":"A Season Pass"}'), ('gog_300', 1, '{"title":"Not Owned"}'), ('epic_app-old', 1, '{"title":"Moth Harbour"}');
            INSERT INTO GameTimes VALUES ('gog_100', 0), ('epic_app-lantern', 90);
            """;
        command.ExecuteNonQuery();
    }

    [Fact]
    public async Task Both_launchers_give_one_list_of_base_games_the_person_owns()
    {
        var entries = string.Join(",", Items.Select((item, index) => "\"k" + index + "\":{\"item\":" + item + "}"));
        Write(Paths.EpicCatalog, "{\"schemaVersion\":1,\"items\":{" + entries + "}}");
        Galaxy();

        var sources = await LauncherReader.ReadAsync(Paths);
        Assert.All(sources, source => Assert.Null(source.Problem));
        var games = LauncherReader.Combine(sources);

        Assert.Equal(
            [("GOG", "100", "Kite and Cairn", null), ("Epic Games Store", "app-lantern", "Lantern Deep", 90), ("Epic Games Store", "app-moth", "Moth Harbour", (int?)null)],
            games.Select(game => (game.Platform, game.ProductId, game.Title, game.PlaytimeMinutes)));
    }

    [Fact]
    public async Task The_older_Epic_launcher_is_read_too()
    {
        Write(Paths.EpicOldCatalog, Convert.ToBase64String(Encoding.UTF8.GetBytes($"[{string.Join(",", Items)}]")));
        var source = Assert.Single(await LauncherReader.ReadAsync(Paths));
        Assert.Equal(["Lantern Deep", "Moth Harbour"], source.Games.Select(game => game.Title));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{\"items\":[]}")]
    [InlineData("{\"items\":{\"a\":{\"item\":{\"name\":\"reshaped\"}}}}")]
    public async Task A_reshaped_file_is_reported_rather_than_guessed_at(string text)
    {
        Write(Paths.EpicCatalog, text);
        Write(Paths.GalaxyDatabase, "not a database, only words that go on long enough to be read as a page");
        var sources = await LauncherReader.ReadAsync(Paths);
        Assert.Equal(2, sources.Count);
        Assert.All(sources, source => Assert.NotNull(source.Problem));
        Assert.Empty(LauncherReader.Combine(sources));
    }

    [Fact]
    public async Task No_launcher_means_no_sources() => Assert.Empty(await LauncherReader.ReadAsync(Paths));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
