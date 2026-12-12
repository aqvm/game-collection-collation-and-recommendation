namespace GameLibrary.Domain;

/// <summary>
/// The person's standing curation of one game in the backlog. Every active game is a member unless the
/// person removed it. Pinned games come first, in the person's own order; the rest follow the calculated
/// order. The calculated score is derived on demand and never stored, so recomputation cannot erase intent.
/// </summary>
public sealed record BacklogCuration(GameId GameId, int? PinnedPosition, DateTimeOffset? RemovedAt)
{
    public static BacklogCuration Default(GameId game) => new(game, null, null);

    public bool IsPinned => PinnedPosition is not null;

    public bool IsRemoved => RemovedAt is not null;
}

/// <summary>One named reason contributing points to a backlog score.</summary>
public sealed record ScoreContribution(string Reason, double Points);

/// <summary>A context-agnostic backlog score with the reasons that produced it.</summary>
public sealed record BacklogScore(double Total, IReadOnlyList<ScoreContribution> Contributions)
{
    public static BacklogScore From(IReadOnlyList<ScoreContribution> contributions)
        => new(Math.Round(contributions.Sum(item => item.Points), 2), contributions);
}

/// <summary>Where a game sits in the backlog, and why.</summary>
public sealed record BacklogPlacement(GameId GameId, int Rank, bool IsPinned, BacklogScore Score);
