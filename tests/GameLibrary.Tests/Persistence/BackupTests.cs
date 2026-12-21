using System.IO.Compression;
using System.Net;
using GameLibrary.Application.Ports;
using GameLibrary.Infrastructure;
using GameLibrary.Infrastructure.Backup;
using GameLibrary.Infrastructure.Diagnostics;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Infrastructure.Updates;
using GameLibrary.Tests.Support;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Persistence;

public sealed class BackupTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 9, 0, 0, TimeSpan.Zero);

    private static LibraryProfile Profile(TestLibrary library) => new(library.Directory, true);

    private static async Task<int> GamesAsync(LibraryProfile profile)
    {
        var (database, _) = await Database.OpenAsync(profile.DatabasePath);
        var games = (await new SqliteLibraryStore(database, TimeProvider.System).LoadAsync(default)).Games.Count;
        SqliteConnection.ClearAllPools();
        return games;
    }

    [Fact]
    public async Task A_restore_waits_for_the_next_launch_and_keeps_what_it_replaces()
    {
        await using var library = await TestLibrary.CreateAsync();
        var profile = Profile(library);
        await library.AddManualAsync(TestLibrary.Manual("Saved"));
        var file = Path.Combine(library.Directory, "mine.glbackup");
        await LibraryBackup.CreateAsync(profile, file, "0.8.0", Now);
        await library.AddManualAsync(TestLibrary.Manual("Added later"));

        var contents = await LibraryBackup.InspectAsync(file);
        Assert.Equal(1, contents.Games);
        Assert.Equal(Now, contents.CreatedAt);
        await LibraryBackup.StageRestoreAsync(profile, file);
        Assert.Equal(2, await GamesAsync(profile));

        Assert.Equal(PendingOutcome.Restored, (await LibraryBackup.ApplyPendingAsync(profile, Now)).Outcome);
        Assert.Equal(1, await GamesAsync(profile));
        var kept = Assert.Single(Directory.GetFiles(Path.Combine(profile.Directory, "backups"), "library.before-restore.*.db"));
        Assert.Equal(2, await GamesAsync(KeptProfile(kept, profile)));
        Assert.Equal(PendingOutcome.None, (await LibraryBackup.ApplyPendingAsync(profile, Now)).Outcome);
    }

    private static LibraryProfile KeptProfile(string kept, LibraryProfile profile)
    {
        var directory = Path.Combine(profile.Directory, "kept");
        Directory.CreateDirectory(directory);
        File.Copy(kept, Path.Combine(directory, "library.db"));
        return new(directory, true);
    }

    [Theory]
    [InlineData("not a zip")]
    [InlineData("other zip")]
    [InlineData("newer")]
    [InlineData("trigger")]
    [InlineData("not a database")]
    [InlineData("missing table")]
    [InlineData("missing column")]
    [InlineData("bad value")]
    public async Task A_file_that_is_not_a_usable_backup_is_refused(string kind)
    {
        await using var library = await TestLibrary.CreateAsync();
        var profile = Profile(library);
        var file = Path.Combine(library.Directory, "bad.glbackup");
        await LibraryBackup.CreateAsync(profile, file, "0.8.0", Now);
        if (kind == "not a zip") await File.WriteAllTextAsync(file, "hello");
        else
        {
            var inner = Path.Combine(library.Directory, "inner.db");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("library.db")!;
                entry.ExtractToFile(inner);
                entry.Delete();
                if (kind is "newer" or "trigger" or "missing table" or "missing column" or "bad value")
                {
                    await using (var connection = new SqliteConnection($"Data Source={inner};Pooling=False"))
                    {
                        await connection.OpenAsync();
                        await using var command = connection.CreateCommand();
                        command.CommandText = kind switch
                        {
                            "newer" => "PRAGMA user_version = 999;",
                            "trigger" => "CREATE TRIGGER sneak AFTER INSERT ON game BEGIN SELECT 1; END;",
                            "missing table" => "DROP TABLE backlog;",
                            "missing column" => "ALTER TABLE sync_run DROP COLUMN summary;",
                            _ => "INSERT INTO game (id, title, state, state_source, state_changed_at, added_at) VALUES ('x', 'x', 'x', 'x', 'x', 'x');",
                        };
                        await command.ExecuteNonQueryAsync();
                    }

                    zip.CreateEntryFromFile(inner, "library.db");
                }
                else if (kind == "not a database")
                {
                    await File.WriteAllTextAsync(inner, "not a database at all, just words that go on for a while");
                    zip.CreateEntryFromFile(inner, "library.db");
                }
                else zip.CreateEntry("something.else");
            }
        }

        await Assert.ThrowsAsync<BackupException>(() => LibraryBackup.InspectAsync(file));
        await Assert.ThrowsAsync<BackupException>(() => LibraryBackup.StageRestoreAsync(profile, file));
        Assert.Equal(PendingOutcome.None, (await LibraryBackup.ApplyPendingAsync(profile, Now)).Outcome);
    }

    [Fact]
    public async Task Erasing_removes_what_the_app_made_and_nothing_else()
    {
        await using var library = await TestLibrary.CreateAsync();
        var profile = Profile(library);
        var other = Path.Combine(profile.Directory, "keep-me.txt");
        await File.WriteAllTextAsync(other, "mine");
        Directory.CreateDirectory(profile.LogDirectory);
        Directory.CreateDirectory(profile.ArtworkDirectory);
        LibraryBackup.RequestErase(profile);

        Assert.Equal(PendingOutcome.Erased, (await LibraryBackup.ApplyPendingAsync(profile, Now)).Outcome);

        Assert.False(File.Exists(profile.DatabasePath));
        Assert.False(Directory.Exists(profile.LogDirectory));
        Assert.False(Directory.Exists(profile.ArtworkDirectory));
        Assert.True(File.Exists(other));
    }

    [Fact]
    public async Task The_crash_report_choice_is_off_until_saved()
    {
        await using var library = await TestLibrary.CreateAsync();
        ISettingsStore settings = library.Store;
        Assert.False((await settings.LoadAsync(default)).CrashReports);
        await settings.SaveAsync(AppSettings.Default with { CrashReports = true }, default);
        Assert.True((await settings.LoadAsync(default)).CrashReports);
    }

    [Fact]
    public void A_crash_report_is_written_only_when_asked_for_and_quotes_no_message()
    {
        var directory = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));
        var reports = new CrashReports(directory);
        Exception thrown;
        try { throw new InvalidOperationException("Secret Title C:\\Users\\someone 76561190000000042"); }
        catch (InvalidOperationException exception) { thrown = new IOException("key ABCDEF", exception); }

        reports.Record(thrown, "0.8.0", Now);
        Assert.Empty(reports.Files());
        Assert.False(reports.TakeUnseen());

        reports.Enabled = true;
        for (var index = 0; index < CrashReports.Kept + 2; index++)
            reports.Record(thrown, "0.8.0", Now.AddSeconds(index));

        Assert.Equal(CrashReports.Kept, reports.Files().Count);
        var text = File.ReadAllText(reports.Files()[0]);
        Assert.Contains("System.IO.IOException", text);
        Assert.Contains("System.InvalidOperationException", text);
        Assert.Contains(nameof(A_crash_report_is_written_only_when_asked_for_and_quotes_no_message), text);
        Assert.DoesNotContain("Secret Title", text);
        Assert.DoesNotContain("76561190000000042", text);
        Assert.DoesNotContain("ABCDEF", text);
        Assert.True(reports.TakeUnseen());
        Assert.False(reports.TakeUnseen());
        reports.Clear();
    }

    [Theory]
    [InlineData(HttpStatusCode.OK, "v0.9.0", "0.9.0")]
    [InlineData(HttpStatusCode.OK, "v0.8.0", null)]
    [InlineData(HttpStatusCode.OK, "nightly", null)]
    [InlineData(HttpStatusCode.NotFound, "", null)]
    public async Task Only_a_newer_published_release_is_offered(HttpStatusCode status, string tag, string? expected)
    {
        using var client = new HttpClient(new Answer(status, $$"""{"tag_name":"{{tag}}","html_url":"https://example.invalid/"}"""));
        var release = await ReleaseCheck.FindNewerAsync(client, new Version(0, 8, 0));
        Assert.Equal(expected, release?.Version.ToString());
        if (release is not null) Assert.StartsWith($"https://github.com/{ReleaseCheck.Repository}/", release.Page.AbsoluteUri, StringComparison.Ordinal);
    }

    private sealed class Answer(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }
}
