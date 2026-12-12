namespace GameLibrary.Domain;

/// <summary>Where a person is with a game.</summary>
public enum LifecycleState { Unknown, Unplayed, Playing, Paused, Done, Abandoned, Endless, Playtest }

/// <summary>Who decided a curated value. A person's decision always outranks an inference.</summary>
public enum Provenance { Default, Inferred, Imported, User }

/// <summary>How the person has access to a copy.</summary>
public enum OwnershipNature { Owned, Borrowed, Subscription, Free, Unknown }

/// <summary>Whether a copy was reported by a platform or entered by the person.</summary>
public enum CopyOrigin { Observed, Manual }

/// <summary>A lifecycle state together with the reason it holds.</summary>
public sealed record Lifecycle(LifecycleState State, Provenance Source, DateTimeOffset ChangedAt)
{
    /// <summary>States that describe a settled relationship with a game; inference never overturns them.</summary>
    public bool IsSettled => State is LifecycleState.Done or LifecycleState.Abandoned or LifecycleState.Endless or LifecycleState.Playtest;

    /// <summary>Inference may change this state only when no person or import chose it and it is not settled.</summary>
    public bool AcceptsInference => Source is Provenance.Default or Provenance.Inferred && !IsSettled;
}

/// <summary>A canonical game: the unit the person browses, curates, and (later) is recommended.</summary>
public sealed record Game(
    GameId Id,
    string Title,
    Lifecycle Lifecycle,
    bool IsExcluded,
    DateTimeOffset AddedAt)
{
    public LifecycleState State => Lifecycle.State;
}

/// <summary>Unlocked achievements out of the total available on one copy.</summary>
public readonly record struct AchievementProgress
{
    public AchievementProgress(int unlocked, int total)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(unlocked);
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(unlocked, total);
        (Unlocked, Total) = (unlocked, total);
    }

    public int Unlocked { get; }

    public int Total { get; }

    public double Fraction => Total == 0 ? 0 : (double)Unlocked / Total;

    public bool IsComplete => Total > 0 && Unlocked == Total;
}

/// <summary>
/// Ownership of a game on one platform. Observed facts (playtime, last played, achievements) are
/// never rewritten by curation; only a newer observation, or a manual entry for a manual copy, changes them.
/// </summary>
public sealed record PlatformCopy(
    CopyKey Key,
    GameId GameId,
    string Title,
    OwnershipNature Ownership,
    CopyOrigin Origin,
    int PlaytimeMinutes,
    string PlaytimeSource,
    DateTimeOffset ObservedAt,
    DateTimeOffset? LastPlayedAt = null,
    AchievementProgress? Achievements = null,
    string? Note = null,
    DateTimeOffset? MissingSince = null)
{
    public string Platform => Key.Platform;

    public bool IsManual => Origin == CopyOrigin.Manual;

    /// <summary>True when the platform stopped reporting this copy (for example, a lapsed free weekend).</summary>
    public bool IsMissing => MissingSince is not null;
}

/// <summary>How two canonical games relate. Each kind reads "From {kind} To".</summary>
public enum RelationshipKind
{
    /// <summary>From is another edition of To (for example, a Game of the Year edition).</summary>
    EditionOf,

    /// <summary>From is a remaster or remake of To.</summary>
    RemasterOf,

    /// <summary>From replaces To: To need not be played or recommended while From is available.</summary>
    Supersedes,
}

public sealed record GameRelationship(Guid Id, GameId From, GameId To, RelationshipKind Kind, DateTimeOffset CreatedAt)
{
    public bool Involves(GameId game) => From == game || To == game;

    public GameId Other(GameId game) => From == game ? To : From;
}
