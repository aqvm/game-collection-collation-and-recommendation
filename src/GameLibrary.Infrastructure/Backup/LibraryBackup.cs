using System.IO.Compression;
using System.Text.Json;
using GameLibrary.Application.Ports;
using GameLibrary.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Backup;

/// <summary>What a backup file holds, read from the library inside it rather than taken on its word.</summary>
public sealed record BackupContents(DateTimeOffset CreatedAt, int Games, int SchemaVersion);

/// <summary>Raised when a file cannot be used as a backup. The message is written for the person.</summary>
public sealed class BackupException : Exception
{
    public BackupException() : base("That file is not a Game Library backup.") { }

    public BackupException(string message) : base(message) { }

    public BackupException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>What happened at launch to work that had to wait for the library to be closed.</summary>
public enum PendingOutcome { None, Restored, Erased, Failed }

public sealed record PendingResult(PendingOutcome Outcome, string? Problem = null);

/// <summary>
/// A backup is a zip holding one consistent copy of the library database and a short manifest. Keys are not in
/// the database, so they are never in a backup; covers are left out because they can be downloaded again.
/// Restoring and erasing replace files the running app holds open, so both are staged and applied at next launch.
/// </summary>
public static class LibraryBackup
{
    public const string Extension = "glbackup";

    private const string DatabaseEntry = "library.db";
    private const string ManifestEntry = "manifest.json";
    private const string PendingRestore = "restore-pending.db";
    private const string PendingErase = "erase-pending";
    private const long LargestDatabase = 512L * 1024 * 1024;
    private const int ManifestFormat = 1;

    private sealed record Manifest(int Format, DateTimeOffset CreatedAt, string AppVersion);

    public static async Task CreateAsync(LibraryProfile profile, string destination, string appVersion, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        var scratch = Scratch();
        try
        {
            var snapshot = Path.Combine(scratch, DatabaseEntry);
            await CopyDatabaseAsync(profile.DatabasePath, snapshot, cancellationToken).ConfigureAwait(false);
            var archive = Path.Combine(scratch, "backup.zip");
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(snapshot, DatabaseEntry);
                using var manifest = zip.CreateEntry(ManifestEntry).Open();
                JsonSerializer.Serialize(manifest, new Manifest(ManifestFormat, now, appVersion));
            }

            // The finished file is moved into place, so a failure never leaves half a backup under the chosen name.
            File.Move(archive, destination, overwrite: true);
        }
        finally
        {
            Discard(scratch);
        }
    }

    /// <summary>Reads and checks a backup without changing anything.</summary>
    public static async Task<BackupContents> InspectAsync(string path, CancellationToken cancellationToken = default)
    {
        var scratch = Scratch();
        try
        {
            return await ExtractAsync(path, Path.Combine(scratch, DatabaseEntry), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Discard(scratch);
        }
    }

    /// <summary>Checks a backup again and sets its library aside to replace the current one at the next launch.</summary>
    public static async Task StageRestoreAsync(LibraryProfile profile, string path, CancellationToken cancellationToken = default)
    {
        var scratch = Scratch();
        try
        {
            var extracted = Path.Combine(scratch, DatabaseEntry);
            await ExtractAsync(path, extracted, cancellationToken).ConfigureAwait(false);
            Directory.CreateDirectory(profile.Directory);
            File.Move(extracted, Path.Combine(profile.Directory, PendingRestore), overwrite: true);
        }
        finally
        {
            Discard(scratch);
        }
    }

    public static void RequestErase(LibraryProfile profile)
    {
        Directory.CreateDirectory(profile.Directory);
        File.WriteAllText(Path.Combine(profile.Directory, PendingErase), string.Empty);
    }

    /// <summary>Applies a staged erase or restore. Call before the library is opened.</summary>
    public static async Task<PendingResult> ApplyPendingAsync(LibraryProfile profile, DateTimeOffset now, CancellationToken cancellationToken = default)
    {
        try
        {
            if (File.Exists(Path.Combine(profile.Directory, PendingErase)))
            {
                Erase(profile);
                return new(PendingOutcome.Erased);
            }

            var pending = Path.Combine(profile.Directory, PendingRestore);
            if (!File.Exists(pending)) return new(PendingOutcome.None);
            try
            {
                // Loading the staged copy first means an unusable one never replaces a working library.
                await ProveLoadableAsync(pending, cancellationToken).ConfigureAwait(false);
            }
            catch (BackupException)
            {
                DeleteDatabase(pending);
                return new(PendingOutcome.Failed, "The backup could not be restored, so your library was left as it was.");
            }

            await KeepCurrentAsync(profile, now, cancellationToken).ConfigureAwait(false);
            SqliteConnection.ClearAllPools();
            File.Delete(profile.DatabasePath + "-wal");
            File.Delete(profile.DatabasePath + "-shm");
            File.Move(pending, profile.DatabasePath, overwrite: true);
            return new(PendingOutcome.Restored);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Usually another copy of the app holds the library. The request stays for the next launch.
            return new(PendingOutcome.Failed, "Another program is using the library. Close other copies of Game Library and open it again.");
        }
    }

    /// <summary>Keeps the library a restore is about to replace, even one too damaged to copy cleanly.</summary>
    private static async Task KeepCurrentAsync(LibraryProfile profile, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!File.Exists(profile.DatabasePath)) return;
        var directory = Path.Combine(profile.Directory, "backups");
        Directory.CreateDirectory(directory);
        var kept = Path.Combine(directory, $"library.before-restore.{now:yyyyMMdd-HHmmss}.db");
        File.Delete(kept);
        try
        {
            await CopyDatabaseAsync(profile.DatabasePath, kept, cancellationToken).ConfigureAwait(false);
        }
        catch (SqliteException)
        {
            File.Copy(profile.DatabasePath, kept, overwrite: true);
        }
    }

    /// <summary>Deletes what the app made, and nothing else that happens to be in the folder.</summary>
    private static void Erase(LibraryProfile profile)
    {
        SqliteConnection.ClearAllPools();
        DeleteDatabase(profile.DatabasePath);
        DeleteDatabase(Path.Combine(profile.Directory, PendingRestore));
        foreach (var folder in new[] { profile.ArtworkDirectory, profile.LogDirectory, profile.CrashDirectory, Path.Combine(profile.Directory, "backups") })
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        File.Delete(Path.Combine(profile.Directory, PendingErase));
    }

    private static void DeleteDatabase(string path)
    {
        foreach (var file in new[] { path, path + "-wal", path + "-shm" })
            File.Delete(file);
    }

    private static async Task<BackupContents> ExtractAsync(string path, string destination, CancellationToken cancellationToken)
    {
        try
        {
            Manifest manifest;
            using (var zip = ZipFile.OpenRead(path))
            {
                var description = zip.GetEntry(ManifestEntry);
                var database = zip.GetEntry(DatabaseEntry);
                if (zip.Entries.Count != 2 || description is null || database is null || description.Length > 4096) throw new BackupException();
                using (var stream = description.Open())
                    manifest = JsonSerializer.Deserialize<Manifest>(stream) ?? throw new BackupException();
                if (manifest.Format != ManifestFormat) throw new BackupException("That backup was made by a newer version of Game Library. Update the app to restore it.");
                if (database.Length > LargestDatabase) throw new BackupException("That backup is too large to be a game library.");
                // The stated length can lie, so the copy is counted as well.
                await using var source = database.Open();
                await using var target = File.Create(destination);
                var buffer = new byte[81920];
                long total = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    if ((total += read) > LargestDatabase) throw new BackupException("That backup is too large to be a game library.");
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }

            var games = 0;
            var version = 0;
            await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()))
            {
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
                if (await TextAsync(connection, "PRAGMA quick_check;", cancellationToken).ConfigureAwait(false) != "ok") throw new BackupException("That backup is damaged.");
                version = (int)await connection.ScalarAsync("PRAGMA user_version;", cancellationToken: cancellationToken).ConfigureAwait(false);
                if (version > Schema.Version) throw new BackupException("That backup was made by a newer version of Game Library. Update the app to restore it.");
                if (version < Schema.FirstCurrent) throw new BackupException();
                // The app makes no triggers or views, so a file that has them did not come from it.
                if (await connection.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE type IN ('trigger', 'view');", cancellationToken: cancellationToken).ConfigureAwait(false) != 0
                    || await connection.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name IN ('game', 'copy', 'setting');", cancellationToken: cancellationToken).ConfigureAwait(false) != 3)
                    throw new BackupException();
                games = (int)await connection.ScalarAsync("SELECT count(*) FROM game WHERE merged_into IS NULL;", cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            await ProveLoadableAsync(destination, cancellationToken).ConfigureAwait(false);
            return new(manifest.CreatedAt, games, version);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or SqliteException or FileNotFoundException)
        {
            throw new BackupException("That file is not a Game Library backup, or it is damaged.", exception);
        }
    }

    /// <summary>
    /// Upgrades a copy of a library, checks that it has every table and column the app relies on, and reads it as
    /// the app does. A sound SQLite file can still be one the app cannot open.
    /// </summary>
    private static async Task ProveLoadableAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var (database, _) = await Database.OpenAsync(path, cancellationToken).ConfigureAwait(false);
            var expected = await ShapeAsync(":memory:", Schema.Create, cancellationToken).ConfigureAwait(false);
            if (!expected.IsSubsetOf(await ShapeAsync(path, null, cancellationToken).ConfigureAwait(false)))
                throw new BackupException("That backup is incomplete or damaged.");
            var store = new SqliteLibraryStore(database, TimeProvider.System);
            await store.LoadAsync(cancellationToken).ConfigureAwait(false);
            await ((ISettingsStore)store).LoadAsync(cancellationToken).ConfigureAwait(false);
        }
        // Damaged values can fail in many ways while being read. Trouble with the disk is not the backup's fault.
        catch (Exception exception) when (exception is not (BackupException or OperationCanceledException or IOException or UnauthorizedAccessException or OutOfMemoryException))
        {
            throw new BackupException("That backup is incomplete or damaged.", exception);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
        }
    }

    /// <summary>Each table and column of a database, after running <paramref name="create"/> on it if given.</summary>
    private static async Task<HashSet<string>> ShapeAsync(string path, string? create, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        if (create is not null) await connection.ExecuteAsync(create, cancellationToken: cancellationToken).ConfigureAwait(false);
        var columns = await connection.QueryAsync(
            "SELECT t.name || '.' || c.name AS name FROM sqlite_master t, pragma_table_info(t.name) c WHERE t.type = 'table';",
            row => row.Text("name"), cancellationToken: cancellationToken).ConfigureAwait(false);
        return new(columns, StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<string?> TextAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    /// <summary>A consistent copy, including whatever is still only in the write-ahead log.</summary>
    private static async Task CopyDatabaseAsync(string source, string destination, CancellationToken cancellationToken)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString());
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await connection.ExecuteAsync("VACUUM INTO $destination;", new { destination }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static string Scratch()
    {
        var directory = Path.Combine(Path.GetTempPath(), "game-library-backup", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void Discard(string directory)
    {
        try { Directory.Delete(directory, recursive: true); }
        catch (IOException) { /* Only leaks a temporary folder. */ }
        catch (UnauthorizedAccessException) { /* As above. */ }
    }
}
