namespace GameLibrary.Infrastructure.Persistence;

/// <summary>The current database schema. The version is kept in SQLite's <c>user_version</c>.</summary>
internal static class Schema
{
    public const int Version = 14;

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

        CREATE TABLE evidence (
            game_id         TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            source          TEXT NOT NULL,
            retrieved_at    TEXT NOT NULL,
            tags            TEXT NOT NULL,
            main_hours      REAL NULL,
            complete_hours  REAL NULL,
            submissions     INTEGER NULL,
            reference       TEXT NULL,
            PRIMARY KEY (game_id, source)
        );

        CREATE TABLE research_attempt (
            game_id       TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            source        TEXT NOT NULL,
            attempted_at  TEXT NOT NULL,
            outcome       TEXT NOT NULL,
            PRIMARY KEY (game_id, source)
        );

        CREATE TABLE trait_override (
            game_id     TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            trait       TEXT NOT NULL,
            value       REAL NOT NULL CHECK (value BETWEEN 0 AND 1),
            changed_at  TEXT NOT NULL,
            PRIMARY KEY (game_id, trait)
        );

        CREATE TABLE trait_override_history (
            id          INTEGER PRIMARY KEY,
            game_id     TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            trait       TEXT NOT NULL,
            value       REAL NULL,
            changed_at  TEXT NOT NULL
        );
        """ + Recommendations + TagMeanings + Dlc + DlcExpansions + Insights;

    /// <summary>What tags mean to the person. A row with no pull says the tag means nothing on that scale; no row means the default.</summary>
    private const string Dlc = """

        CREATE TABLE dlc_check (
            app_id      TEXT PRIMARY KEY,
            checked_at  TEXT NOT NULL
        );

        CREATE TABLE dlc (
            app_id       TEXT NOT NULL REFERENCES dlc_check (app_id) ON DELETE CASCADE,
            dlc_id       TEXT NOT NULL,
            name         TEXT NOT NULL,
            blurb        TEXT NOT NULL,
            soundtrack   INTEGER NOT NULL,
            price_cents  INTEGER NULL,
            released_at  TEXT NULL,
            free         INTEGER NOT NULL,
            installed    INTEGER NOT NULL,
            PRIMARY KEY (app_id, dlc_id)
        );

        CREATE TABLE dlc_choice (
            dlc_id  TEXT PRIMARY KEY,
            owned   INTEGER NULL,
            kind    TEXT NULL
        );
        """;

    private const string DlcExpansions = """
        ALTER TABLE dlc ADD COLUMN expansion INTEGER NOT NULL DEFAULT 0;
        """;

    private const string Insights = """
        CREATE TABLE insight_seen (key TEXT PRIMARY KEY, template TEXT NOT NULL, seen_at TEXT NOT NULL);
        """;

    private const string TagMeanings = """

        CREATE TABLE tag_meaning (
            tag         TEXT NOT NULL COLLATE NOCASE,
            trait       TEXT NOT NULL,
            pull        REAL NULL CHECK (pull BETWEEN 0 AND 1),
            changed_at  TEXT NOT NULL,
            PRIMARY KEY (tag, trait)
        );
        """;

    /// <summary>Answers to recommendations, each with the inputs and score that produced it, and the never-recommend list.</summary>
    private const string Recommendations = """

        CREATE TABLE recommendation (
            id                TEXT PRIMARY KEY,
            game_id           TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            decided_at        TEXT NOT NULL,
            decision          TEXT NOT NULL,
            after_correction  INTEGER NOT NULL CHECK (after_correction IN (0, 1)),
            policy_version    INTEGER NOT NULL,
            targets           TEXT NOT NULL,
            eligible          INTEGER NOT NULL,
            score             REAL NOT NULL,
            contributions     TEXT NOT NULL,
            playtime_minutes  INTEGER NOT NULL,
            played_at         TEXT NULL
        );

        CREATE TABLE never_recommend (
            game_id     TEXT PRIMARY KEY REFERENCES game (id) ON DELETE CASCADE,
            changed_at  TEXT NOT NULL
        );
        """;

    /// <summary>
    /// Steps from one current-format version to the next, each run once, in order, inside the upgrade transaction.
    /// A fresh database gets <see cref="Create"/> instead, which already includes every step.
    /// </summary>
    public static readonly IReadOnlyList<(int Version, string Sql)> Upgrades =
    [
        (9, """
        CREATE TABLE evidence (
            game_id         TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            source          TEXT NOT NULL,
            retrieved_at    TEXT NOT NULL,
            tags            TEXT NOT NULL,
            main_hours      REAL NULL,
            complete_hours  REAL NULL,
            submissions     INTEGER NULL,
            reference       TEXT NULL,
            PRIMARY KEY (game_id, source)
        );

        CREATE TABLE research_attempt (
            game_id       TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            source        TEXT NOT NULL,
            attempted_at  TEXT NOT NULL,
            outcome       TEXT NOT NULL,
            PRIMARY KEY (game_id, source)
        );

        CREATE TABLE trait_override (
            game_id     TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            trait       TEXT NOT NULL,
            value       REAL NOT NULL CHECK (value BETWEEN 0 AND 1),
            changed_at  TEXT NOT NULL,
            PRIMARY KEY (game_id, trait)
        );

        CREATE TABLE trait_override_history (
            id          INTEGER PRIMARY KEY,
            game_id     TEXT NOT NULL REFERENCES game (id) ON DELETE CASCADE,
            trait       TEXT NOT NULL,
            value       REAL NULL,
            changed_at  TEXT NOT NULL
        );
        """),
        (10, Recommendations),
        (11, TagMeanings),
        (12, Dlc),
        (13, DlcExpansions),
        (14, Insights),
    ];

    /// <summary>The first version of the current format; older databases take the legacy path.</summary>
    public const int FirstCurrent = 8;
}
