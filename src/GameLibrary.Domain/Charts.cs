namespace GameLibrary.Domain;

/// <summary>What the charts may know about one game. Excluded games are never passed in.</summary>
/// <param name="Minutes">Playtime, limited to the platform being looked at when there is one.</param>
public sealed record ChartGame(
    int Minutes,
    LifecycleState State,
    IReadOnlyList<string> Platforms,
    IReadOnlyList<string> Tags,
    IReadOnlyList<TraitAssessment> Traits);

/// <summary>One genre's part of the collection. Shares are of the games, and of the hours, that have any genre.</summary>
public sealed record GenreShare(string Genre, int Games, int Minutes, double OfGames, double OfHours);

/// <summary>How well one scale is known across the games. The three counts add up to the games.</summary>
public sealed record ScaleCoverage(Trait Trait, int Researched, int Guessed, int Corrected);

public sealed record StateCount(LifecycleState State, int Games);

public sealed record PlatformCount(string Platform, int Games);

/// <param name="Unclassified">Games with no genre among their tags, left out of the genre shares.</param>
/// <param name="OnSeveral">Games owned on more than one platform, which each of those platforms counts.</param>
public sealed record CollectionFigures(
    int Games,
    IReadOnlyList<GenreShare> Genres,
    int Unclassified,
    IReadOnlyList<StateCount> States,
    IReadOnlyList<ScaleCoverage> Scales,
    IReadOnlyList<PlatformCount> Platforms,
    int OnSeveral);

/// <summary>Counts the collection for the charts.</summary>
public static class ChartPolicy
{
    public const int GenresShown = 8;

    /// <summary>
    /// The genres the radar can show, each with the words that mean it. Sources tag far more finely than this, and in
    /// their own words; a fixed list keeps an axis meaning the same thing from one day to the next.
    /// </summary>
    private static readonly (string Genre, string[] Words)[] Genres =
    [
        ("Action", ["action"]),
        ("Adventure", ["adventure"]),
        ("RPG", ["rpg", "role-playing"]),
        ("Strategy", ["strategy"]),
        ("Simulation", ["simulation", "simulator", "sim"]),
        ("Puzzle", ["puzzle"]),
        ("Platformer", ["platformer", "platform"]),
        ("Shooter", ["shooter", "fps"]),
        ("Racing", ["racing"]),
        ("Sports", ["sports", "sport"]),
        ("Fighting", ["fighting"]),
    ];

    private static readonly char[] WordBreaks = [' ', '(', ')', '/', ','];

    public static IReadOnlyList<string> GenresOf(IEnumerable<string> tags)
    {
        var words = tags
            .SelectMany(tag => tag.Split(WordBreaks, StringSplitOptions.RemoveEmptyEntries))
            // "Action-Adventure" is both; "role-playing" is one word.
            .SelectMany(word => word.Equals("role-playing", StringComparison.OrdinalIgnoreCase) ? [word] : word.Split('-'))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. Genres.Where(genre => genre.Words.Any(words.Contains)).Select(genre => genre.Genre)];
    }

    public static CollectionFigures Count(IReadOnlyList<ChartGame> games)
    {
        var classified = games.Select(game => (game, genres: GenresOf(game.Tags))).Where(item => item.genres.Count > 0).ToArray();
        var hours = classified.Sum(item => (long)item.game.Minutes);
        var genres = classified
            .SelectMany(item => item.genres.Select(genre => (genre, item.game)))
            .GroupBy(pair => pair.genre, pair => pair.game, StringComparer.Ordinal)
            .Select(group => new GenreShare(group.Key, group.Count(), group.Sum(game => game.Minutes),
                (double)group.Count() / classified.Length, hours == 0 ? 0 : (double)group.Sum(game => (long)game.Minutes) / hours))
            .OrderByDescending(share => share.Games)
            .ThenBy(share => share.Genre, StringComparer.Ordinal)
            .Take(GenresShown)
            // Round the radar in a settled order, so the shape can be compared from one day to the next.
            .OrderBy(share => Array.FindIndex(Genres, genre => genre.Genre == share.Genre))
            .ToArray();

        return new CollectionFigures(
            games.Count,
            genres,
            games.Count - classified.Length,
            [.. Enum.GetValues<LifecycleState>().Select(state => new StateCount(state, games.Count(game => game.State == state))).Where(count => count.Games > 0)],
            [
                .. Enum.GetValues<Trait>().Select(trait =>
                {
                    var assessments = games.SelectMany(game => game.Traits.Where(assessment => assessment.Trait == trait)).ToArray();
                    var corrected = assessments.Count(assessment => assessment.IsOverridden);
                    var guessed = assessments.Count(assessment => assessment.IsLowConfidence);
                    return new ScaleCoverage(trait, assessments.Length - corrected - guessed, guessed, corrected);
                }),
            ],
            [
                .. games.SelectMany(game => game.Platforms)
                    .GroupBy(platform => platform, StringComparer.Ordinal)
                    .Select(group => new PlatformCount(group.Key, group.Count()))
                    .OrderByDescending(count => count.Games)
                    .ThenBy(count => count.Platform, StringComparer.Ordinal),
            ],
            games.Count(game => game.Platforms.Count > 1));
    }
}
