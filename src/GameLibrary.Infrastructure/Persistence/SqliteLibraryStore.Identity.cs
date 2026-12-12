using System.Text.Json;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    private static readonly JsonSerializerOptions DetailsJson = new(JsonSerializerDefaults.Web);

    public Task<IdentityDecision> MergeAsync(GameId source, GameId target, string reason, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            if (source == target) throw new InvalidOperationException("A game cannot be merged into itself.");
            var from = await RequireLiveGameAsync(connection, transaction, source, cancellationToken).ConfigureAwait(false);
            var into = await RequireLiveGameAsync(connection, transaction, target, cancellationToken).ConfigureAwait(false);
            var targetBacklog = await LoadBacklogAsync(connection, transaction, target, cancellationToken).ConfigureAwait(false);
            var sourceBacklog = await LoadBacklogAsync(connection, transaction, source, cancellationToken).ConfigureAwait(false);
            var copies = await CopyKeysOfAsync(connection, transaction, source, cancellationToken).ConfigureAwait(false);
            var relationships = await connection.QueryAsync(
                "SELECT id, CASE WHEN from_game = $source THEN 'from' ELSE 'to' END AS side FROM relationship WHERE from_game = $source OR to_game = $source;",
                row => new MovedRelationship(row.Guid("id"), row.Text("side")), new { source }, transaction, cancellationToken).ConfigureAwait(false);

            await connection.ExecuteAsync("""
                UPDATE copy SET game_id = $target WHERE game_id = $source;
                UPDATE OR IGNORE relationship SET from_game = $target WHERE from_game = $source AND to_game <> $target;
                UPDATE OR IGNORE relationship SET to_game = $target WHERE to_game = $source AND from_game <> $target;
                """, new { source, target }, transaction, cancellationToken).ConfigureAwait(false);
            // Whatever could not move repeats one the target already has, or joined the two games being merged.
            var dropped = await connection.QueryAsync(
                "SELECT id, from_game, to_game, kind, created_at FROM relationship WHERE from_game = $source OR to_game = $source;",
                ReadRelationship, new { source }, transaction, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync("""
                DELETE FROM relationship WHERE from_game = $source OR to_game = $source;
                UPDATE game SET merged_into = $target WHERE id = $source;
                """, new { source, target }, transaction, cancellationToken).ConfigureAwait(false);

            var lifecycle = MergeRules.Lifecycle(from, into);
            var backlog = MergeRules.Backlog(sourceBacklog, targetBacklog);
            await SaveLifecycleAsync(connection, transaction, target, lifecycle, cancellationToken).ConfigureAwait(false);
            await SaveBacklogAsync(connection, transaction, backlog, cancellationToken).ConfigureAwait(false);

            var details = new DecisionDetails(copies, relationships, into.Lifecycle, lifecycle, targetBacklog, backlog, dropped);
            return await RecordDecisionAsync(connection, transaction, IdentityDecisionKind.Merge, source, target, details, reason, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IdentityDecision> SplitAsync(CopyKey copy, string title, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            var owner = await connection.SingleOrDefaultAsync(
                "SELECT game_id FROM copy WHERE platform = $platform AND product_id = $product;",
                row => row.GameId("game_id"), new { platform = copy.Platform, product = copy.ProductId }, transaction, cancellationToken).ConfigureAwait(false);
            if (owner == default) throw new InvalidOperationException("That copy no longer exists. Refresh and try again.");
            var game = await RequireLiveGameAsync(connection, transaction, owner, cancellationToken).ConfigureAwait(false);
            if ((await CopyKeysOfAsync(connection, transaction, owner, cancellationToken).ConfigureAwait(false)).Count < 2)
                throw new InvalidOperationException("Only a game with more than one copy can be split.");

            var separated = game with { Id = GameId.New(), Title = title };
            await InsertGameAsync(connection, transaction, separated, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync("UPDATE copy SET game_id = $id WHERE platform = $platform AND product_id = $product;",
                new { id = separated.Id, platform = copy.Platform, product = copy.ProductId }, transaction, cancellationToken).ConfigureAwait(false);
            return await RecordDecisionAsync(connection, transaction, IdentityDecisionKind.Split, owner, separated.Id, new DecisionDetails([copy], [], null, null, null, null), $"Separated the {copy.Platform} copy as “{title}”.", cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task<IdentityDecision> KeepSeparateAsync(GameId first, GameId second, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            await RequireLiveGameAsync(connection, transaction, first, cancellationToken).ConfigureAwait(false);
            await RequireLiveGameAsync(connection, transaction, second, cancellationToken).ConfigureAwait(false);
            return await RecordDecisionAsync(connection, transaction, IdentityDecisionKind.KeepSeparate, first, second, new DecisionDetails([], [], null, null, null, null), "Confirmed as different games.", cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task RevertAsync(Guid decisionId, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            var row = await connection.SingleOrDefaultAsync(
                "SELECT id, kind, source_game, target_game, details, reason, decided_at, reverted_at FROM identity_decision WHERE id = $id;",
                row => (Decision: ReadDecision(row), Details: ReadDetails(row.Text("details"))), new { id = decisionId }, transaction, cancellationToken).ConfigureAwait(false);
            if (row.Decision is null) throw new InvalidOperationException("That decision no longer exists.");
            if (row.Decision.IsReverted) throw new InvalidOperationException("That decision was already undone.");

            switch (row.Decision.Kind)
            {
                case IdentityDecisionKind.Merge:
                    await RevertMergeAsync(connection, transaction, row.Decision, row.Details, cancellationToken).ConfigureAwait(false);
                    break;
                case IdentityDecisionKind.Split:
                    await RevertSplitAsync(connection, transaction, row.Decision, cancellationToken).ConfigureAwait(false);
                    break;
                case IdentityDecisionKind.KeepSeparate:
                    break;
                default:
                    throw new InvalidOperationException($"Unknown identity decision kind {row.Decision.Kind}.");
            }

            await connection.ExecuteAsync("UPDATE identity_decision SET reverted_at = $at WHERE id = $id;", new { id = decisionId, at = time.GetUtcNow() }, transaction, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    /// <summary>
    /// Revives the merged game with its own copies and relationships. The surviving game's lifecycle and
    /// backlog return to their pre-merge values only if nothing has changed them since the merge.
    /// </summary>
    private static async Task RevertMergeAsync(SqliteConnection connection, SqliteTransaction transaction, IdentityDecision decision, DecisionDetails details, CancellationToken cancellationToken)
    {
        if (details.Copies.Count == 0) throw new InvalidOperationException("This merge predates undo support and cannot be reversed automatically. Split the copies instead.");
        var holder = await ResolveLiveAsync(connection, transaction, decision.Target, cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("UPDATE game SET merged_into = NULL WHERE id = $id;", new { id = decision.Source }, transaction, cancellationToken).ConfigureAwait(false);
        foreach (var copy in details.Copies)
            await connection.ExecuteAsync("UPDATE copy SET game_id = $source WHERE platform = $platform AND product_id = $product AND game_id = $holder;",
                new { source = decision.Source, holder, platform = copy.Platform, product = copy.ProductId }, transaction, cancellationToken).ConfigureAwait(false);
        foreach (var moved in details.Relationships)
        {
            var column = moved.Side == "from" ? "from_game" : "to_game";
            await connection.ExecuteAsync($"UPDATE OR IGNORE relationship SET {column} = $source WHERE id = $id AND {column} = $holder;",
                new { source = decision.Source, holder, id = moved.Id }, transaction, cancellationToken).ConfigureAwait(false);
        }
        foreach (var dropped in details.DroppedRelationships ?? [])
            await RestoreRelationshipAsync(connection, transaction, dropped, decision.Source, cancellationToken).ConfigureAwait(false);

        if (holder != decision.Target) return;
        var current = await FindLiveGameAsync(connection, transaction, holder, cancellationToken).ConfigureAwait(false);
        if (current?.Lifecycle == details.MergedLifecycle && details.TargetLifecycleBefore is { } lifecycle)
            await SaveLifecycleAsync(connection, transaction, holder, lifecycle, cancellationToken).ConfigureAwait(false);
        if (await LoadBacklogAsync(connection, transaction, holder, cancellationToken).ConfigureAwait(false) == details.MergedBacklog && details.TargetBacklogBefore is { } backlog)
            await SaveBacklogAsync(connection, transaction, backlog, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Puts back a relationship a merge had to drop. Its other game may have been merged since, in which case the
    /// survivor takes its place, or deleted, in which case there is nothing left to relate.
    /// </summary>
    private static async Task RestoreRelationshipAsync(SqliteConnection connection, SqliteTransaction transaction, GameRelationship dropped, GameId revived, CancellationToken cancellationToken)
    {
        var other = dropped.Other(revived);
        var exists = await connection.SingleOrDefaultAsync("SELECT id FROM game WHERE id = $other;", row => row.Text("id"), new { other }, transaction, cancellationToken).ConfigureAwait(false);
        if (exists is null) return;
        other = await ResolveLiveAsync(connection, transaction, other, cancellationToken).ConfigureAwait(false);
        var (from, to) = dropped.From == revived ? (revived, other) : (other, revived);
        await connection.ExecuteAsync(
            "INSERT OR IGNORE INTO relationship (id, from_game, to_game, kind, created_at) VALUES ($id, $from, $to, $kind, $at);",
            new { id = dropped.Id, from, to, kind = dropped.Kind, at = dropped.CreatedAt }, transaction, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Returns the separated copy to its original game; the separated game goes if it is left empty.</summary>
    private static async Task RevertSplitAsync(SqliteConnection connection, SqliteTransaction transaction, IdentityDecision decision, CancellationToken cancellationToken)
    {
        var home = await ResolveLiveAsync(connection, transaction, decision.Source, cancellationToken).ConfigureAwait(false);
        var separated = await ResolveLiveAsync(connection, transaction, decision.Target, cancellationToken).ConfigureAwait(false);
        foreach (var copy in decision.CopiesMoved)
            await connection.ExecuteAsync("UPDATE copy SET game_id = $home WHERE platform = $platform AND product_id = $product AND game_id = $separated;",
                new { home, separated, platform = copy.Platform, product = copy.ProductId }, transaction, cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("DELETE FROM game WHERE id = $separated AND NOT EXISTS (SELECT 1 FROM copy WHERE game_id = $separated);",
            new { separated }, transaction, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Follows merges forward to the game that currently holds an identity's copies.</summary>
    private static async Task<GameId> ResolveLiveAsync(SqliteConnection connection, SqliteTransaction transaction, GameId id, CancellationToken cancellationToken)
    {
        for (var hops = 0; hops < 64; hops++)
        {
            var next = await connection.SingleOrDefaultAsync("SELECT merged_into FROM game WHERE id = $id;", row => row.TextOrNull("merged_into") ?? string.Empty, new { id }, transaction, cancellationToken).ConfigureAwait(false);
            if (next is null) throw new InvalidOperationException("A game in this decision no longer exists, so it cannot be undone.");
            if (next.Length == 0) return id;
            id = GameId.Parse(next);
        }

        throw new InvalidOperationException("The merge history is circular and cannot be followed.");
    }

    private static async Task<List<CopyKey>> CopyKeysOfAsync(SqliteConnection connection, SqliteTransaction transaction, GameId game, CancellationToken cancellationToken)
        => await connection.QueryAsync("SELECT platform, product_id FROM copy WHERE game_id = $game ORDER BY platform, product_id;",
            row => new CopyKey(row.Text("platform"), row.Text("product_id")), new { game }, transaction, cancellationToken).ConfigureAwait(false);

    private async Task<IdentityDecision> RecordDecisionAsync(SqliteConnection connection, SqliteTransaction transaction, IdentityDecisionKind kind, GameId source, GameId target, DecisionDetails details, string reason, CancellationToken cancellationToken)
    {
        var decision = new IdentityDecision(Guid.NewGuid(), kind, source, target, details.Copies, reason, time.GetUtcNow());
        await connection.ExecuteAsync("""
            INSERT INTO identity_decision (id, kind, source_game, target_game, details, reason, decided_at)
            VALUES ($id, $kind, $source, $target, $details, $reason, $at);
            """,
            new { id = decision.Id, kind, source, target, details = JsonSerializer.Serialize(details, DetailsJson), reason, at = decision.DecidedAt },
            transaction, cancellationToken).ConfigureAwait(false);
        return decision;
    }

    private static IdentityDecision ReadDecision(Row row) => new(
        row.Guid("id"),
        row.Enum<IdentityDecisionKind>("kind"),
        row.GameId("source_game"),
        row.GameId("target_game"),
        ReadDetails(row.Text("details")).Copies,
        row.Text("reason"),
        row.Time("decided_at"),
        row.TimeOrNull("reverted_at"));

    private static DecisionDetails ReadDetails(string json)
        => JsonSerializer.Deserialize<DecisionDetails>(json, DetailsJson) is { Copies: not null, Relationships: not null } details ? details : DecisionDetails.Empty;

    /// <summary>What a decision changed, recorded so the decision can be reversed precisely.</summary>
    private sealed record DecisionDetails(
        IReadOnlyList<CopyKey> Copies,
        IReadOnlyList<MovedRelationship> Relationships,
        Lifecycle? TargetLifecycleBefore,
        Lifecycle? MergedLifecycle,
        BacklogCuration? TargetBacklogBefore,
        BacklogCuration? MergedBacklog,
        // Absent from merges recorded before dropped relationships were kept.
        IReadOnlyList<GameRelationship>? DroppedRelationships = null)
    {
        public static DecisionDetails Empty { get; } = new([], [], null, null, null, null);
    }

    private sealed record MovedRelationship(Guid Id, string Side);
}
