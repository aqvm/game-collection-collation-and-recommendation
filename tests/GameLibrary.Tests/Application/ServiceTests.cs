using System.Net;
using System.Text.Json;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Artwork;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Steam;
using GameLibrary.Domain;
using GameLibrary.Infrastructure;
using GameLibrary.Infrastructure.Artwork;
using GameLibrary.Infrastructure.Security;
using GameLibrary.Integrations.Steam;
using GameLibrary.Tests.Support;

namespace GameLibrary.Tests.Application;

public sealed class ActivityCenterTests
{
    [Fact]
    public async Task Activities_report_phases_and_outcomes()
    {
        var center = new ActivityCenter(TimeProvider.System, new NullLogger());
        var seen = new List<ActivityStatus>();
        center.Changed += status => { lock (seen) seen.Add(status); };

        var final = await center.Start("test", "Testing", async progress =>
        {
            progress.Phase("Counting", 3);
            for (var i = 0; i < 3; i++) progress.Advance($"item {i}");
            await Task.Yield();
            return "Counted three.";
        });

        Assert.Equal((ActivityState.Completed, "Counted three."), (final.State, final.Detail));
        lock (seen) Assert.Contains(seen, status => status is { Phase: "Counting", Completed: 3, Total: 3 });
        Assert.False(center.IsRunning("test"));
    }

    [Fact]
    public async Task Failures_and_cancellations_are_outcomes_not_crashes()
    {
        var center = new ActivityCenter(TimeProvider.System, new NullLogger());
        var failed = await center.Start("fail", "Failing", _ => throw new InvalidOperationException("Explained failure."));
        Assert.Equal((ActivityState.Failed, "Explained failure."), (failed.State, failed.Detail));

        var started = new TaskCompletionSource();
        var running = center.Start("slow", "Slow", async progress =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, progress.Cancellation);
            return "Never";
        });
        await started.Task;
        Assert.Same(running, center.Start("slow", "Slow again", _ => Task.FromResult("Duplicate")));
        center.Cancel(center.History.First(status => status.Kind == "slow").Id);
        Assert.Equal(ActivityState.Cancelled, (await running).State);
    }
}

public sealed class SteamServiceTests
{
    [Fact]
    public async Task Connecting_stores_the_key_only_after_steam_accepts_it_and_sync_imports_everything()
    {
        await using var library = await TestLibrary.CreateAsync();
        var vault = new InMemoryVault();
        var api = new FakeSteam();
        var steam = new SteamService(new FakeSteamFactory(api), vault, library.Store, library.Store, library.Curation, library.State, library.Activity, library.Clock);

        api.RejectKey = true;
        await Assert.ThrowsAsync<SteamKeyRejectedException>(() => steam.ConnectAsync("https://steamcommunity.com/id/someone", "bad-key"));
        Assert.Null(await vault.GetAsync(SteamConnection.KeyReference, default));

        api.RejectKey = false;
        await steam.ConnectAsync("https://steamcommunity.com/id/someone", "good-key");
        Assert.True((await steam.GetStatusAsync()).IsConnected);

        var result = await steam.SyncAsync();
        Assert.Equal(ActivityState.Completed, result.State);
        Assert.Contains("2 added", result.Detail, StringComparison.Ordinal);
        Assert.Equal(new AchievementProgress(5, 5), library.Entry("Finished Game").BestAchievements);
        Assert.Equal(LifecycleState.Done, library.Entry("Finished Game").Game.State);
        Assert.Equal(LifecycleState.Unplayed, library.Entry("Untouched Game").Game.State);
        Assert.Equal(1, api.AchievementCalls);

        await steam.SyncAsync();
        Assert.Equal(1, api.AchievementCalls);
        Assert.Equal(ConnectionHealth.Healthy, (await steam.GetStatusAsync()).LastSync!.Health);
    }

    [Fact]
    public async Task A_rejected_key_during_sync_is_explained_and_recorded()
    {
        await using var library = await TestLibrary.CreateAsync();
        var vault = new InMemoryVault();
        var api = new FakeSteam();
        var steam = new SteamService(new FakeSteamFactory(api), vault, library.Store, library.Store, library.Curation, library.State, library.Activity, library.Clock);
        await steam.ConnectAsync("76561190000000000", "key");
        api.RejectKey = true;

        var result = await steam.SyncAsync();
        Assert.Equal(ActivityState.Failed, result.State);
        Assert.Contains("rejected", result.Detail, StringComparison.Ordinal);
        Assert.Equal(ConnectionHealth.Failing, (await steam.GetStatusAsync()).LastSync!.Health);
    }

    [Fact]
    public async Task Disconnecting_during_a_sync_leaves_no_games_behind()
    {
        await using var library = await TestLibrary.CreateAsync();
        var api = new SlowSteam();
        var steam = new SteamService(new FakeSteamFactory(api), new InMemoryVault(), library.Store, library.Store, library.Curation, library.State, library.Activity, library.Clock);
        await steam.ConnectAsync("someone", "key");

        var syncing = steam.SyncAsync();
        await api.Asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var disconnecting = steam.DisconnectAsync(removeKey: true, removeData: true);
        // The answer arrives whatever happens, as it would if it were already on the wire.
        api.Answer.SetResult();
        await disconnecting;
        await syncing;

        Assert.Empty((await library.State.RefreshAsync()).Entries);
        var status = await steam.GetStatusAsync();
        Assert.Null(status.Connection);
        Assert.Null(status.LastSync);
    }

    /// <summary>Reports its games only when told to, and ignores cancellation.</summary>
    private sealed class SlowSteam : ISteamApi
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<string> ResolveProfileAsync(string profile, CancellationToken cancellationToken) => Task.FromResult("76561190000000000");

        public async Task<OwnershipObservation> GetOwnedGamesAsync(string steamId, CancellationToken cancellationToken)
        {
            Asked.SetResult();
            await Answer.Task;
            return new OwnershipObservation(Platforms.Steam, steamId, [new ObservedCopy("1", "Game", 0, null)], DateTimeOffset.UnixEpoch, "{}");
        }

        public Task<AchievementProgress?> GetAchievementsAsync(string steamId, string appId, CancellationToken cancellationToken) => Task.FromResult<AchievementProgress?>(null);
    }

    private sealed class FakeSteamFactory(ISteamApi api) : ISteamApiFactory
    {
        public ISteamApi Create(string apiKey) => api;
    }

    private sealed class FakeSteam : ISteamApi
    {
        public bool RejectKey { get; set; }

        public int AchievementCalls { get; private set; }

        public Task<string> ResolveProfileAsync(string profile, CancellationToken cancellationToken)
            => RejectKey ? throw new SteamKeyRejectedException() : Task.FromResult("76561190000000000");

        public Task<OwnershipObservation> GetOwnedGamesAsync(string steamId, CancellationToken cancellationToken)
            => RejectKey
                ? throw new SteamKeyRejectedException()
                : Task.FromResult(new OwnershipObservation(Platforms.Steam, steamId, [new ObservedCopy("1", "Finished Game", 600, DateTimeOffset.UnixEpoch), new ObservedCopy("2", "Untouched Game", 0, null)], DateTimeOffset.UtcNow, "{}"));

        public Task<AchievementProgress?> GetAchievementsAsync(string steamId, string appId, CancellationToken cancellationToken)
        {
            AchievementCalls++;
            return Task.FromResult<AchievementProgress?>(new AchievementProgress(5, 5));
        }
    }
}

public sealed class SteamParsingTests
{
    [Fact]
    public void The_recorded_owned_games_fixture_parses()
    {
        var payload = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "steam-owned-games.fixture.json"));
        var observation = SteamWebApi.ParseOwnedGames(payload, "1", DateTimeOffset.UnixEpoch);
        Assert.Equal([("10", "Counter-Strike", 30), ("20", "Team Fortress Classic", 0)], observation.Copies.Select(copy => (copy.ProductId, copy.Title, copy.PlaytimeMinutes)));
    }

    [Fact]
    public void Achievements_parse_and_absent_stats_are_null()
    {
        using var some = JsonDocument.Parse("""{"playerstats":{"success":true,"achievements":[{"achieved":1},{"achieved":0}]}}""");
        using var none = JsonDocument.Parse("""{"playerstats":{"success":false}}""");
        Assert.Equal(new AchievementProgress(1, 2), SteamWebApi.ParseAchievements(some.RootElement));
        Assert.Null(SteamWebApi.ParseAchievements(none.RootElement));
    }

    [Fact]
    public async Task Profiles_resolve_without_network_when_they_carry_an_id_and_a_refused_key_is_typed()
    {
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden)));
        var api = new SteamWebApi(client, "key", TimeProvider.System);
        Assert.Equal("76561197960287930", await api.ResolveProfileAsync("https://steamcommunity.com/profiles/76561197960287930", default));
        await Assert.ThrowsAsync<ArgumentException>(() => api.ResolveProfileAsync("https://example.com/id/x", default));
        await Assert.ThrowsAsync<SteamKeyRejectedException>(() => api.GetOwnedGamesAsync("76561197960287930", default));
    }
}

public sealed class ArtworkCacheTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Images_are_cached_once_bounded_and_rejected_when_oversized()
    {
        var requests = 0;
        using var client = new HttpClient(new StubHandler(request =>
        {
            requests++;
            var size = request.RequestUri!.AbsolutePath.Contains("big", StringComparison.Ordinal) ? 9 * 1024 * 1024 : 400;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[size]) };
        }));
        var cache = new ArtworkCache(_directory, client, capacity: 1000);

        var key = await cache.CacheAsync(new Uri("https://example.com/a.jpg"), default);
        Assert.Equal(key, await cache.CacheAsync(new Uri("https://example.com/a.jpg"), default));
        Assert.Equal(1, requests);
        Assert.NotNull(cache.PathFor(key));

        await cache.CacheAsync(new Uri("https://example.com/b.jpg"), default);
        await cache.CacheAsync(new Uri("https://example.com/c.jpg"), default);
        Assert.True(cache.SizeInBytes <= 1000);

        await Assert.ThrowsAsync<IOException>(() => cache.CacheAsync(new Uri("https://example.com/big.jpg"), default));
        await Assert.ThrowsAsync<ArgumentException>(() => cache.CacheAsync(new Uri("http://example.com/insecure.jpg"), default));
        Assert.Empty(Directory.GetFiles(_directory, "*.partial"));
        Assert.Null(cache.PathFor("../../etc/passwd"));
    }

    [Fact]
    public void Steam_artwork_is_located_only_for_steam_app_ids()
    {
        var source = new SteamArtworkSource();
        PlatformCopy Copy(string platform, string product) => new(new CopyKey(platform, product), GameId.New(), "G", OwnershipNature.Owned, CopyOrigin.Observed, 0, "T", DateTimeOffset.UnixEpoch);
        Assert.Equal("https://cdn.cloudflare.steamstatic.com/steam/apps/10/header.jpg", source.Locate(Copy("Steam", "10"))!.AbsoluteUri);
        Assert.Null(source.Locate(Copy("Steam", "manual:abc")));
        Assert.Null(source.Locate(Copy("GOG", "10")));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}

public sealed class ProfileTests
{
    [Fact]
    public void Sandboxes_must_be_absolute_and_apart_from_the_personal_library()
    {
        Assert.Throws<ArgumentException>(() => LibraryProfile.Sandbox("relative/path"));
        Assert.Throws<ArgumentException>(() => LibraryProfile.Sandbox(LibraryProfile.Personal.Directory));
        Assert.Throws<ArgumentException>(() => LibraryProfile.Sandbox(Path.Combine(LibraryProfile.Personal.Directory, "inside")));
        var sandbox = LibraryProfile.Sandbox(Path.Combine(Path.GetTempPath(), "sandbox"));
        Assert.True(sandbox.IsSandbox);
        Assert.IsType<InMemoryVault>(sandbox.CreateVault());
    }
}

internal sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(respond(request));
}
