using System.Globalization;
using System.Net;
using System.Text.Json;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Integrations.Steam;

/// <summary>
/// The Steam Web API, read-only. The key is sent only to api.steampowered.com, as Steam requires, and is never
/// logged or included in exceptions. Steam's data arrives as is: possibly incomplete, delayed, or wrong.
/// </summary>
public sealed class SteamWebApi(HttpClient client, string apiKey, TimeProvider time) : ISteamApi
{
    public static readonly Uri BaseAddress = new("https://api.steampowered.com/");

    public async Task<string> ResolveProfileAsync(string profile, CancellationToken cancellationToken)
    {
        var input = profile.Trim();
        if (IsSteamId(input)) return input;
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) || !uri.Host.Equals("steamcommunity.com", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Enter a steamcommunity.com profile URL or a 17-digit SteamID64.");

        var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts is ["profiles", var id] && IsSteamId(id)) return id;
        if (parts is not ["id", var vanity]) throw new ArgumentException("Use a profile URL that contains /id/ or /profiles/.");

        using var document = await GetAsync($"ISteamUser/ResolveVanityURL/v1/?vanityurl={Uri.EscapeDataString(vanity)}", cancellationToken).ConfigureAwait(false)
            ?? throw new HttpRequestException("Steam could not look up that profile right now.");
        var response = document.RootElement.GetProperty("response");
        return response.TryGetProperty("steamid", out var steamId) && steamId.GetString() is { } resolved
            ? resolved
            : throw new ArgumentException("Steam found no public profile at that URL.");
    }

    public async Task<OwnershipObservation> GetOwnedGamesAsync(string steamId, CancellationToken cancellationToken)
    {
        var path = $"IPlayerService/GetOwnedGames/v1/?steamid={Uri.EscapeDataString(steamId)}&include_appinfo=1&include_played_free_games=1";
        using var response = await SendAsync(path, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var payload = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return ParseOwnedGames(payload, steamId, time.GetUtcNow());
    }

    public async Task<AchievementProgress?> GetAchievementsAsync(string steamId, string appId, CancellationToken cancellationToken)
    {
        if (!uint.TryParse(appId, NumberStyles.None, CultureInfo.InvariantCulture, out _)) return null;
        using var document = await GetAsync($"ISteamUserStats/GetPlayerAchievements/v1/?steamid={Uri.EscapeDataString(steamId)}&appid={appId}", cancellationToken).ConfigureAwait(false);
        return document is null ? null : ParseAchievements(document.RootElement);
    }

    /// <summary>Parses an owned-games response. Public so recorded fixtures can be tested without a network.</summary>
    public static OwnershipObservation ParseOwnedGames(string payload, string steamId, DateTimeOffset observedAt)
    {
        using var document = JsonDocument.Parse(payload);
        var response = document.RootElement.GetProperty("response");
        var games = response.TryGetProperty("games", out var list) ? list.EnumerateArray().ToArray() : [];
        var copies = games.Select(game => new ObservedCopy(
                game.GetProperty("appid").GetInt64().ToString(CultureInfo.InvariantCulture),
                game.TryGetProperty("name", out var name) && name.GetString() is { Length: > 0 } title ? title.Trim() : $"Steam app {game.GetProperty("appid").GetInt64()}",
                game.TryGetProperty("playtime_forever", out var minutes) ? Math.Max(0, minutes.GetInt32()) : 0,
                game.TryGetProperty("rtime_last_played", out var played) && played.GetInt64() > 0 ? DateTimeOffset.FromUnixTimeSeconds(played.GetInt64()) : null))
            .ToArray();
        return new OwnershipObservation(Platforms.Steam, steamId, copies, observedAt, payload);
    }

    public static AchievementProgress? ParseAchievements(JsonElement root)
    {
        if (!root.TryGetProperty("playerstats", out var stats)) return null;
        if (!stats.TryGetProperty("success", out var success) || !success.GetBoolean()) return null;
        if (!stats.TryGetProperty("achievements", out var achievements) || achievements.ValueKind != JsonValueKind.Array) return null;
        var all = achievements.EnumerateArray().ToArray();
        if (all.Length == 0) return null;
        var unlocked = all.Count(item => item.TryGetProperty("achieved", out var achieved) && achieved.GetInt32() != 0);
        return new AchievementProgress(unlocked, all.Length);
    }

    private static bool IsSteamId(string value) => value.Length == 17 && ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out _);

    /// <summary>Returns the parsed body, or null when Steam reports the data unavailable (private, no stats).</summary>
    private async Task<JsonDocument?> GetAsync(string path, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound) return null;
        if (response.StatusCode == HttpStatusCode.TooManyRequests) throw new HttpRequestException("Steam is limiting requests right now; try again later.", null, response.StatusCode);
        response.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
    }

    private async Task<HttpResponseMessage> SendAsync(string path, CancellationToken cancellationToken)
    {
        var separator = path.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseAddress, $"{path}{separator}key={Uri.EscapeDataString(apiKey)}&format=json"));
        var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            response.Dispose();
            throw new SteamKeyRejectedException();
        }

        return response;
    }
}

public sealed class SteamWebApiFactory(HttpClient client, TimeProvider time) : ISteamApiFactory
{
    public ISteamApi Create(string apiKey) => new SteamWebApi(client, apiKey, time);
}

/// <summary>Steam's public header image for an app, served from Steam's CDN.</summary>
public sealed class SteamArtworkSource : IArtworkSource
{
    public Uri? Locate(PlatformCopy copy)
        => copy.Platform == Platforms.Steam && uint.TryParse(copy.Key.ProductId, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? new Uri($"https://cdn.cloudflare.steamstatic.com/steam/apps/{copy.Key.ProductId}/header.jpg")
            : null;
}
