namespace GameLibrary.Domain.Policies;

/// <summary>Everything the backlog policy may consider about one game.</summary>
public sealed record BacklogFacts(Game Game, IReadOnlyList<PlatformCopy> Copies, BacklogCuration Curation, bool IsSuperseded);

/// <summary>
/// Orders the backlog. The score is context-agnostic (it does not know tonight's mood) and fully explained:
/// every point comes from a named reason. Pinned games precede the calculated order, in the person's order.
/// </summary>
public static class BacklogPolicy
{
    /// <summary>Recorded with explanations so a changed formula is never mistaken for changed facts.</summary>
    public const int Version = 1;

    public static BacklogScore Score(BacklogFacts facts, DateTimeOffset now)
    {
        var game = facts.Game;
        var contributions = new List<ScoreContribution> { Intent(game.State) };

        var minutes = facts.Copies.Count == 0 ? 0 : facts.Copies.Max(copy => copy.PlaytimeMinutes);
        var finished = game.State is LifecycleState.Done or LifecycleState.Abandoned;
        if (!finished && minutes > 0 && game.State is not LifecycleState.Endless and not LifecycleState.Playtest)
        {
            var hours = minutes / 60.0;
            contributions.Add(new($"{Playtime.Format(minutes)} invested and unfinished", Math.Min(15, 4 * Math.Log(1 + hours))));
        }

        var lastTouched = facts.Copies.Max(copy => copy.LastPlayedAt) ?? game.AddedAt;
        var idleDays = Math.Max(0, (now - lastTouched).TotalDays);
        if (!finished && idleDays >= 30)
            contributions.Add(new($"Untouched for {Elapsed.Span(now - lastTouched)}", Math.Min(20, idleDays / 30 * 1.5)));

        var nearlyComplete = facts.Copies
            .Select(copy => copy.Achievements)
            .Where(progress => progress is { IsComplete: false, Fraction: >= 0.75 })
            .MaxBy(progress => progress!.Value.Fraction);
        if (!finished && nearlyComplete is { } progress)
            contributions.Add(new($"{progress.Fraction:P0} of achievements unlocked", 10));

        if (facts.IsSuperseded) contributions.Add(new("A superseding edition is in your library", -40));

        return BacklogScore.From(contributions);
    }

    /// <summary>Ranks backlog members: pinned first in the person's order, then by score, then by title.</summary>
    public static IReadOnlyList<BacklogPlacement> Rank(IEnumerable<BacklogFacts> members, DateTimeOffset now)
    {
        var scored = members
            .Where(facts => !facts.Curation.IsRemoved && !facts.Game.IsExcluded)
            .Select(facts => (facts, score: Score(facts, now)))
            .ToArray();

        var pinned = scored.Where(item => item.facts.Curation.IsPinned)
            .OrderBy(item => item.facts.Curation.PinnedPosition)
            .ThenBy(item => item.facts.Game.Title, StringComparer.OrdinalIgnoreCase);
        var calculated = scored.Where(item => !item.facts.Curation.IsPinned)
            .OrderByDescending(item => item.score.Total)
            .ThenBy(item => item.facts.Game.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.facts.Game.Id.Value);

        return [.. pinned.Concat(calculated).Select((item, index) =>
            new BacklogPlacement(item.facts.Game.Id, index + 1, item.facts.Curation.IsPinned, item.score))];
    }

    private static ScoreContribution Intent(LifecycleState state) => state switch
    {
        LifecycleState.Playing => new("Currently playing", 40),
        LifecycleState.Paused => new("Paused partway through", 25),
        LifecycleState.Unplayed => new("Not started yet", 15),
        LifecycleState.Unknown => new("Status not yet known", 10),
        LifecycleState.Endless => new("An endless game to return to", 5),
        LifecycleState.Playtest => new("A playtest build", -20),
        LifecycleState.Abandoned => new("Abandoned", -50),
        LifecycleState.Done => new("Finished", -60),
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
    };
}
