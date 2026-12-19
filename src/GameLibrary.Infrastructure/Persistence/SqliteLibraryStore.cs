using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

/// <summary>
/// The library's SQLite store. Each port it implements lives in its own partial file; this file holds the
/// one consistent read of the whole library and the row mappings every part shares.
/// </summary>
public sealed partial class SqliteLibraryStore(Database database, TimeProvider time)
    : ILibraryStore, ICurationStore, IIdentityStore, IOwnershipStore, IArtworkStore, IConnectionStore, ISettingsStore, IResearchStore, IRecommendationStore, ITagMeaningStore, IDlcStore, IInsightStore
{
    private const string GameColumns = "g.id, g.title, g.state, g.state_source, g.state_changed_at, g.excluded, g.added_at";

    private const string CopyColumns = """
        c.platform, c.product_id, c.game_id, c.title, c.ownership, c.origin, c.playtime_minutes, c.playtime_source, c.observed_at,
        c.last_played_at, c.achievements_unlocked, c.achievements_total, c.note, c.missing_since
        """;

    public Task<LibrarySnapshot> LoadAsync(CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            var games = await connection.QueryAsync($"SELECT {GameColumns} FROM game g WHERE g.merged_into IS NULL;", ReadGame, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            var copies = await connection.QueryAsync($"SELECT {CopyColumns} FROM copy c JOIN game g ON g.id = c.game_id WHERE g.merged_into IS NULL;", ReadCopy, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            var backlog = await connection.QueryAsync("SELECT b.game_id, b.pinned_position, b.removed_at FROM backlog b JOIN game g ON g.id = b.game_id WHERE g.merged_into IS NULL;", ReadBacklog, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            var relationships = await connection.QueryAsync("SELECT id, from_game, to_game, kind, created_at FROM relationship;", ReadRelationship, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            var decisions = await connection.QueryAsync("SELECT id, kind, source_game, target_game, details, reason, decided_at, reverted_at FROM identity_decision;", ReadDecision, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            var artwork = await connection.QueryAsync("SELECT game_id, source_uri, cache_key, accent_argb, updated_at FROM cover_art;", row => (Game: row.GameId("game_id"), Art: ReadArtwork(row)), transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            var (evidence, overrides, attempts) = await LoadResearchAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            var (recommendations, never) = await LoadRecommendationsAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            var meanings = await LoadTagMeaningsAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            var (dlc, dlcChoices) = await LoadDlcAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            return new LibrarySnapshot(games, copies, backlog, relationships, decisions, artwork.ToDictionary(item => item.Game, item => item.Art), evidence, overrides, attempts, recommendations, never, meanings)
            {
                Dlc = dlc,
                DlcChoices = dlcChoices,
            };
        }, cancellationToken);

    private static Game ReadGame(Row row) => new(
        row.GameId("id"),
        row.Text("title"),
        new Lifecycle(row.Enum<LifecycleState>("state"), row.Enum<Provenance>("state_source"), row.Time("state_changed_at")),
        row.Flag("excluded"),
        row.Time("added_at"));

    private static PlatformCopy ReadCopy(Row row) => new(
        new CopyKey(row.Text("platform"), row.Text("product_id")),
        row.GameId("game_id"),
        row.Text("title"),
        row.Enum<OwnershipNature>("ownership"),
        row.Enum<CopyOrigin>("origin"),
        row.Int("playtime_minutes"),
        row.Text("playtime_source"),
        row.Time("observed_at"),
        row.TimeOrNull("last_played_at"),
        row.IntOrNull("achievements_total") is { } total ? new AchievementProgress(row.Int("achievements_unlocked"), total) : null,
        row.TextOrNull("note"),
        row.TimeOrNull("missing_since"));

    private static BacklogCuration ReadBacklog(Row row) => new(row.GameId("game_id"), row.IntOrNull("pinned_position"), row.TimeOrNull("removed_at"));

    private static GameRelationship ReadRelationship(Row row)
        => new(row.Guid("id"), row.GameId("from_game"), row.GameId("to_game"), row.Enum<RelationshipKind>("kind"), row.Time("created_at"));

    private static CoverArt ReadArtwork(Row row)
        => new(new Uri(row.Text("source_uri")), row.Text("cache_key"), row.LongOrNull("accent_argb") is { } argb ? (uint)argb : null, row.Time("updated_at"));

    private static async Task<Game?> FindLiveGameAsync(SqliteConnection connection, SqliteTransaction transaction, GameId id, CancellationToken cancellationToken)
        => await connection.SingleOrDefaultAsync($"SELECT {GameColumns} FROM game g WHERE g.id = $id AND g.merged_into IS NULL;", ReadGame, new { id }, transaction, cancellationToken).ConfigureAwait(false);

    private static async Task<Game> RequireLiveGameAsync(SqliteConnection connection, SqliteTransaction transaction, GameId id, CancellationToken cancellationToken)
        => await FindLiveGameAsync(connection, transaction, id, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("That game no longer exists or was merged into another. Refresh and try again.");

    private static async Task InsertGameAsync(SqliteConnection connection, SqliteTransaction transaction, Game game, CancellationToken cancellationToken)
        => await connection.ExecuteAsync("""
            INSERT INTO game (id, title, state, state_source, state_changed_at, excluded, added_at)
            VALUES ($id, $title, $state, $source, $changed, $excluded, $added);
            """,
            new { id = game.Id, title = game.Title, state = game.State, source = game.Lifecycle.Source, changed = game.Lifecycle.ChangedAt, excluded = game.IsExcluded, added = game.AddedAt },
            transaction, cancellationToken).ConfigureAwait(false);

    private static async Task SaveLifecycleAsync(SqliteConnection connection, SqliteTransaction transaction, GameId id, Lifecycle lifecycle, CancellationToken cancellationToken)
        => await connection.ExecuteAsync(
            "UPDATE game SET state = $state, state_source = $source, state_changed_at = $changed WHERE id = $id;",
            new { id, state = lifecycle.State, source = lifecycle.Source, changed = lifecycle.ChangedAt },
            transaction, cancellationToken).ConfigureAwait(false);

    private static async Task<BacklogCuration> LoadBacklogAsync(SqliteConnection connection, SqliteTransaction transaction, GameId id, CancellationToken cancellationToken)
        => await connection.SingleOrDefaultAsync("SELECT game_id, pinned_position, removed_at FROM backlog WHERE game_id = $id;", ReadBacklog, new { id }, transaction, cancellationToken).ConfigureAwait(false)
            ?? BacklogCuration.Default(id);

    /// <summary>Stores a curation; a default curation is stored as the absence of a row.</summary>
    private static async Task SaveBacklogAsync(SqliteConnection connection, SqliteTransaction transaction, BacklogCuration curation, CancellationToken cancellationToken)
    {
        if (curation is { IsPinned: false, IsRemoved: false })
        {
            await connection.ExecuteAsync("DELETE FROM backlog WHERE game_id = $id;", new { id = curation.GameId }, transaction, cancellationToken).ConfigureAwait(false);
            return;
        }

        await connection.ExecuteAsync("""
            INSERT INTO backlog (game_id, pinned_position, removed_at) VALUES ($id, $pinned, $removed)
            ON CONFLICT (game_id) DO UPDATE SET pinned_position = excluded.pinned_position, removed_at = excluded.removed_at;
            """,
            new { id = curation.GameId, pinned = curation.PinnedPosition, removed = curation.RemovedAt },
            transaction, cancellationToken).ConfigureAwait(false);
    }
}
