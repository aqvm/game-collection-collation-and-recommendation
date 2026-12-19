using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Insights;

/// <summary>Chooses what to say about the library, and remembers what has been said so it does not repeat itself.</summary>
public sealed class InsightService(IInsightStore store, TimeProvider time)
{
    /// <summary>Everything that can be said about the library as it stands.</summary>
    public IReadOnlyList<Insight> Observe(LibraryView view) => InsightPolicy.Observe(
    [
        .. view.Active.Select(entry => new InsightGame(
            entry.Id,
            entry.Title,
            entry.PlaytimeMinutes,
            entry.LastPlayedAt,
            entry.Copies.Any(copy => copy.Platform == Platforms.Steam),
            entry.Game.State,
            entry.BestAchievements,
            [.. entry.Evidence.SelectMany(evidence => evidence.Tags).Select(tag => tag.Name).Distinct(StringComparer.OrdinalIgnoreCase)])),
    ], time.GetUtcNow());

    /// <summary>The next insight to show, recorded as shown, or null when there is nothing to say.</summary>
    public async Task<Insight?> NextAsync(LibraryView view, CancellationToken cancellationToken = default)
    {
        var history = await store.LoadInsightSightingsAsync(cancellationToken).ConfigureAwait(false);
        var next = InsightPolicy.Next(Observe(view), history);
        if (next is not null)
            await store.SaveInsightSightingAsync(new InsightSighting(next.Key, next.Template, time.GetUtcNow()), cancellationToken).ConfigureAwait(false);
        return next;
    }
}
