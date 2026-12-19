using System.Globalization;
using GameLibrary.Application.Library;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

internal enum LibraryScope { Library, Purgatory }

internal enum LibrarySort { Title, BacklogRank, RecentlyPlayed, MostPlayed, RecentlyAdded, Shuffled }

internal sealed record SortOption(LibrarySort Sort, string Label)
{
    public static readonly SortOption Shuffled = new(LibrarySort.Shuffled, "Shuffled");

    public static readonly IReadOnlyList<SortOption> All =
    [
        new(LibrarySort.Title, "Title"),
        new(LibrarySort.BacklogRank, "Backlog order"),
        new(LibrarySort.RecentlyPlayed, "Recently played"),
        new(LibrarySort.MostPlayed, "Most played"),
        new(LibrarySort.RecentlyAdded, "Recently added"),
        Shuffled,
    ];

    public override string ToString() => Label;
}

/// <summary>What the library grid shows: a pure function of the view and the person's filters.</summary>
/// <param name="Shuffle">Which shuffled order. The same number keeps every game in its place while the library changes around it.</param>
internal sealed record LibraryQuery(LibraryScope Scope, LifecycleState? State, string Search, LibrarySort Sort, int Shuffle = 0, bool MissingDlcOnly = false)
{
    public static readonly LibraryQuery Default = new(LibraryScope.Library, null, string.Empty, LibrarySort.Title);

    private static readonly CompareInfo Compare = CultureInfo.InvariantCulture.CompareInfo;
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public IEnumerable<LibraryEntry> InScope(LibraryView view) => Scope == LibraryScope.Library ? view.Active : view.Purgatory;

    public IReadOnlyList<LibraryEntry> Apply(LibraryView view)
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var matches = InScope(view).Where(entry =>
            (State is null || entry.Game.State == State) &&
            (!MissingDlcOnly || entry.HasMissingDlc) &&
            words.All(word => Compare.IndexOf(entry.Title, word, Loose) >= 0));

        return Sort switch
        {
            LibrarySort.BacklogRank => [.. matches.OrderBy(entry => entry.Placement?.Rank ?? int.MaxValue).ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)],
            LibrarySort.RecentlyPlayed => [.. matches.OrderByDescending(entry => entry.LastPlayedAt ?? DateTimeOffset.MinValue).ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)],
            LibrarySort.MostPlayed => [.. matches.OrderByDescending(entry => entry.PlaytimeMinutes).ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)],
            LibrarySort.RecentlyAdded => [.. matches.OrderByDescending(entry => entry.Game.AddedAt).ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)],
            LibrarySort.Shuffled => [.. matches.OrderBy(entry => new Random(entry.Id.Value.GetHashCode() ^ (Shuffle * 397)).Next()).ThenBy(entry => entry.Id.Value)],
            _ => [.. matches.OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)],
        };
    }
}
