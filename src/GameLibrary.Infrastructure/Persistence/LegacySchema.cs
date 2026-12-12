namespace GameLibrary.Infrastructure.Persistence;

/// <summary>
/// The schema written by releases before the 0.2 rewrite, which tracked versions 1–7 in a
/// <c>SchemaMigrations</c> table. A legacy database is first brought to version 7 with the original steps,
/// then reshaped into the current schema in the same transaction. Kept verbatim in meaning so that any
/// legacy database, at any version, upgrades along one tested path.
/// </summary>
internal static class LegacySchema
{
    public const string Version1 = """
        CREATE TABLE IF NOT EXISTS SchemaMigrations(Version INTEGER PRIMARY KEY, AppliedAt TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Games(Id TEXT PRIMARY KEY, Title TEXT NOT NULL, State TEXT NOT NULL, Excluded INTEGER NOT NULL DEFAULT 0, UpdatedAt TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Copies(Platform TEXT NOT NULL, ProductId TEXT NOT NULL, GameId TEXT NOT NULL REFERENCES Games(Id), Title TEXT NOT NULL, Playtime INTEGER NOT NULL, ObservedAt TEXT NOT NULL, PRIMARY KEY(Platform, ProductId));
        CREATE TABLE IF NOT EXISTS SyncSnapshots(Id INTEGER PRIMARY KEY, Platform TEXT NOT NULL, AccountId TEXT NOT NULL, ObservedAt TEXT NOT NULL, Payload TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Exclusions(Id INTEGER PRIMARY KEY, GameId TEXT NOT NULL, Excluded INTEGER NOT NULL, Reason TEXT NOT NULL, ChangedAt TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS SyncRuns(Id INTEGER PRIMARY KEY, Platform TEXT NOT NULL, Status TEXT NOT NULL, Message TEXT NOT NULL, OccurredAt TEXT NOT NULL);
        INSERT OR IGNORE INTO SchemaMigrations(Version, AppliedAt) VALUES(1, strftime('%Y-%m-%dT%H:%M:%fZ'));
        """;

    /// <summary>The original steps from version 2 to 7, applied only where a legacy database lacks them.</summary>
    public static readonly IReadOnlyList<(int Version, string Sql)> Steps =
    [
        (2, """
            ALTER TABLE Games ADD COLUMN MergedInto TEXT NULL;
            ALTER TABLE Copies ADD COLUMN Ownership TEXT NOT NULL DEFAULT 'Owned';
            ALTER TABLE Copies ADD COLUMN PlaytimeProvenance TEXT NOT NULL DEFAULT 'Platform observation';
            ALTER TABLE Copies ADD COLUMN IsManual INTEGER NOT NULL DEFAULT 0;
            CREATE TABLE IdentityDecisions(Id TEXT PRIMARY KEY, SourceGameId TEXT NOT NULL, TargetGameId TEXT NOT NULL, Action TEXT NOT NULL, Reason TEXT NOT NULL, DecidedAt TEXT NOT NULL);
            CREATE TABLE GameRelationships(Id TEXT PRIMARY KEY, FromGameId TEXT NOT NULL, ToGameId TEXT NOT NULL, Kind TEXT NOT NULL, CreatedAt TEXT NOT NULL, UNIQUE(FromGameId, ToGameId, Kind));
            CREATE TABLE BacklogEntries(GameId TEXT PRIMARY KEY, CalculatedRank REAL NOT NULL, ManualPriority INTEGER NULL, ManualOrder INTEGER NULL, Status TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
            CREATE TABLE CoverArt(GameId TEXT PRIMARY KEY, SourceUri TEXT NULL, CacheKey TEXT NULL, UpdatedAt TEXT NOT NULL);
            """),
        (3, """
            ALTER TABLE Copies ADD COLUMN LastPlayedAt TEXT NULL;
            ALTER TABLE Copies ADD COLUMN AchievementsUnlocked INTEGER NULL;
            ALTER TABLE Copies ADD COLUMN AchievementCount INTEGER NULL;
            """),
        (4, """
            UPDATE Games SET State = 'Done' WHERE State = 'Completed';
            UPDATE Games SET State = 'Playtest' WHERE lower(Title) LIKE '%playtest%';
            """),
        (5, """
            UPDATE BacklogEntries SET Status = 'Removed', ManualOrder = NULL WHERE Status = 'Active' AND GameId IN (SELECT Id FROM Games WHERE State <> 'Unplayed');
            """),
        (6, """
            CREATE TABLE Connections(Id TEXT PRIMARY KEY, Provider TEXT NOT NULL, Mode TEXT NOT NULL, DisplayName TEXT NOT NULL, Capabilities INTEGER NOT NULL, Health TEXT NOT NULL, LastSyncedAt TEXT NULL, Diagnostic TEXT NULL, SecretReference TEXT NULL);
            INSERT INTO Connections(Id, Provider, Mode, DisplayName, Capabilities, Health, Diagnostic, SecretReference) VALUES(lower(hex(randomblob(16))), 'Steam', 'AccountAuthorization', 'Steam account', 63, 'Unknown', 'Existing Steam connection', 'GameLibrary.Steam.WebApiKey');
            """),
        (7, """
            CREATE TABLE ManualCopyNotes(Platform TEXT NOT NULL, ProductId TEXT NOT NULL, Note TEXT NOT NULL, PRIMARY KEY(Platform, ProductId));
            """),
    ];

    /// <summary>
    /// Reshapes a version 7 database into the current schema. Decisions made here, because version 7 did
    /// not record enough to know better:
    /// <list type="bullet">
    /// <item>Lifecycle states other than Unknown are treated as inferred, since nearly all were assigned
    /// automatically. Settled states (Done, Abandoned, Endless, Playtest) are still never overturned.</item>
    /// <item>Every active game joins the backlog. Version 7 stored a manual position for every member whenever
    /// one was moved, so those positions do not express deliberate pins and are not carried over.</item>
    /// <item>"A is inferior to B" becomes "B supersedes A".</item>
    /// <item>The Steam account is taken from the most recent Steam observation. Placeholder connections for
    /// unsupported providers are dropped.</item>
    /// </list>
    /// </summary>
    public const string ReshapeToCurrent = """
        INSERT INTO game (id, title, state, state_source, state_changed_at, excluded, added_at, merged_into)
        SELECT Id,
               Title,
               CASE WHEN State IN ('Unknown','Unplayed','Playing','Paused','Done','Abandoned','Endless','Playtest') THEN State ELSE 'Unknown' END,
               CASE WHEN State IN ('Unplayed','Playing','Paused','Done','Abandoned','Endless','Playtest') THEN 'Inferred' ELSE 'Default' END,
               UpdatedAt,
               CASE WHEN Excluded <> 0 THEN 1 ELSE 0 END,
               min(UpdatedAt, coalesce((SELECT min(ObservedAt) FROM SyncSnapshots), UpdatedAt)),
               MergedInto
        FROM Games;

        INSERT INTO copy (platform, product_id, game_id, title, ownership, origin, playtime_minutes, playtime_source, observed_at, last_played_at,
                          achievements_unlocked, achievements_total, achievements_checked_at, achievements_checked_playtime, note, missing_since)
        SELECT c.Platform, c.ProductId, c.GameId, c.Title, c.Ownership,
               CASE WHEN c.IsManual <> 0 THEN 'Manual' ELSE 'Observed' END,
               max(c.Playtime, 0), c.PlaytimeProvenance, c.ObservedAt, c.LastPlayedAt,
               CASE WHEN c.Valid THEN c.AchievementsUnlocked END,
               CASE WHEN c.Valid THEN c.AchievementCount END,
               CASE WHEN c.Valid THEN c.ObservedAt END,
               CASE WHEN c.Valid THEN c.Playtime END,
               n.Note, NULL
        FROM (SELECT *, AchievementCount IS NOT NULL AND AchievementsUnlocked BETWEEN 0 AND AchievementCount AS Valid FROM Copies) c
        LEFT JOIN ManualCopyNotes n ON n.Platform = c.Platform AND n.ProductId = c.ProductId;

        INSERT INTO observation (id, platform, account_id, observed_at, payload)
        SELECT Id, Platform, AccountId, ObservedAt, Payload FROM SyncSnapshots;

        INSERT INTO exclusion_event (id, game_id, excluded, reason, changed_at)
        SELECT Id, GameId, CASE WHEN Excluded <> 0 THEN 1 ELSE 0 END, Reason, ChangedAt FROM Exclusions WHERE GameId IN (SELECT Id FROM Games);

        INSERT OR IGNORE INTO relationship (id, from_game, to_game, kind, created_at)
        SELECT Id,
               CASE Kind WHEN 'InferiorTo' THEN ToGameId ELSE FromGameId END,
               CASE Kind WHEN 'InferiorTo' THEN FromGameId ELSE ToGameId END,
               CASE Kind WHEN 'InferiorTo' THEN 'Supersedes' ELSE Kind END,
               CreatedAt
        FROM GameRelationships
        WHERE FromGameId <> ToGameId
          AND Kind IN ('EditionOf','RemasterOf','InferiorTo','Supersedes')
          AND FromGameId IN (SELECT Id FROM Games) AND ToGameId IN (SELECT Id FROM Games);

        INSERT INTO identity_decision (id, kind, source_game, target_game, details, reason, decided_at, reverted_at)
        SELECT Id, Action, SourceGameId, TargetGameId, '{}', Reason, DecidedAt, NULL FROM IdentityDecisions WHERE Action IN ('Merge','Split');

        INSERT INTO cover_art (game_id, source_uri, cache_key, accent_argb, updated_at)
        SELECT GameId, SourceUri, CacheKey, NULL, UpdatedAt FROM CoverArt
        WHERE SourceUri IS NOT NULL AND CacheKey IS NOT NULL AND GameId IN (SELECT Id FROM Games);

        INSERT INTO steam_connection (singleton, steam_id, profile_input, connected_at)
        SELECT 1, AccountId, AccountId, (SELECT min(ObservedAt) FROM SyncSnapshots WHERE Platform = 'Steam')
        FROM SyncSnapshots WHERE Platform = 'Steam' ORDER BY Id DESC LIMIT 1;

        INSERT INTO sync_run (id, platform, started_at, completed_at, health, summary)
        SELECT Id, Platform, OccurredAt, OccurredAt, CASE Status WHEN 'Healthy' THEN 'Healthy' ELSE 'Failing' END, Message FROM SyncRuns;

        DROP TABLE ManualCopyNotes;
        DROP TABLE Copies;
        DROP TABLE BacklogEntries;
        DROP TABLE CoverArt;
        DROP TABLE GameRelationships;
        DROP TABLE IdentityDecisions;
        DROP TABLE Exclusions;
        DROP TABLE SyncSnapshots;
        DROP TABLE SyncRuns;
        DROP TABLE Connections;
        DROP TABLE Games;
        DROP TABLE SchemaMigrations;
        """;
}
