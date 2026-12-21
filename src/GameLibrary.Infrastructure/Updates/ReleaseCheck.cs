using System.Net;
using System.Text.Json;

namespace GameLibrary.Infrastructure.Updates;

/// <summary>A published release newer than the app asking.</summary>
public sealed record Release(Version Version, Uri Page);

/// <summary>
/// Asks GitHub for the latest stable release, only when the person asks. Nothing about the person or their
/// library is sent. Nothing is downloaded: a newer release is offered as a page to open.
/// </summary>
public static class ReleaseCheck
{
    public const string Repository = "aqvm/game-collection-collation-and-recommendation";

    /// <summary>The newer release, or null when the app is up to date or nothing has been published.</summary>
    public static async Task<Release?> FindNewerAsync(HttpClient client, Version current, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(current);
        using var response = await client.GetAsync(new Uri($"https://api.github.com/repos/{Repository}/releases/latest"), cancellationToken).ConfigureAwait(false);
        // GitHub answers 404 until there is a first release.
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
        var tag = body.RootElement.GetProperty("tag_name").GetString();
        if (tag is null || !Version.TryParse(tag.TrimStart('v', 'V'), out var version) || version <= current) return null;
        // The address is built here rather than taken from the answer, so it can only lead to this project.
        return new Release(version, new Uri($"https://github.com/{Repository}/releases/tag/{Uri.EscapeDataString(tag)}"));
    }
}
