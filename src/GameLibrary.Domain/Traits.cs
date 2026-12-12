namespace GameLibrary.Domain;

/// <summary>
/// The six scales a game is placed on for recommendation. Each runs from its first pole (0) to its second (1).
/// </summary>
public enum Trait
{
    /// <summary>Familiar (0) to novel (1), judged against the games this person has played most.</summary>
    Novelty,

    /// <summary>Thinking (0) to vibing (1).</summary>
    Thinking,

    /// <summary>Short sessions (0) to long sessions (1).</summary>
    Session,

    /// <summary>Relaxing (0) to intense (1).</summary>
    Intensity,

    /// <summary>Short to complete (0) to a long commitment (1).</summary>
    Commitment,

    /// <summary>Recently acquired (0) to long neglected (1).</summary>
    Neglect,
}

/// <summary>Where a piece of evidence came from. Sources are named, never anonymous.</summary>
public enum EvidenceSource { SteamStore, SteamTags, Wikidata, Igdb, Library }

/// <summary>A descriptive tag and how strongly its source asserts it (for Steam player tags, the vote share).</summary>
public sealed record WeightedTag(string Name, double Strength);

/// <summary>Typical time to finish a game, in hours, from a named source.</summary>
public sealed record TimeToBeat(double? MainHours, double? CompleteHours, int? Submissions);

/// <summary>
/// What one source said about one game at one moment. Evidence is kept as retrieved so a changed policy can be
/// re-applied without asking the source again.
/// </summary>
public sealed record GameEvidence(
    GameId GameId,
    EvidenceSource Source,
    DateTimeOffset RetrievedAt,
    IReadOnlyList<WeightedTag> Tags,
    TimeToBeat? TimeToBeat = null,
    string? Reference = null);

/// <summary>One named reason a trait value moved, and by how much it was weighted.</summary>
/// <param name="Tag">The tag whose meaning this reason rests on, if it rests on one.</param>
/// <param name="IsPersonal">True when that meaning is the person's own rather than the app's.</param>
public sealed record TraitReason(string Description, EvidenceSource Source, double Pull, double Weight, string? Tag = null, bool IsPersonal = false);

/// <summary>
/// A game's place on one scale, with how sure the app is and exactly why. A person's correction is kept apart
/// from the assessed value, so research can be repeated without losing it.
/// </summary>
public sealed record TraitAssessment(
    Trait Trait,
    double Value,
    double Confidence,
    IReadOnlyList<TraitReason> Reasons,
    int PolicyVersion,
    double? Override = null)
{
    /// <summary>Below this the value is shown as a guess, never as a fact.</summary>
    public const double LowConfidence = 0.3;

    /// <summary>The value used everywhere else: the person's correction if there is one.</summary>
    public double Effective => Override ?? Value;

    public bool IsOverridden => Override is not null;

    public bool IsLowConfidence => !IsOverridden && Confidence < LowConfidence;

    /// <summary>The neutral, honest starting point when nothing is known yet.</summary>
    public static TraitAssessment Provisional(Trait trait, int policyVersion) => new(trait, 0.5, 0, [], policyVersion);
}

/// <summary>What happened the last time a source was asked about a game.</summary>
public enum ResearchOutcome { Found, NotFound, Failed }

/// <summary>Remembered so a source is not asked again too soon, and never hammered about a game it does not know.</summary>
public sealed record ResearchAttempt(GameId GameId, EvidenceSource Source, DateTimeOffset AttemptedAt, ResearchOutcome Outcome);

/// <summary>A person's correction of one scale for one game. It outlives any later research.</summary>
public sealed record TraitOverride(GameId GameId, Trait Trait, double Value, DateTimeOffset ChangedAt);
