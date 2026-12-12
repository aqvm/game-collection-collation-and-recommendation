using GameLibrary.Domain;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    public Task SetLifecyclesAsync(IReadOnlyDictionary<GameId, Lifecycle> lifecycles, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            foreach (var (id, lifecycle) in lifecycles)
                await SaveLifecycleAsync(connection, transaction, id, lifecycle, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task SetExcludedAsync(IReadOnlyCollection<GameId> games, bool excluded, string reason, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            var at = time.GetUtcNow();
            foreach (var id in games)
                await connection.ExecuteAsync("""
                    UPDATE game SET excluded = $excluded WHERE id = $id AND excluded <> $excluded;
                    INSERT INTO exclusion_event (game_id, excluded, reason, changed_at) SELECT $id, $excluded, $reason, $at WHERE changes() > 0;
                    """,
                    new { id, excluded, reason, at }, transaction, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task SaveBacklogAsync(IReadOnlyCollection<BacklogCuration> curations, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            foreach (var curation in curations)
                await SaveBacklogAsync(connection, transaction, curation, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task AddRelationshipAsync(GameRelationship relationship, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            await RequireLiveGameAsync(connection, transaction, relationship.From, cancellationToken).ConfigureAwait(false);
            await RequireLiveGameAsync(connection, transaction, relationship.To, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync(
                "INSERT INTO relationship (id, from_game, to_game, kind, created_at) VALUES ($id, $from, $to, $kind, $at);",
                new { id = relationship.Id, from = relationship.From, to = relationship.To, kind = relationship.Kind, at = relationship.CreatedAt },
                transaction, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task RemoveRelationshipAsync(Guid relationshipId, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync(
            "DELETE FROM relationship WHERE id = $id;", new { id = relationshipId }, transaction, cancellationToken), cancellationToken);

    public Task SetNoteAsync(CopyKey copy, string? note, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync(
            "UPDATE copy SET note = $note WHERE platform = $platform AND product_id = $product;",
            new { note, platform = copy.Platform, product = copy.ProductId }, transaction, cancellationToken), cancellationToken);
}
