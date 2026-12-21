using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Launchers;

/// <summary>
/// Reads which games the Epic and GOG launchers already list on this computer. Nothing is written, nothing is
/// sent, and only the files and columns named here are read: the launchers keep credentials close by. The
/// formats are not documented, so anything unexpected is reported rather than guessed at.
/// See docs/research/sprint-9-epic-gog-feasibility.md.
/// </summary>
public static class LauncherReader
{
    public const string Epic = "Epic Games Store";
    public const string Gog = "GOG";

    private const long LargestCatalog = 100L * 1024 * 1024;

    public static async Task<IReadOnlyList<LauncherSource>> ReadAsync(LauncherPaths paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var sources = new List<LauncherSource>();
        var catalog = File.Exists(paths.EpicCatalog) ? paths.EpicCatalog : paths.EpicOldCatalog;
        if (File.Exists(catalog)) sources.Add(await ReadEpicAsync(catalog, cancellationToken).ConfigureAwait(false));
        if (File.Exists(paths.GalaxyDatabase)) sources.Add(await ReadGalaxyAsync(paths.GalaxyDatabase, cancellationToken).ConfigureAwait(false));
        return sources;
    }

    /// <summary>
    /// One list from every source. Epic games are often in both, so they are matched by ID or title: the launcher's
    /// own entry is kept and takes the playtime Galaxy knows.
    /// </summary>
    public static IReadOnlyList<LauncherGame> Combine(IEnumerable<LauncherSource> sources)
    {
        var games = new List<LauncherGame>();
        var byId = new Dictionary<(string, string), int>();
        var byTitle = new Dictionary<(string, string), int>();
        foreach (var game in sources.SelectMany(source => source.Games))
        {
            var id = (game.Platform, game.ProductId.ToUpperInvariant());
            var title = (game.Platform, Plain(game.Title));
            // Only Epic has two sources; two GOG releases may rightly share a title.
            if (byId.TryGetValue(id, out var known) || (game.Platform == Epic && byTitle.TryGetValue(title, out known)))
            {
                games[known] = games[known] with { PlaytimeMinutes = games[known].PlaytimeMinutes ?? game.PlaytimeMinutes };
                continue;
            }

            byId[id] = byTitle[title] = games.Count;
            games.Add(game);
        }

        return [.. games.OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    internal static string Plain(string title) => new([.. title.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);

    private static async Task<LauncherSource> ReadEpicAsync(string path, CancellationToken cancellationToken)
    {
        const string name = "Epic Games launcher";
        var asOf = new DateTimeOffset(File.GetLastWriteTimeUtc(path), TimeSpan.Zero);
        LauncherSource Unreadable() => new(name, asOf, [], "Epic's list of games is in a form this version does not understand.");
        try
        {
            if (new FileInfo(path).Length > LargestCatalog) return Unreadable();
            var text = (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false)).Trim();
            // The older launcher writes the same entries as a list, encoded in base64.
            var old = path.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);
            using var document = JsonDocument.Parse(old ? Convert.FromBase64String(text) : System.Text.Encoding.UTF8.GetBytes(text));
            var root = document.RootElement;
            IEnumerable<JsonElement> items;
            if (old && root.ValueKind == JsonValueKind.Array)
                items = root.EnumerateArray();
            else if (!old && root.ValueKind == JsonValueKind.Object && root.TryGetProperty("items", out var cached) && cached.ValueKind == JsonValueKind.Object)
                items = cached.EnumerateObject().Select(entry => entry.Value.ValueKind == JsonValueKind.Object && entry.Value.TryGetProperty("item", out var item) ? item : default);
            else
                return Unreadable();

            var games = new List<LauncherGame>();
            var understood = 0;
            foreach (var item in items)
            {
                if (item.ValueKind != JsonValueKind.Object || Text(item, "title") is not { } title || Text(item, "id") is not { } id
                    || !item.TryGetProperty("categories", out var categories) || categories.ValueKind != JsonValueKind.Array)
                    continue;
                understood++;
                var paths = categories.EnumerateArray().Select(category => category.ValueKind == JsonValueKind.Object ? Text(category, "path") : null).ToHashSet();
                // Add-ons name the game they belong to; engines and tools are not in the games category.
                if (!paths.Contains("games") || paths.Contains("addons") || paths.Contains("digitalextras")
                    || item.TryGetProperty("mainGameItem", out var main) && main.ValueKind == JsonValueKind.Object)
                    continue;
                games.Add(new(Epic, AppName(item) ?? id, title, Cover: EpicCover(item)));
            }

            return understood == 0 ? Unreadable() : new(name, asOf, games);
        }
        catch (Exception exception) when (exception is JsonException or FormatException or IOException or UnauthorizedAccessException)
        {
            return Unreadable();
        }
    }

    /// <summary>The launcher's wide box art, asked for at about the size it is shown.</summary>
    private static Uri? EpicCover(JsonElement item)
    {
        if (!item.TryGetProperty("keyImages", out var images) || images.ValueKind != JsonValueKind.Array) return null;
        var address = images.EnumerateArray()
            .Where(image => image.ValueKind == JsonValueKind.Object && Text(image, "type") == "DieselGameBox")
            .Select(image => Text(image, "url"))
            .FirstOrDefault(url => url is not null);
        return Picture(address, "epicgames.com") is { } cover
            ? cover.Query.Length > 0 ? cover : new Uri(cover.AbsoluteUri + "?w=640&resize=1&quality=medium")
            : null;
    }

    /// <summary>Only an HTTPS address at the store's own image host is taken from a launcher's files.</summary>
    private static Uri? Picture(string? address, string host)
        => Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
           && (uri.Host == host || uri.Host.EndsWith("." + host, StringComparison.OrdinalIgnoreCase))
            ? uri
            : null;

    /// <summary>The name Epic gives the game's program, which is also how GOG Galaxy refers to it.</summary>
    private static string? AppName(JsonElement item)
        => item.TryGetProperty("releaseInfo", out var releases) && releases.ValueKind == JsonValueKind.Array
            ? releases.EnumerateArray().Select(release => release.ValueKind == JsonValueKind.Object ? Text(release, "appId") : null).FirstOrDefault(app => app is not null)
            : null;

    private static string? Text(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()!.Trim()
            : null;

    private static async Task<LauncherSource> ReadGalaxyAsync(string path, CancellationToken cancellationToken)
    {
        const string name = "GOG Galaxy";
        // Recent changes may still be only in the write-ahead log beside the database.
        var written = File.GetLastWriteTimeUtc(path);
        if (File.Exists(path + "-wal") && new FileInfo(path + "-wal").Length > 0 && File.GetLastWriteTimeUtc(path + "-wal") > written)
            written = File.GetLastWriteTimeUtc(path + "-wal");
        var asOf = new DateTimeOffset(written, TimeSpan.Zero);
        try
        {
            await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5 }.ToString());
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT l.releaseKey,
                       (SELECT p.value FROM GamePieces p JOIN GamePieceTypes t ON t.id = p.gamePieceTypeId
                        WHERE p.releaseKey = l.releaseKey AND t.type IN ('title', 'originalTitle')
                        ORDER BY t.type = 'title' DESC LIMIT 1) AS title,
                       (SELECT max(g.minutesInGame) FROM GameTimes g WHERE g.releaseKey = l.releaseKey) AS minutes,
                       (SELECT p.value FROM GamePieces p JOIN GamePieceTypes t ON t.id = p.gamePieceTypeId
                        WHERE p.releaseKey = l.releaseKey AND t.type = 'originalImages' LIMIT 1) AS images
                FROM LibraryReleases l
                JOIN LicensedReleases c ON c.libraryId = l.id AND c.isOwned = 1
                LEFT JOIN ReleaseProperties r ON r.releaseKey = l.releaseKey
                WHERE (l.releaseKey LIKE 'gog\_%' ESCAPE '\' OR l.releaseKey LIKE 'epic\_%' ESCAPE '\')
                  AND coalesce(r.isDlc, 0) = 0 AND coalesce(r.isVisibleInLibrary, 1) = 1
                GROUP BY l.releaseKey;
                """;
            var games = new List<LauncherGame>();
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var key = reader.GetString(0);
                if (reader.IsDBNull(1) || Title(reader.GetString(1)) is not { } title) continue;
                var split = key.IndexOf('_', StringComparison.Ordinal);
                var minutes = reader.IsDBNull(2) ? 0 : (int)Math.Clamp(reader.GetInt64(2), 0, int.MaxValue);
                games.Add(new(key.StartsWith("gog_", StringComparison.Ordinal) ? Gog : Epic, key[(split + 1)..], title, minutes > 0 ? minutes : null,
                    reader.IsDBNull(3) ? null : GalaxyCover(reader.GetString(3))));
            }

            return new(name, asOf, games);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is 5 or 6 or 14)
        {
            return new(name, asOf, [], "GOG Galaxy's database could not be opened. Close GOG Galaxy and look again.");
        }
        catch (Exception exception) when (exception is SqliteException or InvalidCastException or IOException or UnauthorizedAccessException)
        {
            return new(name, asOf, [], "GOG Galaxy's database is in a form this version does not understand.");
        }
    }

    /// <summary>The wide picture if there is one, which suits the shape of a card; otherwise the upright cover.</summary>
    private static Uri? GalaxyCover(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            var images = document.RootElement;
            return images.ValueKind != JsonValueKind.Object ? null
                : Picture(Text(images, "background"), "gog.com") ?? Picture(Text(images, "verticalCover"), "gog.com");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Galaxy stores a title as a small JSON object.</summary>
    private static string? Title(string value)
    {
        try
        {
            using var document = JsonDocument.Parse(value);
            return document.RootElement.ValueKind == JsonValueKind.Object ? Text(document.RootElement, "title") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
