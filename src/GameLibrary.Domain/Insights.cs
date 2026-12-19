namespace GameLibrary.Domain;

/// <summary>What insights may know about one game. Excluded games are never passed in.</summary>
/// <param name="PlaytimeMeasured">Whether a platform reports playtime for it. A game added by hand has none, which is not the same as none played.</param>
public sealed record InsightGame(
    GameId Id,
    string Title,
    int Minutes,
    DateTimeOffset? LastPlayedAt,
    bool PlaytimeMeasured,
    LifecycleState State,
    AchievementProgress? Achievements,
    IReadOnlyList<string> Tags);

/// <summary>One thing worth saying about the library, with how it was counted.</summary>
/// <param name="Template">Which kind of observation it is.</param>
/// <param name="Version">Raised when the template's meaning changes, so that it counts as new again.</param>
/// <param name="Subject">The game or tag it is about, or empty when it is about the whole library.</param>
/// <param name="Evidence">What was counted and what was left out.</param>
public sealed record Insight(string Template, int Version, string Subject, string Headline, string Evidence, IReadOnlyList<GameId> Games)
{
    /// <summary>What makes two showings the same insight.</summary>
    public string Key => $"{Template}/{Version}:{Subject}";
}

/// <summary>When an insight was last shown.</summary>
public sealed record InsightSighting(string Key, string Template, DateTimeOffset SeenAt);

/// <summary>
/// What the library can truthfully be said to show. Each template states nothing until there is enough to make it
/// mean something, and says in its evidence what it counted.
/// </summary>
public static class InsightPolicy
{
    /// <summary>Fewer tracked games than this and a share of them says nothing.</summary>
    private const int FewestGames = 5;

    private const int SubjectsPerTemplate = 5;

    /// <summary>Tags that say how a game is played with others or delivered, not what kind of game it is.</summary>
    private static readonly HashSet<string> Uninformative = new(StringComparer.OrdinalIgnoreCase)
    {
        "Singleplayer", "Single-player", "Single player", "Multiplayer", "Multi-player", "Co-op", "Online Co-Op", "PvP",
        "Indie", "Early Access", "Free to Play", "Controller", "Great Soundtrack",
    };

    public static IReadOnlyList<Insight> Observe(IReadOnlyList<InsightGame> games, DateTimeOffset now)
    {
        var tracked = games.Where(game => game.PlaytimeMeasured).ToArray();
        return
        [
            .. Unplayed(tracked),
            .. Concentration(tracked),
            .. Dormant(tracked, now),
            .. NearlyComplete(games),
            .. TagLean(tracked),
            .. Bounced(tracked),
            .. Finished(games),
        ];
    }

    /// <summary>
    /// The next one to show: not the kind shown last if there is another, then the kind that has waited longest, and
    /// within it the subject that has waited longest. Never seen counts as having waited longest of all.
    /// </summary>
    public static Insight? Next(IReadOnlyList<Insight> candidates, IReadOnlyCollection<InsightSighting> history)
    {
        var keys = history.GroupBy(sighting => sighting.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Max(sighting => sighting.SeenAt), StringComparer.Ordinal);
        var templates = history.GroupBy(sighting => sighting.Template, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Max(sighting => sighting.SeenAt), StringComparer.Ordinal);
        var last = history.OrderByDescending(sighting => sighting.SeenAt).FirstOrDefault()?.Template;

        return candidates
            .OrderBy(insight => insight.Template == last)
            .ThenBy(insight => templates.GetValueOrDefault(insight.Template))
            .ThenBy(insight => keys.GetValueOrDefault(insight.Key))
            .FirstOrDefault();
    }

    private static IEnumerable<Insight> Unplayed(InsightGame[] tracked)
    {
        if (tracked.Length < FewestGames) yield break;
        var never = tracked.Where(game => game.Minutes == 0 && game.State != LifecycleState.Done).ToArray();
        if (never.Length == 0) yield break;
        yield return new Insight("unplayed", 1, "", $"{never.Length:N0} of your games have never been played",
            $"That is {Share(never.Length, tracked.Length)} of the {tracked.Length:N0} whose playtime is recorded. Games added by hand are not counted.",
            Some(never.OrderBy(game => game.Title, StringComparer.OrdinalIgnoreCase)));
    }

    private static IEnumerable<Insight> Concentration(InsightGame[] tracked)
    {
        const int Top = 5;
        var total = tracked.Sum(game => (long)game.Minutes);
        if (tracked.Count(game => game.Minutes > 0) < Top * 2 || total == 0) yield break;
        var most = tracked.OrderByDescending(game => game.Minutes).Take(Top).ToArray();
        var theirs = most.Sum(game => (long)game.Minutes);
        yield return new Insight("concentration", 1, "", $"{Top} games hold {Share(theirs, total)} of your playtime",
            $"{Hours(theirs)} of {Hours(total)} across {tracked.Length:N0} games, adding every copy of a game together.",
            Some(most));
    }

    private static IEnumerable<Insight> Dormant(IReadOnlyList<InsightGame> tracked, DateTimeOffset now)
        => tracked
            .Where(game => game.Minutes >= 20 * 60 && game.LastPlayedAt is { } last && now - last >= TimeSpan.FromDays(365)
                && game.State is not (LifecycleState.Abandoned or LifecycleState.Done))
            .OrderByDescending(game => game.Minutes)
            .Take(SubjectsPerTemplate)
            .Select(game =>
            {
                var years = (int)((now - game.LastPlayedAt!.Value).TotalDays / 365);
                return new Insight("dormant", 1, game.Id.Value.ToString(),
                    $"You put {Hours(game.Minutes)} into {game.Title}, then stopped",
                    $"Last played {(years <= 1 ? "over a year" : $"over {years} years")} ago.",
                    [game.Id]);
            });

    private static IEnumerable<Insight> NearlyComplete(IReadOnlyList<InsightGame> games)
        => games
            .Where(game => game.Achievements is { Total: >= 10 } progress && progress.Unlocked < progress.Total && progress.Fraction >= 0.8
                && game.State != LifecycleState.Abandoned)
            .OrderByDescending(game => game.Achievements!.Value.Fraction)
            .Take(SubjectsPerTemplate)
            .Select(game =>
            {
                var progress = game.Achievements!.Value;
                var left = progress.Total - progress.Unlocked;
                return new Insight("nearly", 1, game.Id.Value.ToString(),
                    $"{game.Title} is {left:N0} {(left == 1 ? "achievement" : "achievements")} from complete",
                    $"{progress.Unlocked:N0} of {progress.Total:N0} unlocked.",
                    [game.Id]);
            });

    /// <summary>The tag whose share of the hours most outruns its share of the games.</summary>
    private static IEnumerable<Insight> TagLean(IReadOnlyList<InsightGame> tracked)
    {
        var tagged = tracked.Where(game => game.Tags.Count > 0).ToArray();
        var total = tagged.Sum(game => (long)game.Minutes);
        if (tagged.Length < FewestGames * 2 || total == 0) yield break;
        var lean = tagged
            .SelectMany(game => game.Tags.Distinct(StringComparer.OrdinalIgnoreCase).Select(tag => (tag, game)))
            .Where(pair => !Uninformative.Contains(pair.tag))
            .GroupBy(pair => pair.tag, pair => pair.game, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() >= 3)
            .Select(group => (Tag: group.Key, Games: group.ToArray(), Hours: (double)group.Sum(game => (long)game.Minutes) / total, Count: (double)group.Count() / tagged.Length))
            .Where(entry => entry.Hours - entry.Count >= 0.15)
            .OrderByDescending(entry => entry.Hours - entry.Count)
            .ThenBy(entry => entry.Tag, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (lean.Games is null) yield break;
        yield return new Insight("lean", 1, lean.Tag, $"“{lean.Tag}” games get far more of your time than their number suggests",
            $"They are {Percent(lean.Count)} of your tagged games and {Percent(lean.Hours)} of the time spent on them. A game counts under each of its tags.",
            Some(lean.Games.OrderByDescending(game => game.Minutes)));
    }

    private static IEnumerable<Insight> Bounced(IReadOnlyList<InsightGame> tracked)
    {
        var brief = tracked.Where(game => game.Minutes is > 0 and < 60 && game.State is not (LifecycleState.Done or LifecycleState.Abandoned)).ToArray();
        if (brief.Length < 3) yield break;
        yield return new Insight("bounced", 1, "", $"{brief.Length:N0} games were put down within the first hour",
            "Played for less than an hour in all, and neither finished nor set aside.",
            Some(brief.OrderByDescending(game => game.LastPlayedAt)));
    }

    private static IEnumerable<Insight> Finished(IReadOnlyList<InsightGame> games)
    {
        var done = games.Where(game => game.State == LifecycleState.Done).ToArray();
        if (done.Length == 0) yield break;
        yield return new Insight("finished", 1, "", done.Length == 1 ? "You have finished 1 game" : $"You have finished {done.Length:N0} games",
            "Counting the games you have marked as done.",
            Some(done.OrderByDescending(game => game.LastPlayedAt)));
    }

    private static IReadOnlyList<GameId> Some(IEnumerable<InsightGame> games) => [.. games.Take(5).Select(game => game.Id)];

    private static string Share(long part, long whole) => Percent((double)part / whole);

    private static string Percent(double share) => $"{Math.Round(share * 100):N0}%";

    private static string Hours(long minutes) => minutes < 90 ? "1 hour" : $"{Math.Round(minutes / 60d):N0} hours";
}
