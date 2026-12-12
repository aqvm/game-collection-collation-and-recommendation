using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    public Task SetArtworkAsync(GameId game, CoverArt artwork, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync("""
            INSERT INTO cover_art (game_id, source_uri, cache_key, accent_argb, updated_at) VALUES ($game, $source, $key, $accent, $at)
            ON CONFLICT (game_id) DO UPDATE SET source_uri = excluded.source_uri, cache_key = excluded.cache_key,
                                               accent_argb = excluded.accent_argb, updated_at = excluded.updated_at;
            """,
            new { game, source = artwork.Source.AbsoluteUri, key = artwork.CacheKey, accent = artwork.AccentArgb, at = artwork.UpdatedAt },
            transaction, cancellationToken), cancellationToken);

    public Task SetAccentAsync(GameId game, uint accentArgb, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync(
            "UPDATE cover_art SET accent_argb = $accent WHERE game_id = $game;", new { game, accent = accentArgb }, transaction, cancellationToken), cancellationToken);

    public Task<SteamConnection?> GetSteamAsync(CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.SingleOrDefaultAsync(
            "SELECT steam_id, profile_input, connected_at FROM steam_connection;",
            row => new SteamConnection(row.Text("steam_id"), row.Text("profile_input"), row.Time("connected_at")),
            transaction: transaction, cancellationToken: cancellationToken), cancellationToken);

    public Task SaveSteamAsync(SteamConnection? connection, CancellationToken cancellationToken)
        => database.TransactAsync((db, transaction) => connection is null
            ? db.ExecuteAsync("DELETE FROM steam_connection;", transaction: transaction, cancellationToken: cancellationToken)
            : db.ExecuteAsync("""
                INSERT INTO steam_connection (singleton, steam_id, profile_input, connected_at) VALUES (1, $id, $profile, $at)
                ON CONFLICT (singleton) DO UPDATE SET steam_id = excluded.steam_id, profile_input = excluded.profile_input, connected_at = excluded.connected_at;
                """,
                new { id = connection.SteamId, profile = connection.ProfileInput, at = connection.ConnectedAt }, transaction, cancellationToken), cancellationToken);

    public Task RecordSyncAsync(SyncRun run, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync(
            "INSERT INTO sync_run (platform, started_at, completed_at, health, summary) VALUES ($platform, $started, $completed, $health, $summary);",
            new { platform = run.Platform, started = run.StartedAt, completed = run.CompletedAt, health = run.Health, summary = run.Summary },
            transaction, cancellationToken), cancellationToken);

    public Task<SyncRun?> LastSyncAsync(string platform, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.SingleOrDefaultAsync(
            "SELECT platform, started_at, completed_at, health, summary FROM sync_run WHERE platform = $platform ORDER BY id DESC LIMIT 1;",
            row => new SyncRun(row.Text("platform"), row.Time("started_at"), row.Time("completed_at"), row.Enum<ConnectionHealth>("health"), row.Text("summary")),
            new { platform }, transaction, cancellationToken), cancellationToken);

    Task<AppSettings> ISettingsStore.LoadAsync(CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            var motion = await connection.SingleOrDefaultAsync("SELECT value FROM setting WHERE key = 'motion';", row => row.Text("value"),
                transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            return new AppSettings(Enum.TryParse<MotionPreference>(motion, out var preference) ? preference : AppSettings.Default.Motion);
        }, cancellationToken);

    public Task SaveAsync(AppSettings settings, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync(
            "INSERT INTO setting (key, value) VALUES ('motion', $value) ON CONFLICT (key) DO UPDATE SET value = excluded.value;",
            new { value = settings.Motion }, transaction, cancellationToken), cancellationToken);
}
