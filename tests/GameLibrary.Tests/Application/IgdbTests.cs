using System.Net;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;
using GameLibrary.Infrastructure.Security;
using GameLibrary.Integrations.Igdb;
using GameLibrary.Tests.Support;

namespace GameLibrary.Tests.Application;

public sealed class IgdbTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    // Shaped like IGDB's v4 responses for two public games. 999 is a GOG link whose number collides with a Steam app ID.
    private const string ExternalGames = """
        [{"id":1,"game":72,"uid":"620","external_game_source":1},
         {"id":2,"game":999,"uid":"620","external_game_source":5},
         {"id":3,"game":17000,"uid":"413150","category":1}]
        """;

    private const string Games = """
        [{"id":72,"url":"https://www.igdb.com/games/portal-2",
          "genres":[{"id":9,"name":"Puzzle"},{"id":5,"name":"Shooter"}],
          "themes":[{"id":18,"name":"Science fiction"}],
          "player_perspectives":[{"id":1,"name":"First person"}],
          "game_modes":[{"id":1,"name":"Single player"},{"id":3,"name":"Co-operative"}],
          "keywords":[{"id":1,"name":"portal"},{"id":2,"name":"puzzle"}]},
         {"id":17000,"url":"https://www.igdb.com/games/stardew-valley",
          "genres":[{"id":12,"name":"Role-playing (RPG)"},{"id":13,"name":"Simulator"}],
          "themes":[{"id":38,"name":"Sandbox"}]}]
        """;

    private const string TimesToBeat = """
        [{"id":5,"game_id":72,"hastily":25200,"normally":32400,"completely":75600,"count":120},
         {"id":6,"game_id":17000,"normally":190800,"completely":540000,"count":80}]
        """;

    private const string Token = """{"access_token":"test-access-token","expires_in":5000000,"token_type":"bearer"}""";

    private static ResearchSubject Subject(string appId, string title = "Game")
    {
        var id = GameId.New();
        return new ResearchSubject(id, title, [new PlatformCopy(new CopyKey(Platforms.Steam, appId), id, title, OwnershipNature.Owned, CopyOrigin.Observed, 0, "Test", Now)]);
    }

    private static async Task<InMemoryVault> ConnectedVaultAsync()
    {
        var vault = new InMemoryVault();
        await vault.StoreAsync(IgdbCredentials.ClientIdReference, "test-client", default);
        await vault.StoreAsync(IgdbCredentials.SecretReference, "test-secret", default);
        return vault;
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    [Fact]
    public void Only_steam_links_are_kept_from_the_lookup()
    {
        Assert.Equal([("620", 72L), ("413150", 17000L)], IgdbMetadata.ParseExternalGames(ExternalGames));
    }

    [Fact]
    public void Descriptors_become_weighted_tags_and_times_become_hours()
    {
        var portal = IgdbMetadata.ParseGames(Games)[0];
        var times = IgdbMetadata.ParseTimesToBeat(TimesToBeat);

        Assert.Equal("https://www.igdb.com/games/portal-2", portal.Url);
        Assert.Equal(1.0, portal.Tags.Single(tag => tag.Name == "Puzzle").Strength);
        Assert.Equal(0.8, portal.Tags.Single(tag => tag.Name == "Science fiction").Strength);
        Assert.Equal(0.4, portal.Tags.Single(tag => tag.Name == "Portal").Strength);
        Assert.Single(portal.Tags, tag => tag.Name.Equals("Puzzle", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(new TimeToBeat(9, 21, 120), times.Single(time => time.IgdbId == 72).Time);
    }

    [Fact]
    public async Task Research_logs_in_once_and_asks_three_questions_per_batch_with_the_secret_kept_out_of_urls()
    {
        var requests = new List<(Uri Uri, string Body, string? ClientId, string? Authorization)>();
        using var client = new HttpClient(new StubHandler(request =>
        {
            var body = request.Content?.ReadAsStringAsync().Result ?? string.Empty;
            requests.Add((request.RequestUri!, body, request.Headers.TryGetValues("Client-ID", out var id) ? id.Single() : null, request.Headers.Authorization?.ToString()));
            return Json(request.RequestUri!.AbsolutePath switch
            {
                "/oauth2/token" => Token,
                "/v4/external_games" => ExternalGames,
                "/v4/games" => Games,
                "/v4/game_time_to_beats" => TimesToBeat,
                var other => throw new InvalidOperationException(other),
            });
        }));
        var source = new IgdbMetadata(client, await ConnectedVaultAsync(), TimeProvider.System);
        var portal = Subject("620", "Portal 2");
        var stardew = Subject("413150", "Stardew Valley");
        var unknown = Subject("1");

        Assert.True(await source.IsReadyAsync(default));
        var evidence = await source.DescribeAsync([portal, stardew, unknown], default);
        await source.DescribeAsync([portal], default);

        Assert.Equal([portal.GameId, stardew.GameId], evidence.Select(item => item.GameId));
        var found = evidence[0];
        Assert.Equal(EvidenceSource.Igdb, found.Source);
        Assert.Equal(new TimeToBeat(9, 21, 120), found.TimeToBeat);
        Assert.Equal("https://www.igdb.com/games/portal-2", found.Reference);

        Assert.Single(requests, request => request.Uri.AbsolutePath == "/oauth2/token");
        Assert.Contains("client_secret=test-secret", requests[0].Body, StringComparison.Ordinal);
        Assert.All(requests, request => Assert.DoesNotContain("test-secret", request.Uri.ToString(), StringComparison.Ordinal));
        var queries = requests.Skip(1).ToList();
        Assert.Equal(6, queries.Count);
        Assert.All(queries, request => Assert.Equal(("test-client", "Bearer test-access-token"), (request.ClientId, request.Authorization)));
        Assert.Contains("where uid = (\"620\",\"413150\",\"1\")", queries[0].Body, StringComparison.Ordinal);
        Assert.Contains("where id = (72,17000)", queries[1].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_credentials_it_is_not_ready_and_rejected_credentials_are_a_refusal()
    {
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)));

        Assert.False(await new IgdbMetadata(client, new InMemoryVault(), TimeProvider.System).IsReadyAsync(default));
        var connected = new IgdbMetadata(client, await ConnectedVaultAsync(), TimeProvider.System);
        var refused = await Assert.ThrowsAsync<SourceRefusedException>(() => connected.DescribeAsync([Subject("620")], default));
        Assert.Contains("Connections", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_rejected_login_is_never_saved()
    {
        await using var library = await TestLibrary.CreateAsync();
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.BadRequest)));
        var vault = new InMemoryVault();
        var connection = new IgdbConnection(vault, library.Store, library.State, library.Activity, new IgdbMetadata(client, vault, TimeProvider.System).VerifyAsync);

        await Assert.ThrowsAsync<IgdbCredentialsRejectedException>(() => connection.ConnectAsync("id", "wrong"));

        Assert.False((await connection.GetStatusAsync()).IsConnected);
        Assert.Null(await vault.GetAsync(IgdbCredentials.SecretReference, default));
    }

    [Fact]
    public async Task Disconnecting_forgets_the_credentials_and_everything_igdb_said()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("620", "Portal 2", 0, null));
        var game = library.View.Entries.Single().Id;
        var vault = new InMemoryVault();
        var connection = new IgdbConnection(vault, library.Store, library.State, library.Activity, (_, _) => Task.CompletedTask);
        await connection.ConnectAsync(" test-client-1234 ", "secret");
        await library.Store.SaveResearchAsync(
            [new GameEvidence(game, EvidenceSource.Igdb, Now, [new WeightedTag("Puzzle", 1)]), new GameEvidence(game, EvidenceSource.SteamTags, Now, [new WeightedTag("Puzzle", 1)])],
            [new ResearchAttempt(game, EvidenceSource.Igdb, Now, ResearchOutcome.Found)],
            default);
        await library.State.RefreshAsync();
        Assert.Equal(new IgdbStatus(true, "…1234", 1), await connection.GetStatusAsync());

        await connection.DisconnectAsync();

        Assert.False((await connection.GetStatusAsync()).IsConnected);
        var entry = library.View[game];
        Assert.Equal([EvidenceSource.SteamTags], entry.Evidence.Select(item => item.Source));
        Assert.Empty(entry.Research);
    }

    [Fact]
    public async Task Disconnecting_while_igdb_is_answering_leaves_nothing_behind()
    {
        await using var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("620", "Portal 2", 0, null));
        var source = new SlowSource();
        var research = new ResearchService([source], library.Store, library.State, library.Activity, library.Clock, new ResearchOptions { PauseBetweenRequests = TimeSpan.Zero });
        var connection = new IgdbConnection(new InMemoryVault(), library.Store, library.State, library.Activity, (_, _) => Task.CompletedTask);

        var running = research.RunAsync();
        await source.Asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var disconnecting = connection.DisconnectAsync();
        // The answer arrives whatever happens, as it would if it were already on the wire.
        source.Answer.SetResult();
        await disconnecting;
        await running;

        var entry = (await library.State.RefreshAsync()).Entries.Single();
        Assert.Empty(entry.Evidence);
        Assert.Empty(entry.Research);
    }

    /// <summary>Answers only when told to, and ignores cancellation.</summary>
    private sealed class SlowSource : IMetadataSource
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public EvidenceSource Source => EvidenceSource.Igdb;

        public int BatchSize => 50;

        public ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken) => ValueTask.FromResult(true);

        public bool CanDescribe(ResearchSubject subject) => true;

        public async Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken)
        {
            Asked.SetResult();
            await Answer.Task;
            return [.. subjects.Select(subject => new GameEvidence(subject.GameId, Source, Now, [new WeightedTag("Puzzle", 1)]))];
        }
    }

    [Fact]
    public void Igdb_names_are_understood_and_a_measured_time_settles_commitment()
    {
        var stardew = IgdbMetadata.ParseGames(Games)[1];
        var time = IgdbMetadata.ParseTimesToBeat(TimesToBeat).Single(entry => entry.IgdbId == 17000).Time;
        var evidence = new GameEvidence(GameId.New(), EvidenceSource.Igdb, Now, stardew.Tags, time);

        Assert.Equal(["RPG", "Simulation", "Sandbox"], TraitPolicy.TagsOf([evidence]).Select(tag => tag.Name));
        var game = new Game(evidence.GameId, "Stardew Valley", new Lifecycle(LifecycleState.Unplayed, Provenance.Default, Now), false, Now.AddYears(-1));
        var commitment = TraitPolicy.Assess(new TraitFacts(game, [], [evidence]), TasteProfile.Empty, Now).Single(trait => trait.Trait == Trait.Commitment);

        Assert.True(commitment.Value > 0.7, $"A 53-hour game reads as a long commitment, not {commitment.Value:0.00}.");
        Assert.True(commitment.Confidence >= 0.7);
        Assert.Contains(commitment.Reasons, reason => reason.Description.StartsWith("About 53 h", StringComparison.Ordinal));
    }
}
