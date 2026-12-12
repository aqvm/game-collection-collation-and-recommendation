using System.Globalization;
using System.Net;
using System.Text.Json;
using GameLibrary.Application.Research;
using GameLibrary.Domain;

namespace GameLibrary.Integrations.Wikidata;

/// <summary>
/// Genres from Wikidata, whose structured data is public domain (CC0). Games are found by their Steam app ID
/// (property P1733), many per query. The query service allows a client about a minute of processing per minute
/// and five parallel queries; the research queue sends one query at a time and waits when told to slow down.
/// </summary>
public sealed class WikidataMetadata(HttpClient client, TimeProvider time) : IMetadataSource
{
    private static readonly Uri Endpoint = new("https://query.wikidata.org/sparql");

    public EvidenceSource Source => EvidenceSource.Wikidata;

    public int BatchSize => 50;

    public bool CanDescribe(ResearchSubject subject) => SteamAppIdOf(subject) is not null;

    public async Task<IReadOnlyList<GameEvidence>> DescribeAsync(IReadOnlyList<ResearchSubject> subjects, CancellationToken cancellationToken)
    {
        var byApp = subjects
            .Select(subject => (subject, appId: SteamAppIdOf(subject)))
            .Where(item => item.appId is not null)
            .GroupBy(item => item.appId!)
            .ToDictionary(group => group.Key, group => group.Select(item => item.subject.GameId).ToArray(), StringComparer.Ordinal);
        if (byApp.Count == 0)
            return [];

        using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
        {
            Content = new FormUrlEncodedContent([new("query", Query(byApp.Keys))]),
        };
        request.Headers.Accept.ParseAdd("application/sparql-results+json");
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            throw new SourceBusyException(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
        response.EnsureSuccessStatusCode();

        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var now = time.GetUtcNow();
        return
        [
            .. ParseResults(payload)
                .Where(result => byApp.ContainsKey(result.SteamAppId))
                .SelectMany(result => byApp[result.SteamAppId].Select(game =>
                    new GameEvidence(game, EvidenceSource.Wikidata, now, [.. result.Genres.Select(genre => new WeightedTag(genre, 1))], Reference: result.Item))),
        ];
    }

    /// <summary>
    /// The SPARQL query for a batch of Steam app IDs. App IDs are digits only (checked before they get here), so
    /// they are safe to place in the query text.
    /// </summary>
    public static string Query(IEnumerable<string> steamAppIds)
        => $$"""
            SELECT ?steam ?item (GROUP_CONCAT(DISTINCT ?genreLabel; separator="|") AS ?genres) WHERE {
              VALUES ?steam { {{string.Join(' ', steamAppIds.Select(id => $"\"{id}\""))}} }
              ?item wdt:P1733 ?steam .
              OPTIONAL { ?item wdt:P136 ?genre . ?genre rdfs:label ?genreLabel . FILTER(LANG(?genreLabel) = "en") }
            }
            GROUP BY ?steam ?item
            """;

    /// <summary>Parses SPARQL JSON results. Public so recorded fixtures can be tested without a network.</summary>
    public static IReadOnlyList<(string SteamAppId, string Item, IReadOnlyList<string> Genres)> ParseResults(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var results = new List<(string, string, IReadOnlyList<string>)>();
        foreach (var binding in document.RootElement.GetProperty("results").GetProperty("bindings").EnumerateArray())
        {
            var steam = Value(binding, "steam");
            var item = Value(binding, "item");
            if (steam is null || item is null)
                continue;
            var genres = (Value(binding, "genres") ?? string.Empty)
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Capitalize)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (genres.Length > 0)
                results.Add((steam, item, genres));
        }
        return results;
    }

    private static string? Value(JsonElement binding, string name)
        => binding.TryGetProperty(name, out var value) && value.TryGetProperty("value", out var text) ? text.GetString() : null;

    /// <summary>Wikidata labels are lower case ("farm life sim"); tags read better with a capital.</summary>
    private static string Capitalize(string label) => label.Length == 0 ? label : char.ToUpper(label[0], CultureInfo.InvariantCulture) + label[1..];

    private static string? SteamAppIdOf(ResearchSubject subject)
        => subject.Copies
            .Where(copy => copy.Platform == Platforms.Steam && copy.Key.ProductId.Length is > 0 and <= 10 && copy.Key.ProductId.All(char.IsAsciiDigit))
            .Select(copy => copy.Key.ProductId)
            .FirstOrDefault();
}
