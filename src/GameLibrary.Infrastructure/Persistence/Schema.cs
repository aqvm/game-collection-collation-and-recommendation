namespace GameLibrary.Infrastructure.Persistence;

/// <summary>The current database schema. The version is kept in SQLite's <c>user_version</c>.</summary>
internal static class Schema
{
    public const int Version = 8;

    public const string Create = """
        CREATE TABLE game (
            id                TEXT PRIMARY KEY,
            title             TEXT NOT NULL,
            state             TEXT NOT NULL,
            state_source      TEXT NOT NULL,
            state_changed_at  TEXT NOT NULL,
            excluded          INTEGER NOT NULL DEFAULT 0 CHECK (excluded IN (0, 1)),
            added_at          TEXT NOT NULL,
            merged_into       TEXT NULL REFERENCES game (id) ON DELETE CASCADE
        );

        CREATE TABLE copy (
            platform                      TEXT NOT NULL,
            product_id                    TEXT NOT NULL,
            game_id                       TEXT NOT NULL REFERENCES game (id),
            title                         TEXT NOT NULL,
            ownership                     TEXT NOT NULL,
            origin                        TEXT NOT NULL,
            playtime_minutes              INTEGER NOT NULL CHECK (playtime_minutes >= 0),
            playtime_source               TEXT NOT NULL,
            observed_at                   TEXT NOT NULL,
            last_played_at                TEXT NULL,
            achievements_unlocked         INTEGER NULL,
            achievements_total            INTEGER NULL,
            achievements_checked_at       TEXT NULL,
            achievements_checked_playtime INTEGER NULL,
            note                          TEXT NULL,
            missing_since                 TEXT NULL,
            PRIMARY KEY (platform, product_id),
            CHECK ((achievements_unlocked IS NULL) = (achievements_total IS NULL)),
            CHECK (achievements_unlocked IS NULL OR achievements_unlocked BETWEEN 0 AND achievements_total)
        );
        CREATE INDEX copy_by_game ON copy (game_id);

        CREATE TABLE observation (
            id           INTEGER PRIMARY KEY,
            platform     TEXT NOT NULL,
            account_id   TEXT NOT NULL,
            observed_at  TEXT NOT NULL,
            payload      TEXT NOT NULL
        );

        CREATE TABLE exclusion_event (
            id          INTEGER PRIMARY KEY,
            game_id     TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            excluded    INTEGER NOT NULL CHECK (excluded IN (0, 1)),
            reason      TEXT NOT NULL,
            changed_at  TEXT NOT NULL
        );

        CREATE TABLE backlog (
            game_id          TEXT PRIMARY KEY REFERENCES game (id) ON DELETE CASCADE,
            pinned_position  INTEGER NULL CHECK (pinned_position > 0),
            removed_at       TEXT NULL,
            CHECK (pinned_position IS NULL OR removed_at IS NULL)
        );

        CREATE TABLE relationship (
            id          TEXT PRIMARY KEY,
            from_game   TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            to_game     TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            kind        TEXT NOT NULL,
            created_at  TEXT NOT NULL,
            UNIQUE (from_game, to_game, kind),
            CHECK (from_game <> to_game)
        );

        CREATE TABLE identity_decision (
            id           TEXT PRIMARY KEY,
            kind         TEXT NOT NULL,
            source_game  TEXT NOT NULL,
            target_game  TEXT NOT NULL,
            details      TEXT NOT NULL,
            reason       TEXT NOT NULL,
            decided_at   TEXT NOT NULL,
            reverted_at  TEXT NULL
        );

        CREATE TABLE cover_art (
            game_id      TEXT PRIMARY KEY REFERENCES game (id) ON DELETE CASCADE,
            source_uri   TEXT NOT NULL,
            cache_key    TEXT NOT NULL,
            accent_argb  INTEGER NULL,
            updated_at   TEXT NOT NULL
        );

        CREATE TABLE steam_connection (
            singleton      INTEGER PRIMARY KEY CHECK (singleton = 1),
            steam_id       TEXT NOT NULL,
            profile_input  TEXT NOT NULL,
            connected_at   TEXT NOT NULL
        );

        CREATE TABLE sync_run (
            id            INTEGER PRIMARY KEY,
            platform      TEXT NOT NULL,
            started_at    TEXT NOT NULL,
            completed_at  TEXT NOT NULL,
            health        TEXT NOT NULL,
            summary       TEXT NOT NULL
        );

        CREATE TABLE setting (
            key    TEXT PRIMARY KEY,
            value  TEXT NOT NULL
        );
        """;
}
