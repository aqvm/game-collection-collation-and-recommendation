using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    /// <summary>
    /// Records an observation and brings the platform's copies in line with it. Idempotent: reconciling the
    /// same observation twice changes nothing the second time. Copies the platform stopped reporting are
    /// marked missing, never deleted, because a platform's silence is not proof of lost ownership.
    /// </summary>
    public Task<ReconcileResult> ReconcileAsync(OwnershipObservation observation, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync(
                "INSERT INTO observation (platform, account_id, observed_at, payload) VALUES ($platform, $account, $at, $payload);",
                new { platform = observation.Platform, account = observation.AccountId, at = observation.ObservedAt, payload = observation.RawPayload },
                transaction, cancellationToken).ConfigureAwait(false);

            var existing = (await connection.QueryAsync($"SELECT {CopyColumns} FROM copy c WHERE c.platform = $platform;", ReadCopy,
                new { platform = observation.Platform }, transaction, cancellationToken).ConfigureAwait(false))
                .ToDictionary(copy => copy.Key.ProductId, StringComparer.Ordinal);
            var source = $"Reported by {observation.Platform}";
            int added = 0, updated = 0, unchanged = 0;

            foreach (var observed in observation.Copies.DistinctBy(copy => copy.ProductId))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!existing.Remove(observed.ProductId, out var known))
                {
                    var game = NewGame(observed.Title, LifecycleState.Unknown, Provenance.Default, excluded: false, observation.ObservedAt);
                    await InsertGameAsync(connection, transaction, game, cancellationToken).ConfigureAwait(false);
                    await InsertCopyAsync(connection, transaction, new PlatformCopy(new CopyKey(observation.Platform, observed.ProductId), game.Id, observed.Title,
                        OwnershipNature.Owned, CopyOrigin.Observed, observed.PlaytimeMinutes, source, observation.ObservedAt, observed.LastPlayedAt), cancellationToken).ConfigureAwait(false);
                    added++;
                }
                else if (known.Title == observed.Title && known.PlaytimeMinutes == observed.PlaytimeMinutes && known.LastPlayedAt == observed.LastPlayedAt && known is { IsMissing: false, IsManual: false })
                {
                    unchanged++;
                }
                else
                {
                    await connection.ExecuteAsync("""
                        UPDATE copy SET title = $title, playtime_minutes = $minutes, last_played_at = $played, observed_at = $at,
                                        origin = 'Observed', playtime_source = $source, missing_since = NULL
                        WHERE platform = $platform AND product_id = $product;
                        """,
                        new { title = observed.Title, minutes = observed.PlaytimeMinutes, played = observed.LastPlayedAt, at = observation.ObservedAt, source, platform = observation.Platform, product = observed.ProductId },
                        transaction, cancellationToken).ConfigureAwait(false);
                    updated++;
                }
            }

            var vanished = existing.Values.Where(copy => copy is { IsManual: false, IsMissing: false }).ToArray();
            foreach (var copy in vanished)
                await connection.ExecuteAsync("UPDATE copy SET missing_since = $at WHERE platform = $platform AND product_id = $product;",
                    new { at = observation.ObservedAt, platform = copy.Platform, product = copy.Key.ProductId }, transaction, cancellationToken).ConfigureAwait(false);

            await FollowCopyTitlesAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            await AttributePlayAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            return new ReconcileResult(added, updated, unchanged, vanished.Length);
        }, cancellationToken);

    public Task<IReadOnlyList<ImportOutcome>> PlanManualImportAsync(IReadOnlyList<ManualCopyEntry> entries, CancellationToken cancellationToken)
        => database.TransactAsync<IReadOnlyList<ImportOutcome>>(async (connection, transaction) =>
        {
            var outcomes = new List<ImportOutcome>(entries.Count);
            for (var index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                var origin = await OriginOfAsync(connection, transaction, entry, cancellationToken).ConfigureAwait(false);
                outcomes.Add(origin switch
                {
                    null => new(index + 1, entry.Title, ImportAction.Create, $"Adds a new {entry.Platform} copy."),
                    CopyOrigin.Manual => new(index + 1, entry.Title, ImportAction.Update, "Updates the copy you entered earlier."),
                    _ => new(index + 1, entry.Title, ImportAction.Reject, $"{entry.Platform} already reports this product. Platform facts cannot be overwritten by an import."),
                });
            }

            return outcomes;
        }, cancellationToken);

    public Task<ImportResult> ImportManualAsync(IReadOnlyList<ManualCopyEntry> entries, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            var now = time.GetUtcNow();
            int created = 0, updated = 0;
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var provenance = entry.State == LifecycleState.Unknown ? Provenance.Default : Provenance.Imported;
                var minutes = entry.PlaytimeMinutes ?? 0;
                var source = entry.PlaytimeMinutes is null ? "Not recorded" : entry.PlaytimeSource!.Trim();
                switch (await OriginOfAsync(connection, transaction, entry, cancellationToken).ConfigureAwait(false))
                {
                    case null:
                        var game = NewGame(entry.Title.Trim(), entry.State, provenance, entry.Excluded, now);
                        await InsertGameAsync(connection, transaction, game, cancellationToken).ConfigureAwait(false);
                        var key = new CopyKey(entry.Platform.Trim(), string.IsNullOrWhiteSpace(entry.ProductId) ? $"manual:{Guid.NewGuid():N}" : entry.ProductId.Trim());
                        await InsertCopyAsync(connection, transaction, new PlatformCopy(key, game.Id, entry.Title.Trim(), entry.Ownership, CopyOrigin.Manual, minutes, source, now,
                            Note: string.IsNullOrEmpty(entry.Note) ? null : entry.Note), cancellationToken).ConfigureAwait(false);
                        created++;
                        break;

                    case CopyOrigin.Manual:
                        await connection.ExecuteAsync("""
                            UPDATE copy SET title = $title, ownership = $ownership, playtime_minutes = $minutes, playtime_source = $source, observed_at = $at,
                                            note = CASE WHEN $note IS NULL THEN note WHEN $note = '' THEN NULL ELSE $note END
                            WHERE platform = $platform AND product_id = $product;
                            UPDATE game SET state = $state, state_source = $provenance, state_changed_at = $at, excluded = $excluded
                            WHERE id = (SELECT game_id FROM copy WHERE platform = $platform AND product_id = $product);
                            """,
                            new
                            {
                                title = entry.Title.Trim(),
                                ownership = entry.Ownership,
                                minutes,
                                source,
                                at = now,
                                note = entry.Note,
                                platform = entry.Platform.Trim(),
                                product = entry.ProductId!.Trim(),
                                state = entry.State,
                                provenance,
                                excluded = entry.Excluded,
                            },
                            transaction, cancellationToken).ConfigureAwait(false);
                        updated++;
                        break;

                    default:
                        throw new InvalidOperationException($"{entry.Platform} already reports “{entry.Title}”; nothing was imported.");
                }
            }

            await FollowCopyTitlesAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            return new ImportResult(created, updated);
        }, cancellationToken);

    public Task SetAchievementsAsync(CopyKey copy, AchievementProgress? progress, DateTimeOffset checkedAt, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync("""
            UPDATE copy SET achievements_unlocked = $unlocked, achievements_total = $total,
                            achievements_checked_at = $at, achievements_checked_playtime = playtime_minutes
            WHERE platform = $platform AND product_id = $product;
            """,
            new { unlocked = progress?.Unlocked, total = progress?.Total, at = checkedAt, platform = copy.Platform, product = copy.ProductId },
            transaction, cancellationToken), cancellationToken);

    public Task<IReadOnlyList<CopyKey>> CopiesNeedingAchievementCheckAsync(string platform, CancellationToken cancellationToken)
        => database.TransactAsync<IReadOnlyList<CopyKey>>(async (connection, transaction) => await connection.QueryAsync("""
            SELECT platform, product_id FROM copy
            WHERE platform = $platform AND origin = 'Observed' AND missing_since IS NULL AND playtime_minutes > 0
              AND (achievements_checked_at IS NULL OR achievements_checked_playtime IS NOT playtime_minutes)
            ORDER BY playtime_minutes DESC;
            """,
            row => new CopyKey(row.Text("platform"), row.Text("product_id")), new { platform }, transaction, cancellationToken).ConfigureAwait(false), cancellationToken);

    public Task DeletePlatformDataAsync(string platform, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync("""
            DELETE FROM observation WHERE platform = $platform;
            DELETE FROM sync_run WHERE platform = $platform;
            DELETE FROM dlc_check WHERE $platform = 'Steam';
            DELETE FROM dlc_choice WHERE $platform = 'Steam';
            DELETE FROM copy WHERE platform = $platform;
            DELETE FROM game WHERE merged_into IS NULL AND NOT EXISTS (SELECT 1 FROM copy WHERE copy.game_id = game.id);
            """, new { platform }, transaction, cancellationToken), cancellationToken);

    /// <summary>
    /// A game with a single copy goes by that copy's title, so a corrected name reaches the whole app. A merged game
    /// keeps the title of the game it was merged into, a separated game keeps the title the person gave it, and the
    /// stand-in used when a platform leaves a name out (“Steam app 620”) never replaces a real title.
    /// </summary>
    private static Task<int> FollowCopyTitlesAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
        => connection.ExecuteAsync("""
            UPDATE game SET title = only_copy.title
            FROM (SELECT game_id, MIN(title) AS title, MIN(platform || ' app ' || product_id) AS stand_in
                  FROM copy GROUP BY game_id HAVING COUNT(*) = 1) AS only_copy
            WHERE only_copy.game_id = game.id AND game.title <> only_copy.title AND only_copy.title <> only_copy.stand_in
              AND NOT EXISTS (SELECT 1 FROM identity_decision WHERE kind = 'Split' AND target_game = game.id);
            """, transaction: transaction, cancellationToken: cancellationToken);

    private static Game NewGame(string title, LifecycleState state, Provenance provenance, bool excluded, DateTimeOffset at)
        => LifecyclePolicy.IsPlaytestTitle(title)
            ? new Game(GameId.New(), title, new Lifecycle(LifecycleState.Playtest, Provenance.Inferred, at), excluded, at)
            : new Game(GameId.New(), title, new Lifecycle(state, provenance, at), excluded, at);

    private static async Task<CopyOrigin?> OriginOfAsync(SqliteConnection connection, SqliteTransaction transaction, ManualCopyEntry entry, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(entry.ProductId)) return null;
        var origin = await connection.SingleOrDefaultAsync("SELECT origin FROM copy WHERE platform = $platform AND product_id = $product;",
            row => row.Text("origin"), new { platform = entry.Platform.Trim(), product = entry.ProductId.Trim() }, transaction, cancellationToken).ConfigureAwait(false);
        return origin is null ? null : Enum.Parse<CopyOrigin>(origin);
    }

    private static Task<int> InsertCopyAsync(SqliteConnection connection, SqliteTransaction transaction, PlatformCopy copy, CancellationToken cancellationToken)
        => connection.ExecuteAsync("""
            INSERT INTO copy (platform, product_id, game_id, title, ownership, origin, playtime_minutes, playtime_source, observed_at, last_played_at, note)
            VALUES ($platform, $product, $game, $title, $ownership, $origin, $minutes, $source, $observed, $played, $note);
            """,
            new
            {
                platform = copy.Platform,
                product = copy.Key.ProductId,
                game = copy.GameId,
                title = copy.Title,
                ownership = copy.Ownership,
                origin = copy.Origin,
                minutes = copy.PlaytimeMinutes,
                source = copy.PlaytimeSource,
                observed = copy.ObservedAt,
                played = copy.LastPlayedAt,
                note = copy.Note,
            },
            transaction, cancellationToken);
}
