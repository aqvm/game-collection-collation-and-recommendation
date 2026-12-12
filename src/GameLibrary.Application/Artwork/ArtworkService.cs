using GameLibrary.Application.Activity;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Artwork;

/// <summary>Downloads missing cover art in the background and keeps it in a bounded local cache.</summary>
public sealed class ArtworkService(
    IArtworkCache cache,
    IEnumerable<IArtworkSource> sources,
    IArtworkStore store,
    LibraryState library,
    ActivityCenter activity,
    TimeProvider time)
{
    public const string FetchKind = "artwork";
    private const int Concurrency = 4;
    private readonly IArtworkSource[] _sources = [.. sources];

    /// <summary>The cached image for a game, or null while none is available.</summary>
    public string? PathFor(LibraryEntry entry) => entry.Artwork is { } artwork ? cache.PathFor(artwork.CacheKey) : null;

    public long CacheSizeInBytes => cache.SizeInBytes;

    public Task<ActivityStatus> FetchMissingAsync() => activity.Start(FetchKind, "Fetching cover art", FetchMissingAsync);

    /// <summary>Remembers the colour drawn from a cover so it need not be recomputed on the next launch.</summary>
    public Task RememberAccentAsync(GameId game, uint accentArgb, CancellationToken cancellationToken = default)
        => store.SetAccentAsync(game, accentArgb, cancellationToken);

    public async Task ClearCacheAsync(CancellationToken cancellationToken = default)
    {
        cache.Clear();
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> FetchMissingAsync(IActivityProgress progress)
    {
        var missing = library.Current.Entries
            .Where(entry => PathFor(entry) is null)
            .Select(entry => (entry, locations: Locations(entry).ToArray()))
            .Where(item => item.locations.Length > 0)
            .ToArray();
        if (missing.Length == 0) return "All available cover art is cached.";

        progress.Phase("Downloading cover art", missing.Length);
        var cached = 0;
        var options = new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = progress.Cancellation };
        await Parallel.ForEachAsync(missing, options, async (item, token) =>
        {
            foreach (var location in item.locations)
            {
                try
                {
                    var key = await cache.CacheAsync(location, token).ConfigureAwait(false);
                    await store.SetArtworkAsync(item.entry.Id, new CoverArt(location, key, null, time.GetUtcNow()), token).ConfigureAwait(false);
                    Interlocked.Increment(ref cached);
                    break;
                }
                catch (Exception exception) when (exception is HttpRequestException or IOException)
                {
                    // Artwork is optional enrichment; try the next copy's source.
                }
            }

            progress.Advance(item.entry.Title);
        }).ConfigureAwait(false);

        await library.RefreshAsync(progress.Cancellation).ConfigureAwait(false);
        var unavailable = missing.Length - cached;
        var found = cached switch { 0 => "No new covers found", 1 => "Downloaded 1 cover", _ => $"Downloaded {cached:N0} covers" };
        return unavailable switch
        {
            0 => found + ".",
            1 => found + "; 1 game has no cover available yet.",
            _ => $"{found}; {unavailable:N0} games have no cover available yet.",
        };
    }

    private IEnumerable<Uri> Locations(LibraryEntry entry)
    {
        var copies = entry.Preferred is { } preferred ? entry.Copies.OrderByDescending(copy => copy == preferred.Copy) : entry.Copies.AsEnumerable();
        return copies.SelectMany(copy => _sources.Select(source => source.Locate(copy))).OfType<Uri>().Distinct();
    }
}
