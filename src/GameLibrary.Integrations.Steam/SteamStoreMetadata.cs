using System.Globalization;
using System.Net;
using System.Text.Json;
using GameLibrary.Application.Research;
using GameLibrary.Domain;

namespace GameLibrary.Integrations.Steam;

/// <summary>
/// The tags Steam players vote onto each game, read from Steam's public store Web API (no key needed, so the
/// person's key is never sent). Votes are turned into strengths relative to the game's most-voted tag. Calls stay
/// far inside the Steam Web API terms' daily limit: one call covers up to fifty games, and the tag names are
/// fetched once per session.
/// </summary>
public sealed class SteamStoreMetadata(HttpClient client, TimeProvider time) : IMetadataSource
{
    private static readonly Uri BaseAddress = new("https://api.steampowered.com/");
    private IReadOnlyDictionary<long, string>? _tagNames;

    public EvidenceSource Source => EvidenceSource.SteamTags;

    public int BatchSize => 50;

    public bool CanDescribe(ResearchSubject subject) => AppIdOf(subject) is not null;

    public async Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken)
    {
        var byApp = subjects
            .Select(subject => (subject, appId: AppIdOf(subject)))
            .Where(item => item.appId is not null)
            .GroupBy(item => item.appId!.Value)
            .ToDictionary(group => group.Key, group => group.Select(item => item.subject.GameId).ToArray());
        if (byApp.Count == 0)
            return [];

        var names = await TagNamesAsync(cancellationToken).ConfigureAwait(false);
        var request = Request(byApp.Keys);
        var payload = await GetAsync($"IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(request)}", cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        return
        [
            .. ParseItems(payload, names)
                .Where(item => byApp.ContainsKey(item.AppId))
                .SelectMany(item => byApp[item.AppId].Select(game =>
                    new GameEvidence(game, EvidenceSource.SteamTags, now, item.Tags, Reference: $"https://store.steampowered.com/app/{item.AppId}/"))),
        ];
    }

    /// <summary>
    /// The GetItems request body, written directly rather than by reflection so it survives trimming.
    /// </summary>
    public static string Request(IEnumerable<long> appIds)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartArray("ids");
            foreach (var appId in appIds)
            {
                json.WriteStartObject();
                json.WriteNumber("appid", appId);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteStartObject("context");
            json.WriteString("language", "english");
            json.WriteString("country_code", "US");
            json.WriteEndObject();
            json.WriteStartObject("data_request");
            json.WriteNumber("include_tag_count", 20);
            json.WriteEndObject();
            json.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>Parses a GetItems response. Public so recorded fixtures can be tested without a network.</summary>
    public static IReadOnlyList<(long AppId, IReadOnlyList<WeightedTag> Tags)> ParseItems(string payload, IReadOnlyDictionary<long, string> names)
    {
        using var document = JsonDocument.Parse(payload);
        if (!document.RootElement.TryGetProperty("response", out var response) || !response.TryGetProperty("store_items", out var items))
            return [];
        var results = new List<(long, IReadOnlyList<WeightedTag>)>();
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("appid", out var appId) || !item.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array)
                continue;
            var weighted = tags.EnumerateArray()
                .Select(tag => (id: tag.GetProperty("tagid").GetInt64(), weight: tag.TryGetProperty("weight", out var w) ? w.GetDouble() : 0))
                .Where(tag => names.ContainsKey(tag.id) && tag.weight > 0)
                .ToArray();
            if (weighted.Length == 0)
                continue;
            var strongest = weighted.Max(tag => tag.weight);
            results.Add((appId.GetInt64(), [.. weighted.Select(tag => new WeightedTag(names[tag.id], Math.Round(tag.weight / strongest, 3)))]));
        }
        return results;
    }

    /// <summary>Parses Steam's tag list into id → English name. Public for fixture tests.</summary>
    public static IReadOnlyDictionary<long, string> ParseTagNames(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.GetProperty("response").GetProperty("tags").EnumerateArray()
            .ToDictionary(tag => tag.GetProperty("tagid").GetInt64(), tag => tag.GetProperty("name").GetString() ?? string.Empty);
    }

    private async Task<IReadOnlyDictionary<long, string>> TagNamesAsync(CancellationToken cancellationToken)
    {
        // The research queue asks one batch at a time, so a lock is unnecessary; at worst two early calls both fetch.
        return _tagNames ??= ParseTagNames(await GetAsync("IStoreService/GetTagList/v1/?language=english", cancellationToken).ConfigureAwait(false));
    }

    private async Task<string> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(new Uri(BaseAddress, path), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            throw new SourceBusyException(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }

    private static long? AppIdOf(ResearchSubject subject)
        => subject.Copies
            .Where(copy => copy.Platform == Platforms.Steam)
            .Select(copy => long.TryParse(copy.Key.ProductId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : (long?)null)
            .FirstOrDefault(id => id is not null);
}
