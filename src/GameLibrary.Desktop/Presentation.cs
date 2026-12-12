using System.Globalization;
using GameLibrary.Application.Library;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Desktop;

/// <summary>The words the interface uses for domain facts, kept in one place so every page says the same thing.</summary>
internal static class Presentation
{
    /// <summary>Lifecycle states in the order a person thinks about them.</summary>
    public static readonly LifecycleState[] States =
    [
        LifecycleState.Playing, LifecycleState.Paused, LifecycleState.Unplayed, LifecycleState.Done,
        LifecycleState.Abandoned, LifecycleState.Endless, LifecycleState.Playtest, LifecycleState.Unknown,
    ];

    public static string Name(LifecycleState state) => state switch
    {
        LifecycleState.Unknown => "Unsorted",
        _ => state.ToString(),
    };

    public static string Meaning(LifecycleState state) => state switch
    {
        LifecycleState.Playing => "In progress right now",
        LifecycleState.Paused => "Started, then set aside",
        LifecycleState.Unplayed => "Never started",
        LifecycleState.Done => "Finished to your satisfaction",
        LifecycleState.Abandoned => "Not going back to it",
        LifecycleState.Endless => "No ending; play whenever",
        LifecycleState.Playtest => "A test build, not the game",
        _ => "Not sorted yet",
    };

    public static string Source(Lifecycle lifecycle, DateTimeOffset now) => lifecycle.Source switch
    {
        Provenance.User => $"Set by you {Ago(lifecycle.ChangedAt, now)}",
        Provenance.Imported => $"Imported {Ago(lifecycle.ChangedAt, now)}",
        Provenance.Inferred => $"Inferred from play {Ago(lifecycle.ChangedAt, now)}",
        _ => "Not set yet",
    };

    public static string Ago(DateTimeOffset when, DateTimeOffset now) => Elapsed.Ago(now - when);

    public static string Playtime(int minutes) => minutes == 0 ? "Not played" : Domain.Policies.Playtime.Format(minutes);

    /// <summary>
    /// Playtime and recency in one phrase that never contradicts itself: "Not played", "12 h" (when no
    /// platform recorded the last session), or "12 h · played 3 days ago".
    /// </summary>
    public static string PlayFacts(int minutes, DateTimeOffset? lastPlayed, DateTimeOffset now, bool compact = false) => (minutes, lastPlayed) switch
    {
        (0, null) => "Not played",
        (_, null) => Domain.Policies.Playtime.Format(minutes),
        (0, { } at) => $"Played {Ago(at, now)}",
        (_, { } at) => $"{Domain.Policies.Playtime.Format(minutes)} · {(compact ? string.Empty : "played ")}{Ago(at, now)}",
    };

    /// <summary>For things that happened minutes ago: "just now", "5 min ago", then as <see cref="Ago"/>.</summary>
    public static string Recently(DateTimeOffset when, DateTimeOffset now) => (now - when) switch
    {
        { TotalMinutes: < 1 } => "just now",
        { TotalMinutes: < 60 } elapsed => $"{(int)elapsed.TotalMinutes} min ago",
        _ => Ago(when, now),
    };

    public static string Platforms(LibraryEntry entry) => string.Join(" · ", entry.Platforms);

    public static string Achievements(AchievementProgress progress)
        => progress.IsComplete ? $"All {progress.Total} achievements" : $"{progress.Unlocked} of {progress.Total} achievements";

    public static string Points(double points)
        => (points >= 0 ? "+" : "−") + Math.Abs(points).ToString(Math.Abs(points) < 10 && points % 1 != 0 ? "0.#" : "0", CultureInfo.CurrentCulture);

    public static string Score(double score) => Math.Round(score).ToString("0", CultureInfo.CurrentCulture);

    public static string Ownership(OwnershipNature ownership) => ownership switch
    {
        OwnershipNature.Owned => "Owned",
        OwnershipNature.Borrowed => "Borrowed",
        OwnershipNature.Subscription => "Subscription",
        OwnershipNature.Free => "Free to play",
        _ => "Ownership unknown",
    };

    public static string Ordinal(int rank) => $"#{rank.ToString(CultureInfo.CurrentCulture)}";

    public static string Count(int count, string singular, string? plural = null)
        => $"{count.ToString("N0", CultureInfo.CurrentCulture)} {(count == 1 ? singular : plural ?? singular + "s")}";

    public static string Bytes(long bytes) => bytes switch
    {
        < 1024 * 1024 => $"{bytes / 1024.0:0} KB",
        < 1024L * 1024 * 1024 => $"{bytes / (1024.0 * 1024):0.#} MB",
        _ => $"{bytes / (1024.0 * 1024 * 1024):0.##} GB",
    };
}
