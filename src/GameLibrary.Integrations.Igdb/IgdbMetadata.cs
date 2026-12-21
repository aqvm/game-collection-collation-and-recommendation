using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;

namespace GameLibrary.Integrations.Igdb;

/// <summary>
/// Genres, themes, keywords and measured time to beat from IGDB, through the person's own Twitch developer
/// application (free for non-commercial use). Games are found by Steam app ID. IGDB allows four requests a
/// second and eight open at once; this source sends one at a time, at most about three a second, and each batch
/// of games costs three requests: the Steam lookup, the games, and their times to beat.
/// </summary>
public sealed class IgdbMetadata(HttpClient client, ISecretVault vault, TimeProvider time) : IMetadataSource, IDlcExpansions, IArtworkSearch
{
    private static readonly Uri TokenEndpoint = new("https://id.twitch.tv/oauth2/token");
    private static readonly Uri Api = new("https://api.igdb.com/v4/");
    private static readonly TimeSpan Spacing = TimeSpan.FromMilliseconds(350);

    /// <summary>IGDB's identifier for Steam among the services it links to.</summary>
    public const int SteamSource = 1;

    private const int KeywordsKept = 12;

    private AccessToken? _token;
    private DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    public EvidenceSource Source => EvidenceSource.Igdb;

    public int BatchSize => 50;

    public bool CanDescribe(ResearchSubject subject) => SteamAppIdOf(subject) is not null;

    public async ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken)
        => await IgdbCredentials.LoadAsync(vault, cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>Checks a client ID and secret with Twitch, keeping the token so the first research needs no second login.</summary>
    public async Task VerifyAsync(IgdbCredentials credentials, CancellationToken cancellationToken)
        => _token = await RequestTokenAsync(credentials, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken)
    {
        var credentials = await IgdbCredentials.LoadAsync(vault, cancellationToken).ConfigureAwait(false)
            ?? throw new SourceRefusedException("IGDB is no longer connected.");
        var byApp = subjects
            .Select(subject => (subject, appId: SteamAppIdOf(subject)))
            .Where(item => item.appId is not null)
            .GroupBy(item => item.appId!)
            .ToDictionary(group => group.Key, group => group.Select(item => item.subject.GameId).ToArray(), StringComparer.Ordinal);
        if (byApp.Count == 0)
            return [];

        var links = ParseExternalGames(await QueryAsync(credentials, "external_games", ExternalGamesQuery(byApp.Keys), cancellationToken).ConfigureAwait(false))
            .Where(link => byApp.ContainsKey(link.SteamAppId))
            .ToList();
        if (links.Count == 0)
            return [];

        var ids = links.Select(link => link.IgdbId).Distinct().ToArray();
        var games = ParseGames(await QueryAsync(credentials, "games", GamesQuery(ids), cancellationToken).ConfigureAwait(false))
            .ToDictionary(game => game.IgdbId);
        var times = ParseTimesToBeat(await QueryAsync(credentials, "game_time_to_beats", TimesToBeatQuery(ids), cancellationToken).ConfigureAwait(false))
            .ToDictionary(entry => entry.IgdbId, entry => entry.Time);

        var now = time.GetUtcNow();
        var evidence = new List<GameEvidence>();
        var seen = new HashSet<GameId>();
        foreach (var link in links)
        {
            if (!games.TryGetValue(link.IgdbId, out var game))
                continue;
            var timeToBeat = times.GetValueOrDefault(link.IgdbId);
            if (game.Tags.Count == 0 && timeToBeat is null)
                continue;
            foreach (var gameId in byApp[link.SteamAppId].Where(seen.Add))
                evidence.Add(new GameEvidence(gameId, EvidenceSource.Igdb, now, game.Tags, timeToBeat, game.Url));
        }
        return evidence;
    }

    /// <summary>
    /// Which of these Steam DLC IGDB calls an expansion or a standalone expansion. A hundred at a time, so that
    /// identifiers shared with other services cannot crowd Steam's out of an answer.
    /// </summary>
    public async Task<IReadOnlySet<string>> FindExpansionsAsync(IReadOnlyCollection<string> dlcIds, CancellationToken cancellationToken)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        var credentials = await IgdbCredentials.LoadAsync(vault, cancellationToken).ConfigureAwait(false);
        if (credentials is null)
            return found;
        foreach (var batch in dlcIds.Where(id => uint.TryParse(id, out _)).Distinct().Chunk(100))
        {
            var links = ParseExternalGames(await QueryAsync(credentials, "external_games", ExternalGamesQuery(batch), cancellationToken).ConfigureAwait(false))
                .Where(link => batch.Contains(link.SteamAppId))
                .ToList();
            if (links.Count == 0)
                continue;
            var expansions = ParseExpansions(await QueryAsync(credentials, "games", GameTypesQuery(links.Select(link => link.IgdbId).Distinct()), cancellationToken).ConfigureAwait(false));
            found.UnionWith(links.Where(link => expansions.Contains(link.IgdbId)).Select(link => link.SteamAppId));
        }

        return found;
    }

    private const int TitlesPerQuery = 10;

    public async Task<IReadOnlyDictionary<GameId, Uri>> FindAsync(IReadOnlyList<(GameId Game, string Title)> games, CancellationToken cancellationToken)
    {
        var found = new Dictionary<GameId, Uri>();
        var credentials = await IgdbCredentials.LoadAsync(vault, cancellationToken).ConfigureAwait(false);
        if (credentials is null)
            return found;
        foreach (var batch in games.Where(game => Searchable(game.Title).Length > 0).Chunk(TitlesPerQuery))
        {
            var covers = ParseCovers(await QueryAsync(credentials, "games", CoversQuery(batch.Select(game => Searchable(game.Title))), cancellationToken).ConfigureAwait(false));
            foreach (var (game, title) in batch)
                if (covers.TryGetValue(Plain(title), out var cover))
                    found[game] = cover;
        }

        return found;
    }

    /// <summary>The title as it can safely be quoted in a query: nothing that could end the quotation.</summary>
    private static string Searchable(string title)
        => new string([.. title.Where(c => c is not ('"' or '\\' or '™' or '®' or '©') && !char.IsControl(c))]).Trim();

    private static string Plain(string title) => new([.. title.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    // ---- Queries. Identifiers are digit-only and titles lose their quoting characters before they get here. ----

    public static string CoversQuery(IEnumerable<string> titles)
        => $"fields name,total_rating_count,artworks.image_id,screenshots.image_id,cover.image_id; where {string.Join(" | ", titles.Select(title => $"name ~ \"{Searchable(title)}\""))}; limit 500;";

    /// <summary>
    /// One picture per title: from the best-known game of that name, preferring art made wide, then a screenshot,
    /// then the upright cover.
    /// </summary>
    public static IReadOnlyDictionary<string, Uri> ParseCovers(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var best = new Dictionary<string, (long Ratings, Uri Cover)>(StringComparer.Ordinal);
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (!item.TryGetProperty("name", out var name) || name.GetString() is not { } title)
                continue;
            if ((ImageId(item, "artworks") ?? ImageId(item, "screenshots") ?? ImageId(item, "cover")) is not { } image)
                continue;
            var ratings = Number(item, "total_rating_count") ?? 0;
            var key = Plain(title);
            if (!best.TryGetValue(key, out var known) || ratings > known.Ratings)
                best[key] = (ratings, new Uri($"https://images.igdb.com/igdb/image/upload/t_screenshot_big/{image}.jpg"));
        }

        return best.ToDictionary(pair => pair.Key, pair => pair.Value.Cover, StringComparer.Ordinal);
    }

    private static string? ImageId(JsonElement item, string field)
    {
        if (!item.TryGetProperty(field, out var value))
            return null;
        var images = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().ToArray() : [value];
        return images
            .Select(image => image.ValueKind == JsonValueKind.Object && image.TryGetProperty("image_id", out var id) ? id.GetString() : null)
            .FirstOrDefault(id => id is { Length: > 0 } && id.All(char.IsAsciiLetterOrDigit));
    }

    public static string ExternalGamesQuery(IEnumerable<string> steamAppIds)
        => $"fields game,uid,external_game_source,category; where uid = ({string.Join(',', steamAppIds.Select(id => $"\"{id}\""))}); limit 500;";

    public static string GamesQuery(IEnumerable<long> ids)
        => $"fields url,genres.name,themes.name,player_perspectives.name,game_modes.name,keywords.name; where id = ({string.Join(',', ids)}); limit 500;";

    public static string GameTypesQuery(IEnumerable<long> ids)
        => $"fields game_type; where id = ({string.Join(',', ids)}); limit 500;";

    public static string TimesToBeatQuery(IEnumerable<long> ids)
        => $"fields game_id,hastily,normally,completely,count; where game_id = ({string.Join(',', ids)}); limit 500;";

    // ---- Parsing. Public so recorded responses can be tested without a network. ----

    /// <summary>Steam links only: IGDB answers for every service whose identifier matched, and numbers collide.</summary>
    public static IReadOnlyList<(string SteamAppId, long IgdbId)> ParseExternalGames(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var links = new List<(string, long)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            var source = Number(item, "external_game_source") ?? Number(item, "category");
            if (source != SteamSource || Number(item, "game") is not { } game || !item.TryGetProperty("uid", out var uid) || uid.GetString() is not { } appId)
                continue;
            links.Add((appId, game));
        }
        return links;
    }

    /// <summary>
    /// A game's descriptors as weighted tags: genres say most about how a game plays, then themes, then how it is
    /// seen and played with others; keywords are numerous and loose, so only a few count, and lightly.
    /// </summary>
    public static IReadOnlyList<(long IgdbId, string? Url, IReadOnlyList<WeightedTag> Tags)> ParseGames(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var games = new List<(long, string?, IReadOnlyList<WeightedTag>)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (Number(item, "id") is not { } id)
                continue;
            var tags = new Dictionary<string, WeightedTag>(StringComparer.OrdinalIgnoreCase);
            void Add(string field, double strength, int limit = int.MaxValue)
            {
                foreach (var name in Names(item, field).Take(limit))
                    tags.TryAdd(name, new WeightedTag(name, strength));
            }

            Add("genres", 1.0);
            Add("themes", 0.8);
            Add("player_perspectives", 0.5);
            Add("game_modes", 0.5);
            Add("keywords", 0.4, KeywordsKept);
            var url = item.TryGetProperty("url", out var link) && link.GetString() is { } text && text.StartsWith("https://", StringComparison.Ordinal) ? text : null;
            games.Add((id, url, [.. tags.Values]));
        }
        return games;
    }

    /// <summary>The games IGDB types as an expansion (2) or a standalone expansion (4).</summary>
    public static IReadOnlySet<long> ParseExpansions(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.EnumerateArray()
            .Where(item => Number(item, "game_type") is 2 or 4)
            .Select(item => Number(item, "id"))
            .OfType<long>()
            .ToHashSet();
    }

    /// <summary>Times are given in seconds. The main story time is "normally"; "hastily" stands in when it is missing.</summary>
    public static IReadOnlyList<(long IgdbId, TimeToBeat Time)> ParseTimesToBeat(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var times = new List<(long, TimeToBeat)>();
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (Number(item, "game_id") is not { } id)
                continue;
            var main = Hours(Number(item, "normally") ?? Number(item, "hastily"));
            var complete = Hours(Number(item, "completely"));
            if (main is null && complete is null)
                continue;
            times.Add((id, new TimeToBeat(main, complete, (int?)Number(item, "count"))));
        }
        return times;
    }

    // ---- Transport ----

    private async Task<string> QueryAsync(IgdbCredentials credentials, string endpoint, string query, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            var token = await TokenAsync(credentials, cancellationToken).ConfigureAwait(false);
            await KeepPaceAsync(cancellationToken).ConfigureAwait(false);
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api, endpoint))
            {
                Content = new StringContent(query, Encoding.UTF8, "text/plain"),
            };
            request.Headers.Add("Client-ID", credentials.ClientId);
            request.Headers.Authorization = new("Bearer", token);
            request.Headers.Accept.ParseAdd("application/json");
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
            {
                _token = null; // Tokens expire or are revoked; log in again once.
                continue;
            }

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new SourceRefusedException("IGDB refused the saved credentials; check them under Connections.");
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                throw new SourceBusyException(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(2));
            response.EnsureSuccessStatusCode();
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<string> TokenAsync(IgdbCredentials credentials, CancellationToken cancellationToken)
    {
        if (_token is { } token && token.For == credentials && token.ExpiresAt > time.GetUtcNow().AddMinutes(5))
            return token.Value;
        try
        {
            _token = await RequestTokenAsync(credentials, cancellationToken).ConfigureAwait(false);
        }
        catch (IgdbCredentialsRejectedException rejected)
        {
            throw new SourceRefusedException("IGDB refused the saved credentials; check them under Connections.", rejected);
        }

        return _token.Value;
    }

    /// <summary>
    /// Twitch's client-credentials login. The secret travels in the form body over HTTPS, never in a URL, and
    /// nothing here writes it anywhere.
    /// </summary>
    private async Task<AccessToken> RequestTokenAsync(IgdbCredentials credentials, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint)
        {
            Content = new FormUrlEncodedContent(
            [
                new("client_id", credentials.ClientId),
                new("client_secret", credentials.ClientSecret),
                new("grant_type", "client_credentials"),
            ]),
        };
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new IgdbCredentialsRejectedException();
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            throw new SourceBusyException(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(30));
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var root = document.RootElement;
        var value = root.GetProperty("access_token").GetString() ?? throw new JsonException("Twitch sent no access token.");
        var lifetime = root.TryGetProperty("expires_in", out var expires) && expires.TryGetInt64(out var seconds) ? seconds : 3600;
        return new AccessToken(credentials, value, time.GetUtcNow().AddSeconds(lifetime));
    }

    private async Task KeepPaceAsync(CancellationToken cancellationToken)
    {
        var wait = _lastRequest + Spacing - time.GetUtcNow();
        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, time, cancellationToken).ConfigureAwait(false);
        _lastRequest = time.GetUtcNow();
    }

    private static long? Number(JsonElement item, string name)
        => item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static double? Hours(long? seconds) => seconds is > 0 ? Math.Round(seconds.Value / 3600.0, 1) : null;

    private static IEnumerable<string> Names(JsonElement item, string field)
    {
        if (!item.TryGetProperty(field, out var list) || list.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var entry in list.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.Object && entry.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } text)
                yield return Capitalize(text.Trim());
        }
    }

    /// <summary>IGDB keywords are lower case ("roguelike"); tags read better with a capital.</summary>
    private static string Capitalize(string label) => char.ToUpper(label[0], CultureInfo.InvariantCulture) + label[1..];

    private static string? SteamAppIdOf(ResearchSubject subject)
        => subject.Copies
            .Where(copy => copy.Platform == Platforms.Steam && copy.Key.ProductId.Length is > 0 and <= 10 && copy.Key.ProductId.All(char.IsAsciiDigit))
            .Select(copy => copy.Key.ProductId)
            .FirstOrDefault();

    /// <summary>A login, remembered with the credentials it was made for, so changed credentials log in again.</summary>
    private sealed record AccessToken(IgdbCredentials For, string Value, DateTimeOffset ExpiresAt)
    {
        public override string ToString() => $"AccessToken {{ ExpiresAt = {ExpiresAt:O} }}";
    }
}
