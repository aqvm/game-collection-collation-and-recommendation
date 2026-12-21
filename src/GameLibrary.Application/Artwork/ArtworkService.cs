using System.Collections.Concurrent;
using System.Text.Json;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;

namespace GameLibrary.Application.Artwork;

/// <summary>Downloads missing cover art in the background and keeps it in a bounded local cache.</summary>
public sealed class ArtworkService(
    IArtworkCache cache,
    IEnumerable<IArtworkSource> sources,
    IArtworkStore store,
    LibraryState library,
    ActivityCenter activity,
    TimeProvider time,
    IArtworkSearch? search = null)
{
    public const string FetchKind = "artwork";
    private const int Concurrency = 4;
    private readonly IArtworkSource[] _sources = [.. sources];

    /// <summary>The cached image for a game, or null while none is available.</summary>
    public string? PathFor(LibraryEntry entry) => entry.Artwork is { } artwork ? cache.PathFor(artwork.CacheKey) : null;

    public long CacheSizeInBytes => cache.SizeInBytes;

    public async Task<ActivityStatus> FetchMissingAsync()
    {
        // A run already under way took its list before this was asked, so newer games need one more run after it.
        var underWay = activity.IsRunning(FetchKind);
        var status = await StartFetch().ConfigureAwait(false);
        return underWay && status.State == ActivityState.Completed ? await StartFetch().ConfigureAwait(false) : status;
    }

    private Task<ActivityStatus> StartFetch() => activity.Start(FetchKind, "Fetching cover art", FetchMissingAsync);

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
        var uncovered = library.Current.Entries.Where(entry => PathFor(entry) is null).ToArray();
        if (uncovered.Length == 0) return "All available cover art is cached.";

        PlatformCopy[] copies = [.. uncovered.SelectMany(entry => entry.Copies)];
        foreach (var source in _sources)
            await source.PrepareAsync(copies, progress.Cancellation).ConfigureAwait(false);
        var missing = uncovered.Select(entry => (entry, locations: Locations(entry).ToArray())).ToArray();

        progress.Phase("Downloading cover art", missing.Length);
        var cached = 0;
        var unmatched = new ConcurrentQueue<LibraryEntry>();
        var options = new ParallelOptions { MaxDegreeOfParallelism = Concurrency, CancellationToken = progress.Cancellation };
        await Parallel.ForEachAsync(missing, options, async (item, token) =>
        {
            var found = false;
            foreach (var location in item.locations)
                if (found = await TryCacheAsync(item.entry, location, token).ConfigureAwait(false))
                    break;
            if (found) Interlocked.Increment(ref cached);
            else unmatched.Enqueue(item.entry);
            progress.Advance(item.entry.Title);
        }).ConfigureAwait(false);

        cached += await SearchAsync([.. unmatched], progress).ConfigureAwait(false);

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

    private async Task<bool> TryCacheAsync(LibraryEntry entry, Uri location, CancellationToken token)
    {
        try
        {
            var key = await cache.CacheAsync(location, token).ConfigureAwait(false);
            await store.SetArtworkAsync(entry.Id, new CoverArt(location, key, null, time.GetUtcNow()), token).ConfigureAwait(false);
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            // Artwork is optional enrichment.
            return false;
        }
    }

    private async Task<int> SearchAsync(IReadOnlyList<LibraryEntry> entries, IActivityProgress progress)
    {
        if (search is null || entries.Count == 0) return 0;
        IReadOnlyDictionary<GameId, Uri> found;
        try
        {
            found = await search.FindAsync([.. entries.Select(entry => (entry.Id, entry.Title))], progress.Cancellation).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or JsonException or SourceRefusedException or SourceBusyException)
        {
            return 0;
        }

        var cached = 0;
        foreach (var entry in entries)
            if (found.TryGetValue(entry.Id, out var location) && await TryCacheAsync(entry, location, progress.Cancellation).ConfigureAwait(false))
                cached++;
        return cached;
    }

    private IEnumerable<Uri> Locations(LibraryEntry entry)
    {
        var copies = entry.Preferred is { } preferred ? entry.Copies.OrderByDescending(copy => copy == preferred.Copy) : entry.Copies.AsEnumerable();
        return copies.SelectMany(copy => _sources.Select(source => source.Locate(copy))).OfType<Uri>().Distinct();
    }
}
