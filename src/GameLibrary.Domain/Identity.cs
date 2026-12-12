namespace GameLibrary.Domain;

/// <summary>How confident the library is that two canonical games are the same game.</summary>
public enum MatchConfidence { None, Low, Medium, High }

public sealed record IdentityMatch(MatchConfidence Confidence, string Reason)
{
    public static IdentityMatch None { get; } = new(MatchConfidence.None, "Titles differ.");
}

/// <summary>A plausible duplicate awaiting the person's decision.</summary>
public sealed record IdentityCandidate(GameId First, GameId Second, IdentityMatch Match);

public enum IdentityDecisionKind
{
    /// <summary>The source game's copies moved into the target game; the source became a tombstone.</summary>
    Merge,

    /// <summary>A copy left its game to become a new canonical game.</summary>
    Split,

    /// <summary>The person confirmed two games are different, so the pair is never suggested again.</summary>
    KeepSeparate,
}

/// <summary>An auditable, reversible identity decision.</summary>
public sealed record IdentityDecision(
    Guid Id,
    IdentityDecisionKind Kind,
    GameId Source,
    GameId Target,
    IReadOnlyList<CopyKey> CopiesMoved,
    string Reason,
    DateTimeOffset DecidedAt,
    DateTimeOffset? RevertedAt = null)
{
    public bool IsReverted => RevertedAt is not null;

    public bool Concerns(GameId first, GameId second)
        => (Source == first && Target == second) || (Source == second && Target == first);
}
