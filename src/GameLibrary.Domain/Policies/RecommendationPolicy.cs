namespace GameLibrary.Domain.Policies;

/// <summary>
/// Chooses the one game for tonight. Rules first set aside games that should never be suggested; the rest are
/// scored, every point from a named reason, and the highest wins. The same library, request and moment always
/// give the same answer.
/// </summary>
public static class RecommendationPolicy
{
    /// <summary>Recorded with every recommendation so a changed formula is never mistaken for changed facts.</summary>
    public const int Version = 1;

    /// <summary>The most one slider can add. Larger than everything else together can give one unpinned game, so tonight's mood leads.</summary>
    public const double SliderPoints = 40;

    private const double BacklogPoints = 20;
    private const double PinnedPoints = 15;
    private const double TastePoints = 8;
    private const double RejectionPoints = 40;

    /// <summary>A rejected game is not offered again tonight.</summary>
    public static readonly TimeSpan RejectionPause = TimeSpan.FromHours(16);

    /// <summary>After the pause a rejection still counts against a game, fading to nothing by now.</summary>
    public static readonly TimeSpan RejectionFades = TimeSpan.FromDays(14);

    public static RecommendationResult Recommend(
        IReadOnlyCollection<RecommendationCandidate> candidates,
        TonightRequest request,
        IReadOnlyDictionary<GameId, RecommendationFeedback> feedback,
        DateTimeOffset now)
    {
        RecommendationFeedback FeedbackOn(RecommendationCandidate candidate) => feedback.GetValueOrDefault(candidate.Game.Id) ?? RecommendationFeedback.None;

        var judged = candidates.Select(candidate => (candidate, reason: WhyNot(candidate, FeedbackOn(candidate), now))).ToArray();
        var eligible = judged.Where(item => item.reason is null).Select(item => item.candidate).ToArray();
        var setAside = judged.Where(item => item.reason is not null).GroupBy(item => item.reason!.Value).ToDictionary(group => group.Key, group => group.Count());

        var standings = Standings(candidates);
        var chosen = eligible
            .Select(candidate => (candidate, score: Score(candidate, request, FeedbackOn(candidate), standings, candidates.Count, now)))
            .OrderByDescending(item => item.score.Total)
            .ThenBy(item => item.candidate.Placement?.Rank ?? int.MaxValue)
            .ThenBy(item => item.candidate.Game.Id.Value)
            .Select(item => item.score)
            .FirstOrDefault();
        return new RecommendationResult(chosen, eligible.Length, setAside);
    }

    /// <summary>
    /// Scores one game exactly as <see cref="Recommend"/> would, whether or not it would win. This keeps the reasons
    /// for a game already shown up to date without choosing another. Null when the game is not a candidate.
    /// </summary>
    public static Recommendation? Explain(
        GameId game,
        IReadOnlyCollection<RecommendationCandidate> candidates,
        TonightRequest request,
        IReadOnlyDictionary<GameId, RecommendationFeedback> feedback,
        DateTimeOffset now)
        => candidates.FirstOrDefault(candidate => candidate.Game.Id == game) is { } shown
            ? Score(shown, request, feedback.GetValueOrDefault(game) ?? RecommendationFeedback.None, Standings(candidates), candidates.Count, now)
            : null;

    private static TraitStandings Standings(IReadOnlyCollection<RecommendationCandidate> candidates)
        => TraitStandings.Of(candidates.Where(candidate => !candidate.Game.IsExcluded).Select(candidate => candidate.Traits));

    /// <summary>The first rule that sets a game aside, or null when it may be recommended.</summary>
    public static Ineligibility? WhyNot(RecommendationCandidate candidate, RecommendationFeedback feedback, DateTimeOffset now)
    {
        if (candidate.Game.IsExcluded) return Ineligibility.Excluded;
        if (feedback.NeverRecommend) return Ineligibility.NeverRecommend;
        if (candidate.Curation.IsRemoved) return Ineligibility.RemovedFromBacklog;
        switch (candidate.Game.State)
        {
            case LifecycleState.Done: return Ineligibility.Finished;
            case LifecycleState.Abandoned: return Ineligibility.Abandoned;
            case LifecycleState.Playtest: return Ineligibility.Playtest;
        }
        if (candidate.IsSuperseded) return Ineligibility.Superseded;
        if (candidate.Copies.All(copy => copy.IsMissing)) return Ineligibility.NoAvailableCopy;
        if (feedback.LastRejectedAt is { } rejected && now - rejected < RejectionPause) return Ineligibility.RejectedRecently;
        return null;
    }

    private static Recommendation Score(RecommendationCandidate candidate, TonightRequest request, RecommendationFeedback feedback, TraitStandings standings, int librarySize, DateTimeOffset now)
    {
        var contributions = new List<FitContribution>();
        foreach (var assessment in candidate.Traits)
        {
            if (request.Targets.TryGetValue(assessment.Trait, out var target))
                contributions.Add(Fit(assessment, Math.Clamp(target, 0, 1), standings));
        }

        if (candidate.Placement is { } placement)
        {
            var height = librarySize <= 1 ? 1 : 1 - (placement.Rank - 1) / (double)(librarySize - 1);
            contributions.Add(new($"Number {placement.Rank:N0} in your backlog", BacklogPoints * height));
            if (placement.IsPinned)
                contributions.Add(new("You pinned it", PinnedPoints));
        }

        // Taste breaks near-ties, and only when the person has not said tonight how familiar a game should be.
        var novelty = candidate.Traits.FirstOrDefault(assessment => assessment.Trait == Trait.Novelty);
        if (!request.Targets.ContainsKey(Trait.Novelty) && novelty is { IsLowConfidence: false })
        {
            var likeness = 1 - standings.Find(Trait.Novelty, novelty.Effective).Position;
            if (likeness > 0.5)
                contributions.Add(new("Close to what you play most", TastePoints * (likeness - 0.5) * 2));
        }

        if (feedback is { LastRejectedAt: { } rejected, RejectedAfterCorrection: false } && now - rejected < RejectionFades)
            contributions.Add(new($"You turned it down {Elapsed.Ago(now - rejected)}", -RejectionPoints * (1 - (now - rejected) / RejectionFades)));

        var ordered = contributions.OrderByDescending(item => Math.Abs(item.Points)).ToArray();
        return new Recommendation(candidate.Game.Id, ordered.Sum(item => item.Points), ordered, Version);
    }

    /// <summary>
    /// Points for how near a game stands to a slider, measured against a typical game's distance. A typical game
    /// gets nothing, a better match gains, a worse one loses, and all of it shrinks with uncertainty. A game the
    /// app knows nothing about is therefore treated as typical, neither favoured nor punished.
    /// </summary>
    private static FitContribution Fit(TraitAssessment assessment, double target, TraitStandings standings)
    {
        var standing = standings.Find(assessment.Trait, assessment.Effective);
        var typicalDistance = (target * target + (1 - target) * (1 - target)) / 2;
        var confidence = assessment.IsOverridden ? 1 : assessment.Confidence;
        var points = SliderPoints * 2 * confidence * (typicalDistance - Math.Abs(standing.Position - target));
        return new FitContribution(Describe(assessment, standing), points, assessment.Trait);
    }

    private static string Describe(TraitAssessment assessment, Standing standing)
    {
        var (name, low, high) = assessment.Trait switch
        {
            Trait.Novelty => ("how familiar it is", "More familiar", "More novel"),
            Trait.Thinking => ("how much thinking it takes", "More about thinking", "More about vibing"),
            Trait.Session => ("how long a session takes", "Shorter sessions", "Longer sessions"),
            Trait.Intensity => ("how intense it is", "More relaxing", "More intense"),
            Trait.Commitment => ("how long it takes to finish", "Quicker to finish", "Longer to finish"),
            Trait.Neglect => ("how long you have neglected it", "Touched more recently", "Neglected longer"),
            _ => throw new ArgumentOutOfRangeException(nameof(assessment), assessment.Trait, null),
        };
        if (assessment.IsLowConfidence)
            return $"Not sure {name}";
        var (pole, share) = standing.ShareBelow > standing.ShareAbove ? (high, standing.ShareBelow) : (low, standing.ShareAbove);
        return share == 0 ? $"Typical of your library for {name}" : $"{pole} than {Math.Floor(share * 100):0}% of your games";
    }
}
