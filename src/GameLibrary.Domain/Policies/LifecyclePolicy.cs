namespace GameLibrary.Domain.Policies;

public sealed record LifecycleSuggestion(LifecycleState State, string Reason);

/// <summary>
/// Infers a lifecycle state from observed activity. The inference is conservative: it never overturns a
/// settled state (Done, Abandoned, Endless, Playtest), and callers apply it automatically only to states
/// no person or import chose. A suggestion for a person-chosen state is offered, never imposed.
/// </summary>
public static class LifecyclePolicy
{
    /// <summary>How recently a game must have been played to count as currently being played.</summary>
    public static readonly TimeSpan ActiveWindow = TimeSpan.FromDays(30);

    public static LifecycleSuggestion? Suggest(Game game, IReadOnlyList<PlatformCopy> copies, DateTimeOffset now)
    {
        var suggestion = Infer(game, copies, now);
        return suggestion is null || suggestion.State == game.State ? null : suggestion;
    }

    /// <summary>A title naming itself a playtest describes a separate test build, not the game itself.</summary>
    public static bool IsPlaytestTitle(string title)
        => title.Split([' ', '-', '_', ':', '(', ')', '[', ']'], StringSplitOptions.RemoveEmptyEntries)
            .Any(word => word.Equals("Playtest", StringComparison.OrdinalIgnoreCase));

    private static LifecycleSuggestion? Infer(Game game, IReadOnlyList<PlatformCopy> copies, DateTimeOffset now)
    {
        if (IsPlaytestTitle(game.Title)) return new(LifecycleState.Playtest, "The title marks it as a playtest build.");
        if (game.Lifecycle.IsSettled || copies.Count == 0) return null;

        var completed = copies.FirstOrDefault(copy => copy.Achievements?.IsComplete == true);
        if (completed is not null) return new(LifecycleState.Done, $"Every achievement on the {completed.Platform} copy is unlocked.");

        var minutes = copies.Max(copy => copy.PlaytimeMinutes);
        if (minutes == 0)
            return game.State == LifecycleState.Unknown ? new(LifecycleState.Unplayed, "No playtime has been recorded.") : null;

        var lastPlayed = copies.Max(copy => copy.LastPlayedAt);
        if (lastPlayed is { } last && now - last <= ActiveWindow)
            return new(LifecycleState.Playing, $"Played {Elapsed.Ago(now - last)}.");

        if (game.State is LifecycleState.Playing or LifecycleState.Unknown or LifecycleState.Unplayed)
            return new(LifecycleState.Paused, lastPlayed is { } stale
                ? $"Last played {Elapsed.Ago(now - stale)}, longer ago than {ActiveWindow.Days} days."
                : "Has playtime, but no recent play is recorded.");

        return null;
    }
}
