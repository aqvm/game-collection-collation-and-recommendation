namespace GameLibrary.Domain;

/// <summary>
/// What the person wants tonight: a target from 0 to 1 for each scale they moved. A scale they left alone is
/// absent and counts for nothing, so "no preference" is never mistaken for "somewhere in the middle".
/// </summary>
public sealed record TonightRequest(IReadOnlyDictionary<Trait, double> Targets)
{
    public static TonightRequest Anything { get; } = new(new Dictionary<Trait, double>());
}

/// <summary>What the person has said about earlier recommendations of one game.</summary>
/// <param name="RejectedAfterCorrection">
/// True when the person corrected the game's scales just before turning it down. That was the data being wrong
/// more than the game, so it rests tonight but is not held against the game afterwards.
/// </param>
public sealed record RecommendationFeedback(bool NeverRecommend = false, DateTimeOffset? LastRejectedAt = null, bool RejectedAfterCorrection = false)
{
    public static RecommendationFeedback None { get; } = new();
}

/// <summary>One active game as the recommendation policy sees it.</summary>
public sealed record RecommendationCandidate(
    Game Game,
    IReadOnlyList<PlatformCopy> Copies,
    BacklogCuration Curation,
    bool IsSuperseded,
    BacklogPlacement? Placement,
    IReadOnlyList<TraitAssessment> Traits);

/// <summary>Why a game cannot be tonight's recommendation, whatever the sliders say.</summary>
public enum Ineligibility { Excluded, NeverRecommend, RemovedFromBacklog, Finished, Abandoned, Playtest, Superseded, NoAvailableCopy, RejectedRecently }

/// <summary>One named reason for a recommendation's score. Reasons about a scale name it.</summary>
public sealed record FitContribution(string Reason, double Points, Trait? Trait = null);

/// <summary>The one game for tonight, with every point of its score explained.</summary>
public sealed record Recommendation(GameId GameId, double Total, IReadOnlyList<FitContribution> Contributions, int PolicyVersion);

public enum RecommendationDecision { Accepted, Rejected }

/// <summary>
/// What the person said to one recommendation, with everything that produced it, so any past answer can be
/// explained even after the policy or the library has changed.
/// </summary>
/// <param name="PlaytimeMinutes">Total playtime when the person answered, to tell whether they then played it.</param>
/// <param name="PlayedAt">When a platform reported play soon after the person accepted, or null.</param>
public sealed record RecommendationEvent(
    Guid Id,
    DateTimeOffset DecidedAt,
    RecommendationDecision Decision,
    TonightRequest Request,
    int EligibleCount,
    Recommendation Recommendation,
    int PlaytimeMinutes,
    bool AfterCorrection = false,
    DateTimeOffset? PlayedAt = null)
{
    public GameId GameId => Recommendation.GameId;
}

/// <summary>The answer, if there is one, and how many games each rule set aside.</summary>
public sealed record RecommendationResult(Recommendation? Chosen, int EligibleCount, IReadOnlyDictionary<Ineligibility, int> SetAside);
