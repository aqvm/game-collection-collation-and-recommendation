using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;
using Microsoft.Win32;

namespace GameLibrary.Integrations.Steam;

/// <summary>
/// A game's DLC from Steam's public store: the list, then each item's name, full price and release date. No key is
/// used or sent. Which of them the person owns cannot be asked: Steam refuses that question to a Web API key. Steam's
/// own files on this computer show the installed DLC that has files of its own, and only that.
/// </summary>
/// <param name="steamFolder">Where Steam is installed, or null when its files must not be read.</param>
public sealed partial class SteamStoreDlc(HttpClient client, Func<string?> steamFolder) : IDlcSource
{
    private const int BatchSize = 50;

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex LibraryPath();

    [GeneratedRegex("\"dlcappid\"\\s+\"(\\d+)\"")]
    private static partial Regex InstalledDlc();

    public async Task<IReadOnlyList<DlcItem>> FetchAsync(string appId, CancellationToken cancellationToken)
    {
        if (!uint.TryParse(appId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return [];
        var ids = ParseDlcIds(await GetAsync($"https://store.steampowered.com/api/appdetails?appids={id}&filters=basic", cancellationToken).ConfigureAwait(false), id);
        var installed = Installed(steamFolder(), id);
        var items = new List<DlcItem>();
        foreach (var batch in ids.Chunk(BatchSize))
        {
            var payload = await GetAsync($"https://api.steampowered.com/IStoreBrowseService/GetItems/v1/?input_json={Uri.EscapeDataString(Request(batch))}", cancellationToken).ConfigureAwait(false);
            items.AddRange(ParseItems(payload).Select(item => item with { SeenInstalled = installed.Contains(item.Id) }));
        }

        return items;
    }

    public static string Request(IEnumerable<uint> appIds)
        => "{\"ids\":[" + string.Join(',', appIds.Select(id => "{\"appid\":" + id.ToString(CultureInfo.InvariantCulture) + "}"))
            + "],\"context\":{\"language\":\"english\",\"country_code\":\"US\"},\"data_request\":{\"include_basic_info\":true,\"include_release\":true}}";

    /// <summary>The DLC an app-details answer lists. Public so recorded answers can be tested without a network.</summary>
    public static IReadOnlyList<uint> ParseDlcIds(string payload, uint appId)
    {
        using var document = JsonDocument.Parse(payload);
        if (!document.RootElement.TryGetProperty(appId.ToString(CultureInfo.InvariantCulture), out var entry)
            || !entry.GetProperty("success").GetBoolean())
            throw new DlcUnlistedException();
        return entry.GetProperty("data").TryGetProperty("dlc", out var dlc) ? [.. dlc.EnumerateArray().Select(item => item.GetUInt32()).Distinct()] : [];
    }

    /// <summary>Parses a GetItems answer. Public so recorded answers can be tested without a network.</summary>
    public static IReadOnlyList<DlcItem> ParseItems(string payload)
    {
        const int Soundtrack = 11;
        using var document = JsonDocument.Parse(payload);
        if (!document.RootElement.GetProperty("response").TryGetProperty("store_items", out var items)) return [];
        var results = new List<DlcItem>();
        foreach (var item in items.EnumerateArray())
        {
            if (!item.TryGetProperty("appid", out var appId) || !item.TryGetProperty("name", out var name) || name.GetString() is not { Length: > 0 } title) continue;
            var blurb = item.TryGetProperty("basic_info", out var basic) && basic.TryGetProperty("short_description", out var words) ? words.GetString() : null;
            var released = item.TryGetProperty("release", out var release) && release.TryGetProperty("steam_release_date", out var date) && date.GetInt64() > 0
                ? DateTimeOffset.FromUnixTimeSeconds(date.GetInt64())
                : (DateTimeOffset?)null;
            // A sale shows both prices; otherwise the only price is the full one.
            int? price = null;
            if (item.TryGetProperty("best_purchase_option", out var option)
                && (option.TryGetProperty("original_price_in_cents", out var cents) || option.TryGetProperty("final_price_in_cents", out cents))
                && int.TryParse(cents.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                price = parsed;
            results.Add(new DlcItem(
                appId.GetUInt32().ToString(CultureInfo.InvariantCulture), title, blurb ?? string.Empty,
                item.TryGetProperty("type", out var type) && type.GetInt32() == Soundtrack,
                price, released, item.TryGetProperty("is_free", out var free) && free.GetBoolean()));
        }

        return results;
    }

    /// <summary>The DLC that an installed game's manifest lists, across every Steam library folder.</summary>
    public static IReadOnlySet<string> Installed(string? steam, uint appId)
    {
        var found = new HashSet<string>(StringComparer.Ordinal);
        if (steam is null) return found;
        try
        {
            var folders = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(folders)) return found;
            foreach (Match folder in LibraryPath().Matches(File.ReadAllText(folders)))
            {
                var manifest = Path.Combine(folder.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal), "steamapps",
                    $"appmanifest_{appId.ToString(CultureInfo.InvariantCulture)}.acf");
                if (!File.Exists(manifest)) continue;
                foreach (Match match in InstalledDlc().Matches(File.ReadAllText(manifest))) found.Add(match.Groups[1].Value);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A hint only: Steam may be writing these files, and the person can still tick by hand.
        }

        return found;
    }

    /// <summary>Where this Windows user's Steam is installed.</summary>
    public static string? FindSteam()
        => OperatingSystem.IsWindows() ? Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string : null;

    private async Task<string> GetAsync(string address, CancellationToken cancellationToken)
    {
        using var response = await client.GetAsync(new Uri(address), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
            throw new SourceBusyException("Steam is limiting requests right now; try again in a few minutes.");
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
    }
}
