using GameLibrary.Domain;
using GameLibrary.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Persistence;

public sealed class MigrationTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));

    public MigrationTests() => Directory.CreateDirectory(_directory);

    [Fact]
    public async Task A_fresh_database_gets_the_current_schema_without_a_backup()
    {
        var (_, report) = await Database.OpenAsync(Path.Combine(_directory, "fresh.db"));
        Assert.Equal((0, Schema.Version), (report.FromVersion, report.ToVersion));
        Assert.Null(report.BackupPath);
    }

    [Fact]
    public async Task Reopening_a_current_database_changes_nothing()
    {
        var path = Path.Combine(_directory, "current.db");
        await Database.OpenAsync(path);
        var (_, report) = await Database.OpenAsync(path);
        Assert.False(report.Migrated);
    }

    [Fact]
    public async Task A_legacy_database_upgrades_to_the_same_schema_as_a_fresh_one_and_keeps_its_data()
    {
        var legacy = Path.Combine(_directory, "legacy.db");
        await CreateLegacyVersion6Async(legacy);

        var (database, report) = await Database.OpenAsync(legacy);
        Assert.Equal(6, report.FromVersion);
        Assert.True(File.Exists(report.BackupPath));

        var fresh = Path.Combine(_directory, "fresh.db");
        await Database.OpenAsync(fresh);
        Assert.Equal(await SchemaOfAsync(fresh), await SchemaOfAsync(legacy));

        var snapshot = await new SqliteLibraryStore(database, TimeProvider.System).LoadAsync(default);
        var original = snapshot.Games.Single(game => game.Title == "Original");
        var remaster = snapshot.Games.Single(game => game.Title == "Remaster");
        Assert.Equal(2, snapshot.Games.Count);
        Assert.Equal(new Lifecycle(LifecycleState.Paused, Provenance.Inferred, original.Lifecycle.ChangedAt), original.Lifecycle);
        Assert.True(remaster.IsExcluded);
        Assert.Equal(new AchievementProgress(3, 10), snapshot.Copies.Single(copy => copy.GameId == original.Id).Achievements);

        var relationship = Assert.Single(snapshot.Relationships);
        Assert.Equal((RelationshipKind.Supersedes, remaster.Id, original.Id), (relationship.Kind, relationship.From, relationship.To));
        Assert.Empty(snapshot.Backlog);
        Assert.Equal("76561190000000000", (await new SqliteLibraryStore(database, TimeProvider.System).GetSteamAsync(default))!.SteamId);
    }

    [Fact]
    public async Task A_database_from_a_newer_version_is_refused_untouched()
    {
        var path = Path.Combine(_directory, "future.db");
        await using (var connection = new SqliteConnection($"Data Source={path}"))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync($"PRAGMA user_version = {Schema.Version + 1};");
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => Database.OpenAsync(path));
    }

    /// <summary>Builds a database exactly as the pre-rewrite application left it at schema version 6.</summary>
    private static async Task CreateLegacyVersion6Async(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        await connection.OpenAsync();
        await connection.ExecuteAsync(LegacySchema.Version1);
        foreach (var (version, sql) in LegacySchema.Steps.Where(step => step.Version <= 6))
            await connection.ExecuteAsync(sql + $"INSERT INTO SchemaMigrations(Version, AppliedAt) VALUES({version}, '2026-07-01T00:00:00.0000000+00:00');");

        const string at = "2026-07-12T05:52:11.6872400+00:00";
        await connection.ExecuteAsync($"""
            INSERT INTO Games(Id, Title, State, Excluded, UpdatedAt, MergedInto) VALUES
                ('11111111-1111-1111-1111-111111111111', 'Original', 'Paused', 0, '{at}', NULL),
                ('22222222-2222-2222-2222-222222222222', 'Remaster', 'Unplayed', 1, '{at}', NULL);
            INSERT INTO Copies(Platform, ProductId, GameId, Title, Playtime, ObservedAt, Ownership, PlaytimeProvenance, IsManual, LastPlayedAt, AchievementsUnlocked, AchievementCount) VALUES
                ('Steam', '10', '11111111-1111-1111-1111-111111111111', 'Original', 120, '{at}', 'Owned', 'Platform observation', 0, '{at}', 3, 10),
                ('Steam', '20', '22222222-2222-2222-2222-222222222222', 'Remaster', 0, '{at}', 'Owned', 'Platform observation', 0, NULL, NULL, NULL);
            INSERT INTO GameRelationships(Id, FromGameId, ToGameId, Kind, CreatedAt) VALUES
                ('33333333-3333-3333-3333-333333333333', '11111111-1111-1111-1111-111111111111', '22222222-2222-2222-2222-222222222222', 'InferiorTo', '{at}');
            INSERT INTO BacklogEntries(GameId, CalculatedRank, ManualPriority, ManualOrder, Status, UpdatedAt) VALUES
                ('11111111-1111-1111-1111-111111111111', 99880, NULL, 1, 'Active', '{at}');
            INSERT INTO SyncSnapshots(Platform, AccountId, ObservedAt, Payload) VALUES ('Steam', '76561190000000000', '{at}', 'payload');
            INSERT INTO SyncRuns(Platform, Status, Message, OccurredAt) VALUES ('Steam', 'Healthy', '2 added', '{at}');
            INSERT INTO Exclusions(GameId, Excluded, Reason, ChangedAt) VALUES ('22222222-2222-2222-2222-222222222222', 1, '', '{at}');
            """);
    }

    private static async Task<string> SchemaOfAsync(string path)
    {
        await using var connection = new SqliteConnection($"Data Source={path};Pooling=False");
        await connection.OpenAsync();
        var rows = await connection.QueryAsync("SELECT type, name, sql FROM sqlite_master WHERE name NOT LIKE 'sqlite_%' ORDER BY type, name;", row => $"{row.Text("type")} {row.Text("name")} {row.TextOrNull("sql")}");
        var version = await connection.ScalarAsync("PRAGMA user_version;");
        return $"{version}\n{string.Join('\n', rows)}";
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { /* A lingering handle only leaks a temporary folder. */ }
    }
}
