using GameLibrary.Application.Dlc;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Integrations.Igdb;
using GameLibrary.Integrations.Steam;
using GameLibrary.Tests.Support;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Persistence;

public sealed class DlcTests : IDisposable
{
    private readonly string _steam = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_steam)) Directory.Delete(_steam, recursive: true);
    }

    private sealed class Listed(params DlcItem[] items) : IDlcSource
    {
        public Task<IReadOnlyList<DlcItem>> FetchAsync(string appId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<DlcItem>>(items);
    }

    private static DlcItem Story(string id, string name) => new(id, name, "", false, 999, null, false);

    [Fact]
    public async Task What_the_person_said_survives_a_fresh_check_and_can_be_undone()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Harbour", 60, null));
        var dlc = new DlcService(new Listed(Story("11", "First Story Pack"), Story("12", "Second Story Pack")), library.Store, library.State, library.Clock);
        await dlc.CheckAsync("10");

        await dlc.SetOwnedAsync(["11"], true, "Ticked");
        var refused = await dlc.SetOwnedAsync(["12"], false, "Refused");
        await dlc.SetKindAsync("12", DlcKind.Cosmetic, "Judged");
        await dlc.CheckAsync("10");

        var lines = library.Entry("Harbour").Dlc!.Lines;
        Assert.True(lines.Single(line => line.Item.Id == "11").Owned);
        Assert.Equal((false, DlcKind.Cosmetic), (lines.Single(line => line.Item.Id == "12").Owned, lines.Single(line => line.Item.Id == "12").Kind));

        await refused.Undo!(default);
        Assert.Null(library.Entry("Harbour").Dlc!.Lines.Single(line => line.Item.Id == "12").Owned);
    }

    /// <summary>Answers for each game as told: items, or whatever failure was queued for it.</summary>
    private sealed class Scripted : IDlcSource
    {
        public List<string> Asked { get; } = [];

        public Dictionary<string, Queue<Exception>> Failures { get; } = [];

        public Task<IReadOnlyList<DlcItem>> FetchAsync(string appId, CancellationToken cancellationToken)
        {
            Asked.Add(appId);
            return Failures.TryGetValue(appId, out var queued) && queued.TryDequeue(out var failure)
                ? Task.FromException<IReadOnlyList<DlcItem>>(failure)
                : Task.FromResult<IReadOnlyList<DlcItem>>([Story($"{appId}1", "Winter")]);
        }
    }

    private sealed class Second(params string[] expansions) : IDlcExpansions
    {
        public bool Fails { get; set; }

        public bool Connected { get; set; } = true;

        /// <summary>Runs while an answer is on its way, as the person disconnecting would.</summary>
        public Func<Task>? Meanwhile { get; set; }

        public ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Connected);

        public async Task<IReadOnlySet<string>> FindExpansionsAsync(IReadOnlyCollection<string> dlcIds, CancellationToken cancellationToken)
        {
            if (Meanwhile is { } meanwhile) await meanwhile();
            return Fails ? throw new HttpRequestException("down") : expansions.ToHashSet();
        }
    }

    private static readonly DlcRefreshOptions NoWaits = new() { PauseBetweenGames = TimeSpan.Zero, BusyWait = TimeSpan.Zero };

    private static DlcService Refreshing(TestLibrary library, IDlcSource source)
        => new(source, library.Store, library.State, library.Clock, activity: library.Activity, options: NoWaits);

    [Fact]
    public async Task A_round_asks_about_each_game_once_a_month_and_waits_out_a_busy_store()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Alpha", 0, null), new ObservedCopy("20", "Beta", 0, null), new ObservedCopy("30", "Gamma", 0, null));
        var source = new Scripted();
        source.Failures["10"] = new([new SourceBusyException("busy")]);
        source.Failures["20"] = new([new DlcUnlistedException()]);
        var dlc = Refreshing(library, source);

        var outcome = await dlc.RefreshAllAsync();

        Assert.Equal("Checked 2 of 3 games for DLC; the store does not list the rest.", outcome.Detail);
        Assert.Equal(["10", "10", "20", "30"], source.Asked.Order());
        Assert.NotNull(library.Entry("Alpha").Dlc);
        Assert.Null(library.Entry("Beta").Dlc);
        Assert.Empty(dlc.Due(library.View));

        library.Clock.Advance(TimeSpan.FromDays(31));
        Assert.Equal(["10", "30"], dlc.Due(library.View).Order());
    }

    [Fact]
    public async Task A_store_that_keeps_failing_is_left_alone()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync([.. Enumerable.Range(1, 6).Select(number => new ObservedCopy($"{number}", $"Game {number}", 0, null))]);
        var source = new Scripted();
        for (var number = 1; number <= 6; number++)
            source.Failures[$"{number}"] = new([new HttpRequestException("down")]);

        await Refreshing(library, source).RefreshAllAsync();

        Assert.Equal(3, source.Asked.Count);
    }

    [Fact]
    public async Task A_second_opinion_marks_expansions_and_is_kept_when_it_cannot_be_asked()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Harbour", 60, null));
        var second = new Second("11");
        var dlc = new DlcService(new Listed(Story("11", "Winter"), Story("12", "Summer")), library.Store, library.State, library.Clock, second);

        await dlc.CheckAsync("10");
        second.Fails = true;
        await dlc.CheckAsync("10");

        var lines = library.Entry("Harbour").Dlc!.Lines;
        Assert.Equal((DlcKind.Gameplay, "IGDB lists it as an expansion"), (lines.Single(line => line.Item.Id == "11").Kind, lines.Single(line => line.Item.Id == "11").Reason));
        Assert.Equal(DlcKind.Unsure, lines.Single(line => line.Item.Id == "12").Kind);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disconnecting_IGDB_forgets_its_expansions_even_from_a_check_under_way(bool duringACheck)
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Harbour", 60, null));
        var second = new Second("11");
        var dlc = new DlcService(new Listed(Story("11", "Winter")), library.Store, library.State, library.Clock, second);
        async Task DisconnectAsync()
        {
            second.Connected = false;
            await library.Store.DeleteResearchAsync(EvidenceSource.Igdb, default);
            await library.State.RefreshAsync();
        }

        await dlc.CheckAsync("10");
        if (duringACheck)
            second.Meanwhile = DisconnectAsync;
        else
            await DisconnectAsync();
        await dlc.CheckAsync("10");

        Assert.False(Assert.Single(library.Entry("Harbour").Dlc!.Lines).Item.IsListedExpansion);
    }

    [Fact]
    public async Task Undoing_an_earlier_answer_keeps_what_was_said_since()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Harbour", 60, null));
        var dlc = new DlcService(new Listed(Story("11", "Winter")), library.Store, library.State, library.Clock);
        await dlc.CheckAsync("10");

        var refused = await dlc.SetOwnedAsync(["11"], false, "Refused");
        var judged = await dlc.SetKindAsync("11", DlcKind.Cosmetic, "Judged");
        await refused.Undo!(default);

        var line = Assert.Single(library.Entry("Harbour").Dlc!.Lines);
        Assert.Equal((null, DlcKind.Cosmetic), (line.Owned, line.Kind));

        await dlc.SetOwnedAsync(["11"], true, "Ticked");
        await judged.Undo!(default);

        line = Assert.Single(library.Entry("Harbour").Dlc!.Lines);
        Assert.Equal((true, DlcKind.Unsure), (line.Owned, line.Kind));
    }

    [Fact]
    public void Only_expansions_are_taken_from_IGDBs_game_types()
        => Assert.Equal([2L, 3L], IgdbMetadata.ParseExpansions("""[{"id":1,"game_type":1},{"id":2,"game_type":2},{"id":3,"game_type":4},{"id":4}]""").Order());

    [Fact]
    public async Task A_version_12_library_keeps_its_DLC_and_gains_the_second_opinion()
    {
        await using var library = await TestLibrary.CreateAsync();
        var path = Path.Combine(library.Directory, "upgrade.db");
        await Database.OpenAsync(path);
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE insight_seen; ALTER TABLE dlc DROP COLUMN expansion; INSERT INTO dlc_check VALUES ('10', '2026-12-01T00:00:00.0000000+00:00'); "
                + "INSERT INTO dlc (app_id, dlc_id, name, blurb, soundtrack, free, installed) VALUES ('10', '11', 'Winter', '', 0, 0, 0); PRAGMA user_version = 12;";
            await command.ExecuteNonQueryAsync();
        }

        var (database, report) = await Database.OpenAsync(path);

        Assert.Equal((12, Schema.Version), (report.FromVersion, report.ToVersion));
        var item = Assert.Single(Assert.Single((await new SqliteLibraryStore(database, library.Clock).LoadAsync(default)).Dlc).Items);
        Assert.False(item.IsListedExpansion);
    }

    [Fact]
    public async Task Removing_Steam_data_forgets_its_DLC()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Harbour", 60, null));
        var dlc = new DlcService(new Listed(Story("11", "First Story Pack")), library.Store, library.State, library.Clock);
        await dlc.CheckAsync("10");
        await dlc.SetOwnedAsync(["11"], true, "Ticked");

        await library.Store.DeletePlatformDataAsync(Platforms.Steam, default);
        var view = await library.State.RefreshAsync();

        Assert.Empty(view.DlcChoices);
        Assert.Empty((await library.Store.LoadAsync(default)).Dlc);
    }

    [Fact]
    public void Store_answers_give_each_item_its_full_price_date_and_type()
    {
        var ids = SteamStoreDlc.ParseDlcIds("""{"10":{"success":true,"data":{"dlc":[11,12]}}}""", 10);
        var items = SteamStoreDlc.ParseItems("""
            {"response":{"store_items":[
              {"appid":11,"name":"On Sale","type":4,"basic_info":{"short_description":"An expansion."},"release":{"steam_release_date":1500000000},
               "best_purchase_option":{"original_price_in_cents":"2999","final_price_in_cents":"989"}},
              {"appid":12,"name":"Tunes","type":11,"best_purchase_option":{"final_price_in_cents":"499"}},
              {"appid":13,"name":"Withdrawn","type":4}
            ]}}
            """);

        Assert.Equal([11u, 12u], ids);
        Assert.Equal([2999, 499, null], items.Select(item => item.PriceCents));
        Assert.Equal([false, true, false], items.Select(item => item.IsSoundtrack));
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1500000000), items[0].ReleasedAt);
        Assert.Equal("An expansion.", items[0].Blurb);
    }

    [Fact]
    public void Installed_DLC_is_read_from_every_Steam_library_folder()
    {
        var second = Path.Combine(_steam, "elsewhere");
        Directory.CreateDirectory(Path.Combine(_steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(second, "steamapps"));
        File.WriteAllText(Path.Combine(_steam, "steamapps", "libraryfolders.vdf"), $"\"libraryfolders\"\n{{\n \"0\" {{ \"path\" \"{second.Replace(@"\", @"\\", StringComparison.Ordinal)}\" }}\n}}");
        File.WriteAllText(Path.Combine(second, "steamapps", "appmanifest_10.acf"), "\"InstalledDepots\" { \"5\" { \"dlcappid\"\t\t\"11\" } }");

        Assert.Equal(["11"], SteamStoreDlc.Installed(_steam, 10));
        Assert.Empty(SteamStoreDlc.Installed(_steam, 99));
        Assert.Empty(SteamStoreDlc.Installed(null, 10));
    }
}
