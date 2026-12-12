using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

/// <summary>What opening the database did to it.</summary>
public sealed record MigrationReport(int FromVersion, int ToVersion, string? BackupPath)
{
    public bool Migrated => FromVersion != ToVersion;
}

/// <summary>
/// Owns the SQLite file: opens connections with foreign keys enforced, and brings the schema up to date
/// before first use. An existing database is backed up before any migration touches it.
/// </summary>
public sealed class Database
{
    private readonly string _connectionString;

    private Database(string path)
    {
        Path = path;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            ForeignKeys = true,
            Pooling = true,
            DefaultTimeout = 15,
        }.ToString();
    }

    public string Path { get; }

    public static async Task<(Database Database, MigrationReport Report)> OpenAsync(string path, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        var database = new Database(path);
        await using var connection = await database.ConnectAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("PRAGMA journal_mode = WAL;", cancellationToken: cancellationToken).ConfigureAwait(false);
        var report = await MigrateAsync(connection, path, cancellationToken).ConfigureAwait(false);
        return (database, report);
    }

    internal async Task<SqliteConnection> ConnectAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>Runs <paramref name="work"/> in one transaction, committing only if it completes.</summary>
    internal async Task<T> TransactAsync<T>(Func<SqliteConnection, SqliteTransaction, Task<T>> work, CancellationToken cancellationToken)
    {
        await using var connection = await ConnectAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var result = await work(connection, transaction).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    internal Task TransactAsync(Func<SqliteConnection, SqliteTransaction, Task> work, CancellationToken cancellationToken)
        => TransactAsync<bool>(async (connection, transaction) => { await work(connection, transaction).ConfigureAwait(false); return true; }, cancellationToken);

    private static async Task<MigrationReport> MigrateAsync(SqliteConnection connection, string path, CancellationToken cancellationToken)
    {
        var version = (int)await connection.ScalarAsync("PRAGMA user_version;", cancellationToken: cancellationToken).ConfigureAwait(false);
        if (version == Schema.Version) return new(version, version, null);
        if (version > Schema.Version)
            throw new InvalidOperationException($"This library was saved by a newer version of Game Library (schema {version}). Update the application to open it.");

        if (version >= Schema.FirstCurrent)
            return await UpgradeAsync(connection, path, version, cancellationToken).ConfigureAwait(false);

        var isLegacy = await TableExistsAsync(connection, "SchemaMigrations", cancellationToken).ConfigureAwait(false);
        var isEmpty = !isLegacy && await connection.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE type = 'table';", cancellationToken: cancellationToken).ConfigureAwait(false) == 0;
        if (!isLegacy && !isEmpty)
            throw new InvalidOperationException("This database is not a Game Library database, so it was left untouched.");

        var reportedVersion = version;
        string? backup = null;
        if (isLegacy)
        {
            reportedVersion = (int)await connection.ScalarAsync("SELECT coalesce(max(Version), 0) FROM SchemaMigrations;", cancellationToken: cancellationToken).ConfigureAwait(false);
            backup = await BackUpAsync(connection, path, reportedVersion, cancellationToken).ConfigureAwait(false);
        }

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("PRAGMA defer_foreign_keys = ON;", transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync(Schema.Create, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (isLegacy)
        {
            var applied = (await connection.QueryAsync("SELECT Version FROM SchemaMigrations;", row => row.Int("Version"), transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false)).ToHashSet();
            foreach (var (step, sql) in LegacySchema.Steps.Where(step => !applied.Contains(step.Version)))
                await connection.ExecuteAsync(sql, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync(LegacySchema.ReshapeToCurrent, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await connection.ExecuteAsync($"PRAGMA user_version = {Schema.Version};", transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(reportedVersion, Schema.Version, backup);
    }

    /// <summary>Brings a current-format database forward one step at a time, after keeping a backup.</summary>
    private static async Task<MigrationReport> UpgradeAsync(SqliteConnection connection, string path, int version, CancellationToken cancellationToken)
    {
        var backup = await BackUpAsync(connection, path, version, cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var (_, sql) in Schema.Upgrades.Where(step => step.Version > version).OrderBy(step => step.Version))
            await connection.ExecuteAsync(sql, transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync($"PRAGMA user_version = {Schema.Version};", transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return new(version, Schema.Version, backup);
    }

    /// <summary>Writes a consistent copy of the database beside it, named for its version and the time.</summary>
    private static async Task<string> BackUpAsync(SqliteConnection connection, string path, int version, CancellationToken cancellationToken)
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!, "backups");
        Directory.CreateDirectory(directory);
        var backup = System.IO.Path.Combine(directory, $"library.schema-{version}.{DateTimeOffset.UtcNow:yyyyMMdd-HHmmss}.db");
        await connection.ExecuteAsync("VACUUM INTO $backup;", new { backup }, cancellationToken: cancellationToken).ConfigureAwait(false);
        return backup;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string name, CancellationToken cancellationToken)
        => await connection.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = $name;", new { name }, cancellationToken: cancellationToken).ConfigureAwait(false) > 0;
}
