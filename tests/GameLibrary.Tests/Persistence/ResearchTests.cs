using GameLibrary.Application.Activity;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Tests.Support;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Persistence;

public sealed class ResearchTests
{
    private static readonly ResearchOptions Immediate = new() { PauseBetweenRequests = TimeSpan.Zero, LongestWait = TimeSpan.Zero };

    private static GameEvidence Evidence(GameId game, EvidenceSource source, DateTimeOffset at, params string[] tags)
        => new(game, source, at, [.. tags.Select((tag, index) => new WeightedTag(tag, 1 - index * 0.1))], Reference: "https://example.invalid/" + game);

    [Fact]
    public async Task A_version_8_library_gains_research_tables_after_a_backup()
    {
        await using var library = await TestLibrary.CreateAsync();
        var path = Path.Combine(library.Directory, "upgrade.db");
        await Database.OpenAsync(path);
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync("DROP TABLE evidence; DROP TABLE research_attempt; DROP TABLE trait_override; DROP TABLE trait_override_history; DROP TABLE recommendation; DROP TABLE never_recommend; DROP TABLE tag_meaning; DROP TABLE dlc; DROP TABLE dlc_check; DROP TABLE dlc_choice; DROP TABLE insight_seen; PRAGMA user_version = 8;");
        }

        var (_, report) = await Database.OpenAsync(path);

        Assert.Equal((8, Schema.Version), (report.FromVersion, report.ToVersion));
        Assert.True(File.Exists(report.BackupPath));
        await using var check = new SqliteConnection($"Data Source={path};Pooling=False");
        await check.OpenAsync();
        Assert.Equal(4, await check.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name IN ('evidence', 'research_attempt', 'trait_override', 'trait_override_history');"));
    }

    [Fact]
    public async Task Evidence_attempts_and_corrections_survive_a_reload_and_feed_the_view()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Hearthfield", 0, null));
        var game = library.View.Entries.Single().Id;
        var now = library.Clock.GetUtcNow();
        var timed = Evidence(game, EvidenceSource.Igdb, now, "Farming Sim") with { TimeToBeat = new TimeToBeat(30, 80, 120) };

        await library.Store.SaveResearchAsync(
            [Evidence(game, EvidenceSource.SteamTags, now, "Cozy", "Relaxing", "Farming Sim"), timed],
            [new ResearchAttempt(game, EvidenceSource.SteamTags, now, ResearchOutcome.Found), new ResearchAttempt(game, EvidenceSource.Wikidata, now, ResearchOutcome.NotFound)],
            default);
        await library.Store.SetTraitOverrideAsync(game, Trait.Intensity, 0.4, now, default);
        var entry = (await library.State.RefreshAsync())[game];

        Assert.Equal([EvidenceSource.SteamTags, EvidenceSource.Igdb], entry.Evidence.Select(item => item.Source));
        Assert.Equal(["Cozy", "Relaxing", "Farming Sim"], entry.Evidence[0].Tags.Select(tag => tag.Name));
        Assert.Equal(new TimeToBeat(30, 80, 120), entry.Evidence[1].TimeToBeat);
        Assert.Equal(2, entry.Research.Count);
        Assert.True(entry.Trait(Trait.Thinking).Value > 0.8, "Cozy, relaxing farming reads as vibing.");
        Assert.Equal(0.4, entry.Trait(Trait.Intensity).Effective);
        Assert.True(entry.Trait(Trait.Intensity).Value < 0.2, "The researched value is kept beside the correction.");
    }

    [Fact]
    public async Task Newer_evidence_replaces_older_from_the_same_source_and_corrections_keep_their_history()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Game", 0, null));
        var game = library.View.Entries.Single().Id;
        var now = library.Clock.GetUtcNow();

        await library.Store.SaveResearchAsync([Evidence(game, EvidenceSource.SteamTags, now, "Horror")], [], default);
        await library.Store.SaveResearchAsync([Evidence(game, EvidenceSource.SteamTags, now.AddDays(1), "Cozy")], [], default);
        await library.Store.SetTraitOverrideAsync(game, Trait.Session, 0.9, now, default);
        await library.Store.SetTraitOverrideAsync(game, Trait.Session, null, now.AddHours(1), default);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => library.Store.SetTraitOverrideAsync(game, Trait.Session, 1.5, now, default));
        var entry = (await library.State.RefreshAsync())[game];

        Assert.Equal("Cozy", Assert.Single(Assert.Single(entry.Evidence).Tags).Name);
        Assert.False(entry.Trait(Trait.Session).IsOverridden);
        await using var connection = new SqliteConnection($"Data Source={Path.Combine(library.Directory, "library.db")};Pooling=False");
        await connection.OpenAsync();
        Assert.Equal(2, await connection.ScalarAsync("SELECT count(*) FROM trait_override_history;"));
    }

    [Fact]
    public async Task Research_goes_in_backlog_order_records_what_each_source_knew_and_does_not_repeat_itself()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(
            new ObservedCopy("1", "Known", 0, null),
            new ObservedCopy("2", "Obscure", 0, null),
            new ObservedCopy("3", "Playing now", 600, library.Clock.GetUtcNow().AddDays(-1)));
        var source = new FakeSource(EvidenceSource.SteamTags, batchSize: 2, knows: ["1", "3"]);
        var research = new ResearchService([source], library.Store, library.State, library.Activity, library.Clock, Immediate);

        var first = await research.RunAsync();
        var second = await research.RunAsync();

        Assert.Equal(ActivityState.Completed, first.State);
        Assert.Equal(["3", "1", "2"], source.Asked.SelectMany(batch => batch));
        Assert.Equal([2, 1], source.Asked.Select(batch => batch.Count));
        Assert.Equal("Found evidence for 2 of 3 games; the rest are not described by these sources yet.", first.Detail);
        Assert.Equal("Every game is up to date.", second.Detail);
        Assert.Equal(ResearchOutcome.NotFound, library.View.Entries.Single(entry => entry.Title == "Obscure").Research.Single().Outcome);

        library.Clock.Advance(TimeSpan.FromDays(91));
        await research.RunAsync();
        Assert.Equal(6, source.Asked.SelectMany(batch => batch).Count());
    }

    [Fact]
    public async Task A_busy_source_is_waited_for_once_and_an_unreachable_one_is_retried_the_next_day()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("1", "Game", 0, null));
        var busyOnce = new FakeSource(EvidenceSource.SteamTags, batchSize: 50, knows: ["1"]) { Failures = new Queue<Exception>([new SourceBusyException(TimeSpan.FromSeconds(5))]) };
        var down = new FakeSource(EvidenceSource.Wikidata, batchSize: 50, knows: ["1"]) { Failures = new Queue<Exception>([new HttpRequestException("offline")]) };
        var research = new ResearchService([busyOnce, down], library.Store, library.State, library.Activity, library.Clock, Immediate with { FailuresBeforeGivingUp = 1 });

        var status = await research.RunAsync();

        Assert.Equal(2, busyOnce.Asked.Count);
        Assert.EndsWith("Wikidata could not be reached and will be tried again later.", status.Detail, StringComparison.Ordinal);
        var attempts = library.View.Entries.Single().Research;
        Assert.Equal(ResearchOutcome.Found, attempts.Single(attempt => attempt.Source == EvidenceSource.SteamTags).Outcome);
        Assert.Equal(ResearchOutcome.Failed, attempts.Single(attempt => attempt.Source == EvidenceSource.Wikidata).Outcome);

        Assert.Equal("Every game is up to date.", (await research.RunAsync()).Detail);
        library.Clock.Advance(TimeSpan.FromDays(1));
        await research.RunAsync();
        Assert.Equal(2, down.Asked.Count);
    }

    [Fact]
    public async Task Excluded_games_are_never_researched()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("1", "Kept", 0, null), new ObservedCopy("2", "Excluded", 0, null));
        await library.Curation.SendToPurgatoryAsync([library.View.Entries.Single(entry => entry.Title == "Excluded").Id]);
        var source = new FakeSource(EvidenceSource.SteamTags, batchSize: 50, knows: ["1", "2"]);

        await new ResearchService([source], library.Store, library.State, library.Activity, library.Clock, Immediate).RunAsync();

        Assert.Equal(["1"], source.Asked.Single());
    }

    [Fact]
    public async Task A_correction_is_undoable_back_to_whatever_came_before_it()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("1", "Game", 0, null));
        var game = library.View.Entries.Single().Id;
        var research = new ResearchService([], library.Store, library.State, library.Activity, library.Clock, Immediate);

        var first = await research.CorrectAsync(game, Trait.Thinking, 0.2);
        var second = await research.CorrectAsync(game, Trait.Thinking, 0.7);
        Assert.Equal(0.7, library.View[game].Trait(Trait.Thinking).Override);
        Assert.Equal("Correction saved for Game.", second.Description);

        await second.Undo!(default);
        Assert.Equal(0.2, library.View[game].Trait(Trait.Thinking).Override);

        var reset = await research.CorrectAsync(game, Trait.Thinking, null);
        Assert.Equal("Game now uses the researched value.", reset.Description);
        Assert.False(library.View[game].Trait(Trait.Thinking).IsOverridden);
        await reset.Undo!(default);
        Assert.Equal(0.2, library.View[game].Trait(Trait.Thinking).Override);

        await first.Undo!(default);
        Assert.False(library.View[game].Trait(Trait.Thinking).IsOverridden);
    }

    [Fact]
    public async Task A_source_that_is_not_ready_is_left_alone_and_a_refusal_is_reported_without_marking_games()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("1", "Game", 0, null));
        var notReady = new FakeSource(EvidenceSource.Igdb, batchSize: 50, knows: ["1"]) { Ready = false };
        var research = new ResearchService([notReady], library.Store, library.State, library.Activity, library.Clock, Immediate);

        Assert.Equal("Every game is up to date.", (await research.RunAsync()).Detail);
        Assert.Empty(notReady.Asked);
        Assert.Empty(library.View.Entries.Single().Research);

        notReady.Ready = true;
        notReady.Failures.Enqueue(new SourceRefusedException("IGDB refused the saved credentials; check them under Connections."));
        var status = await research.RunAsync();

        Assert.EndsWith("IGDB refused the saved credentials; check them under Connections.", status.Detail, StringComparison.Ordinal);
        Assert.Empty(library.View.Entries.Single().Research);
        await research.RunAsync();
        Assert.Equal(ResearchOutcome.Found, library.View.Entries.Single().Research.Single().Outcome);
    }

    /// <summary>A source that knows some Steam app IDs, remembers what it was asked, and can fail on cue.</summary>
    private sealed class FakeSource(EvidenceSource source, int batchSize, IReadOnlyCollection<string> knows) : IMetadataSource
    {
        public List<IReadOnlyList<string>> Asked { get; } = [];

        public Queue<Exception> Failures { get; init; } = new();

        public bool Ready { get; set; } = true;

        public ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Ready);

        public EvidenceSource Source => source;

        public int BatchSize => batchSize;

        public bool CanDescribe(ResearchSubject subject) => subject.Copies.Any(copy => copy.Platform == Platforms.Steam);

        public Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken)
        {
            Asked.Add([.. subjects.Select(subject => subject.Copies[0].Key.ProductId)]);
            if (Failures.TryDequeue(out var failure))
                throw failure;
            IReadOnlyList<GameEvidence> found =
            [
                .. subjects
                    .Where(subject => knows.Contains(subject.Copies[0].Key.ProductId))
                    .Select(subject => new GameEvidence(subject.GameId, source, DateTimeOffset.UnixEpoch, [new WeightedTag("Puzzle", 1)])),
            ];
            return Task.FromResult(found);
        }
    }
}
