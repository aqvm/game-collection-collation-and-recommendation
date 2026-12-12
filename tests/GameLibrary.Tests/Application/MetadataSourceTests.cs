using System.Net;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;
using GameLibrary.Integrations.Steam;
using GameLibrary.Integrations.Wikidata;

namespace GameLibrary.Tests.Application;

public sealed class MetadataSourceTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    // Trimmed from real responses for a public game (Portal 2, app 620), so the parsers meet Steam's actual shape.
    private const string TagList = """{"response":{"version_hash":"1","tags":[{"tagid":1664,"name":"Puzzle"},{"tagid":3839,"name":"First-Person"},{"tagid":1685,"name":"Co-op"},{"tagid":19,"name":"Action"}]}}""";

    private const string Items = """
        {"response":{"store_items":[
          {"item_type":0,"id":620,"success":1,"appid":620,"name":"Portal 2","tags":[{"tagid":1664,"weight":600},{"tagid":3839,"weight":450},{"tagid":99999,"weight":400},{"tagid":19,"weight":300}]},
          {"item_type":0,"id":9001,"success":1,"appid":9001,"name":"No tags yet"}
        ]}}
        """;

    private const string Sparql = """
        {"head":{"vars":["steam","item","genres"]},"results":{"bindings":[
          {"steam":{"type":"literal","value":"413150"},"item":{"type":"uri","value":"http://www.wikidata.org/entity/Q23013817"},"genres":{"type":"literal","value":"farm life sim|role-playing video game"}},
          {"steam":{"type":"literal","value":"620"},"item":{"type":"uri","value":"http://www.wikidata.org/entity/Q279744"},"genres":{"type":"literal","value":""}}
        ]}}
        """;

    private static ResearchSubject Subject(string platform, string productId, string title = "Game")
    {
        var id = GameId.New();
        return new ResearchSubject(id, title, [new PlatformCopy(new CopyKey(platform, productId), id, title, OwnershipNature.Owned, CopyOrigin.Observed, 0, "Test", Now)]);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    [Fact]
    public void Steam_tag_votes_become_strengths_relative_to_the_top_tag()
    {
        var items = SteamStoreMetadata.ParseItems(Items, SteamStoreMetadata.ParseTagNames(TagList));

        var portal = Assert.Single(items);
        Assert.Equal(620, portal.AppId);
        Assert.Equal(["Puzzle", "First-Person", "Action"], portal.Tags.Select(tag => tag.Name));
        Assert.Equal([1.0, 0.75, 0.5], portal.Tags.Select(tag => tag.Strength));
    }

    [Fact]
    public async Task Steam_asks_about_many_games_at_once_without_the_api_key()
    {
        var requests = new List<Uri>();
        using var client = new HttpClient(new StubHandler(request =>
        {
            requests.Add(request.RequestUri!);
            return Json(request.RequestUri!.AbsolutePath.Contains("GetTagList", StringComparison.Ordinal) ? TagList : Items);
        }));
        var source = new SteamStoreMetadata(client, new FrozenTime(Now));
        var portal = Subject(Platforms.Steam, "620", "Portal 2");
        var alsoPortal = Subject(Platforms.Steam, "620", "Portal 2 (second copy)");
        var gog = Subject("GOG", "portal");

        Assert.False(source.CanDescribe(gog));
        var evidence = await source.DescribeAsync([portal, alsoPortal, gog], default);
        await source.DescribeAsync([portal], default);

        Assert.Equal([portal.GameId, alsoPortal.GameId], evidence.Select(item => item.GameId));
        Assert.All(evidence, item => Assert.Equal("https://store.steampowered.com/app/620/", item.Reference));
        Assert.Single(requests, uri => uri.AbsolutePath.Contains("GetTagList", StringComparison.Ordinal));
        Assert.DoesNotContain(requests, uri => uri.Query.Contains("key=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_request_to_slow_down_is_passed_on_with_its_wait()
    {
        using var client = new HttpClient(new StubHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
            response.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(30));
            return response;
        }));

        var steam = await Assert.ThrowsAsync<SourceBusyException>(() => new SteamStoreMetadata(client, new FrozenTime(Now)).DescribeAsync([Subject(Platforms.Steam, "620")], default));
        var wikidata = await Assert.ThrowsAsync<SourceBusyException>(() => new WikidataMetadata(client, new FrozenTime(Now)).DescribeAsync([Subject(Platforms.Steam, "620")], default));

        Assert.Equal(TimeSpan.FromSeconds(30), steam.RetryAfter);
        Assert.Equal(TimeSpan.FromSeconds(30), wikidata.RetryAfter);
    }

    [Fact]
    public void Wikidata_genres_are_parsed_and_games_without_genres_skipped()
    {
        var results = WikidataMetadata.ParseResults(Sparql);

        var stardew = Assert.Single(results);
        Assert.Equal("413150", stardew.SteamAppId);
        Assert.Equal(["Farm life sim", "Role-playing video game"], stardew.Genres);
    }

    [Fact]
    public async Task Wikidata_is_queried_by_steam_app_id_and_only_with_digits()
    {
        string? query = null;
        using var client = new HttpClient(new StubHandler(request =>
        {
            query = request.Content!.ReadAsStringAsync().Result;
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Contains("application/sparql-results+json", request.Headers.Accept.ToString(), StringComparison.Ordinal);
            return Json(Sparql);
        }));
        var source = new WikidataMetadata(client, new FrozenTime(Now));
        var stardew = Subject(Platforms.Steam, "413150");
        var hostile = Subject(Platforms.Steam, "1\" } DELETE {");

        Assert.False(source.CanDescribe(hostile));
        var evidence = await source.DescribeAsync([stardew, hostile], default);

        Assert.Contains("%22413150%22", query, StringComparison.Ordinal);
        var found = Assert.Single(evidence);
        Assert.Equal(stardew.GameId, found.GameId);
        Assert.Equal("http://www.wikidata.org/entity/Q23013817", found.Reference);
    }

    [Fact]
    public void Wikidata_genre_labels_are_understood_by_the_trait_policy()
    {
        var tags = TraitPolicy.TagsOf([new GameEvidence(GameId.New(), EvidenceSource.Wikidata, Now, [new WeightedTag("Farm life sim", 1), new WeightedTag("Role-playing video game", 1)])]);
        Assert.Equal(["Farming Sim", "RPG"], tags.Select(tag => tag.Name));
    }

    private sealed class FrozenTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
