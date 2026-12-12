using GameLibrary.Application.Activity;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Identity;
using GameLibrary.Application.Import;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Recommendations;
using GameLibrary.Application.Tags;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Persistence;

namespace GameLibrary.Tests.Support;

/// <summary>A real SQLite library in a temporary folder, with every service wired as the application wires it.</summary>
internal sealed class TestLibrary : IAsyncDisposable
{
    private TestLibrary(string directory, Database database, ManualClock clock)
    {
        Directory = directory;
        Database = database;
        Clock = clock;
        Store = new SqliteLibraryStore(database, clock);
        State = new LibraryState(Store, clock);
        Curation = new CurationService(Store, State, clock);
        Identity = new IdentityService(Store, State);
        Import = new ManualImportService(Store, State);
        Recommendations = new RecommendationService(Store, State, clock);
        Tags = new TagMeaningService(Store, State, clock);
        Activity = new ActivityCenter(clock, new NullLogger());
    }

    public string Directory { get; }

    public Database Database { get; }

    public ManualClock Clock { get; }

    public SqliteLibraryStore Store { get; }

    public LibraryState State { get; }

    public CurationService Curation { get; }

    public IdentityService Identity { get; }

    public ManualImportService Import { get; }

    public RecommendationService Recommendations { get; }

    public TagMeaningService Tags { get; }

    public ActivityCenter Activity { get; }

    public LibraryView View => State.Current;

    public static async Task<TestLibrary> CreateAsync(DateTimeOffset? now = null)
    {
        var directory = Path.Combine(Path.GetTempPath(), "game-library-tests", Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        var (database, _) = await Database.OpenAsync(Path.Combine(directory, "library.db"));
        var library = new TestLibrary(directory, database, new ManualClock(now ?? new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero)));
        await library.State.RefreshAsync();
        return library;
    }

    public async Task<LibraryView> ObserveSteamAsync(params ObservedCopy[] copies)
    {
        await Store.ReconcileAsync(new OwnershipObservation(Platforms.Steam, "76561190000000000", copies, Clock.GetUtcNow(), "{}"), default);
        return await State.RefreshAsync();
    }

    public async Task<LibraryView> AddManualAsync(params ManualCopyEntry[] entries)
    {
        var preview = await Import.PreviewAsync(entries);
        Assert.True(preview.CanCommit, string.Join("; ", preview.Problems.Select(problem => problem.Message)));
        await Import.CommitAsync(preview);
        return View;
    }

    public LibraryEntry Entry(string title) => View.Entries.Single(entry => entry.Title == title);

    public static ManualCopyEntry Manual(string title, string platform = "DRM-free", string? productId = null, LifecycleState state = LifecycleState.Unknown, int? minutes = null, bool excluded = false, string? note = null)
        => new(title, platform, productId ?? title.ToLowerInvariant().Replace(' ', '-'), OwnershipNature.Owned, minutes, minutes is null ? null : "Test", state, excluded, note);

    public async ValueTask DisposeAsync()
    {
        State.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        await Task.Yield();
        try { System.IO.Directory.Delete(Directory, recursive: true); }
        catch (IOException) { /* A lingering handle only leaks a temporary folder. */ }
    }
}

internal sealed class ManualClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;

    public void Advance(TimeSpan by) => Now += by;
}

internal sealed class NullLogger : IStructuredLogger
{
    public void Write(string eventName, IReadOnlyDictionary<string, object?> fields) { }
}
