using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Application.Curation;

/// <summary>A completed change, described for the person, with the means to take it back.</summary>
public sealed record Change(string Description, Func<CancellationToken, Task>? Undo = null);

/// <summary>The person's curation of lifecycle, purgatory, backlog, relationships, and notes.</summary>
public sealed class CurationService(ICurationStore store, LibraryState library, TimeProvider time)
{
    private LibraryView View => library.Current;

    public async Task<Change> SetLifecycleAsync(IReadOnlyCollection<GameId> games, LifecycleState state, CancellationToken cancellationToken = default)
    {
        var lifecycle = new Lifecycle(state, Provenance.User, time.GetUtcNow());
        return await ChangeLifecyclesAsync(games.ToDictionary(game => game, _ => lifecycle), $"Marked {Count(games)} as {state}.", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Accepts the library's suggestion for one game, recording it as the person's own decision.</summary>
    public async Task<Change> AcceptSuggestionAsync(GameId game, CancellationToken cancellationToken = default)
    {
        var suggestion = View.Find(game)?.Suggestion ?? throw new InvalidOperationException("There is no suggestion to accept.");
        return await SetLifecycleAsync([game], suggestion.State, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies every lifecycle inference that is allowed to apply itself: only to states that no person or
    /// import chose, and never to settled states.
    /// </summary>
    public async Task<Change> ApplyInferredLifecyclesAsync(CancellationToken cancellationToken = default)
    {
        var now = time.GetUtcNow();
        var changes = View.Active
            .Where(entry => entry.Suggestion is not null && entry.Game.Lifecycle.AcceptsInference)
            .ToDictionary(entry => entry.Id, entry => new Lifecycle(entry.Suggestion!.State, Provenance.Inferred, now));
        if (changes.Count == 0) return new Change("Every lifecycle status is already up to date.");
        return await ChangeLifecyclesAsync(changes, $"Updated the status of {Count(changes.Keys)} from recorded activity.", cancellationToken).ConfigureAwait(false);
    }

    public async Task<Change> SendToPurgatoryAsync(IReadOnlyCollection<GameId> games, CancellationToken cancellationToken = default)
    {
        await store.SetExcludedAsync(games, true, "Sent to purgatory", cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change($"Sent {Count(games)} to purgatory.", token => RestoreFromPurgatoryAsync(games, token));
    }

    public async Task<Change> RestoreFromPurgatoryAsync(IReadOnlyCollection<GameId> games, CancellationToken cancellationToken = default)
    {
        await store.SetExcludedAsync(games, false, "Restored from purgatory", cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change($"Restored {Count(games)} to the library.", token => SendToPurgatoryAsync(games, token));
    }

    /// <summary>Pins games after the existing pinned games, in the order given.</summary>
    public Task<Change> PinAsync(IReadOnlyCollection<GameId> games, CancellationToken cancellationToken = default)
    {
        var pinned = PinnedOrder().Where(id => !games.Contains(id)).Concat(games).ToArray();
        return ReorderPinnedAsync(pinned, $"Pinned {Count(games)} in your backlog.", cancellationToken);
    }

    public Task<Change> UnpinAsync(IReadOnlyCollection<GameId> games, CancellationToken cancellationToken = default)
        => ReorderPinnedAsync([.. PinnedOrder().Where(id => !games.Contains(id))], $"Returned {Count(games)} to the calculated order.", cancellationToken);

    /// <summary>
    /// Moves a game to a position among the pinned games, pinning it if it was not pinned.
    /// Positions count from 1, as the person sees them; out-of-range positions land at the nearest end.
    /// </summary>
    public Task<Change> MovePinnedAsync(GameId game, int position, CancellationToken cancellationToken = default)
    {
        var order = PinnedOrder().Where(id => id != game).ToList();
        order.Insert(Math.Clamp(position - 1, 0, order.Count), game);
        return ReorderPinnedAsync(order, $"Moved {View.Find(game)?.Title ?? "the game"} to pinned position {order.IndexOf(game) + 1}.", cancellationToken);
    }

    public Task<Change> RemoveFromBacklogAsync(IReadOnlyCollection<GameId> games, CancellationToken cancellationToken = default)
        => SaveBacklogAsync(games, curation => curation with { PinnedPosition = null, RemovedAt = time.GetUtcNow() }, $"Removed {Count(games)} from your backlog.", cancellationToken);

    public Task<Change> RestoreToBacklogAsync(IReadOnlyCollection<GameId> games, CancellationToken cancellationToken = default)
        => SaveBacklogAsync(games, curation => curation with { RemovedAt = null }, $"Restored {Count(games)} to your backlog.", cancellationToken);

    public async Task<Change> RelateAsync(GameId from, GameId to, RelationshipKind kind, CancellationToken cancellationToken = default)
    {
        var existing = View.Find(from)?.Relationships.Select(related => related.Relationship) ?? [];
        var problem = RelationshipRules.Validate(from, to, kind, existing);
        if (problem is not null) throw new InvalidOperationException(problem);
        var relationship = new GameRelationship(Guid.NewGuid(), from, to, kind, time.GetUtcNow());
        await store.AddRelationshipAsync(relationship, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change("Relationship saved.", async token =>
        {
            await store.RemoveRelationshipAsync(relationship.Id, token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        });
    }

    public async Task<Change> RemoveRelationshipAsync(GameRelationship relationship, CancellationToken cancellationToken = default)
    {
        await store.RemoveRelationshipAsync(relationship.Id, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change("Relationship removed.", async token =>
        {
            await store.AddRelationshipAsync(relationship, token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        });
    }

    public async Task<Change> SetNoteAsync(CopyKey copy, string? note, CancellationToken cancellationToken = default)
    {
        await store.SetNoteAsync(copy, string.IsNullOrWhiteSpace(note) ? null : note.Trim(), cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change("Note saved.");
    }

    private async Task<Change> ChangeLifecyclesAsync(IReadOnlyDictionary<GameId, Lifecycle> changes, string description, CancellationToken cancellationToken)
    {
        var previous = changes.Keys.Select(View.Find).OfType<LibraryEntry>().ToDictionary(entry => entry.Id, entry => entry.Game.Lifecycle);
        await store.SetLifecyclesAsync(changes, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change(description, async token =>
        {
            await store.SetLifecyclesAsync(previous, token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        });
    }

    private async Task<Change> ReorderPinnedAsync(IReadOnlyList<GameId> pinnedOrder, string description, CancellationToken cancellationToken)
    {
        var positions = pinnedOrder.Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index + 1);
        var changed = View.Active
            .Select(entry => entry.Backlog)
            .Where(curation => curation.IsPinned || positions.ContainsKey(curation.GameId))
            .Select(curation => curation with
            {
                PinnedPosition = positions.TryGetValue(curation.GameId, out var position) ? position : null,
                RemovedAt = positions.ContainsKey(curation.GameId) ? null : curation.RemovedAt,
            })
            .ToArray();
        var before = Snapshot(changed.Select(curation => curation.GameId));
        await store.SaveBacklogAsync(changed, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change(description, token => RestoreBacklogAsync(before, token));
    }

    private async Task<Change> SaveBacklogAsync(IReadOnlyCollection<GameId> games, Func<BacklogCuration, BacklogCuration> change, string description, CancellationToken cancellationToken)
    {
        var before = Snapshot(games);
        await store.SaveBacklogAsync([.. before.Select(change)], cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change(description, token => RestoreBacklogAsync(before, token));
    }

    private async Task RestoreBacklogAsync(IReadOnlyCollection<BacklogCuration> curations, CancellationToken cancellationToken)
    {
        await store.SaveBacklogAsync(curations, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    private BacklogCuration[] Snapshot(IEnumerable<GameId> games)
        => [.. games.Select(id => View.Find(id)?.Backlog ?? BacklogCuration.Default(id))];

    private IEnumerable<GameId> PinnedOrder()
        => View.Active.Where(entry => entry.Backlog.IsPinned).OrderBy(entry => entry.Backlog.PinnedPosition).Select(entry => entry.Id);

    private string Count(IEnumerable<GameId> games)
    {
        var list = games.ToArray();
        return list.Length == 1 ? View.Find(list[0])?.Title ?? "1 game" : $"{list.Length} games";
    }
}
