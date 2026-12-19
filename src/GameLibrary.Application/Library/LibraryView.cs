using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Application.Library;

/// <summary>A relationship as seen from one of its two games.</summary>
public sealed record RelatedGame(GameRelationship Relationship, GameId Other, string Description);

/// <summary>One canonical game with everything the interface shows about it, already derived.</summary>
public sealed record LibraryEntry(
    Game Game,
    IReadOnlyList<PlatformCopy> Copies,
    PreferredCopy? Preferred,
    BacklogCuration Backlog,
    BacklogPlacement? Placement,
    LifecycleSuggestion? Suggestion,
    IReadOnlyList<RelatedGame> Relationships,
    CoverArt? Artwork,
    IReadOnlyList<TraitAssessment> Traits,
    IReadOnlyList<GameEvidence> Evidence,
    IReadOnlyList<ResearchAttempt> Research)
{
    /// <summary>The DLC of the game's most played Steam copy, once it has been checked.</summary>
    public DlcReport? Dlc { get; init; }

    /// <summary>Whether DLC that changes the play is known to be missing from this game.</summary>
    public bool HasMissingDlc => !Game.IsExcluded && Dlc is { MissingGameplay: > 0 };

    /// <summary>The store's ID for the copy whose DLC can be checked, or null when there is none.</summary>
    public string? DlcAppId => Copies.FirstOrDefault(copy => copy.Platform == Domain.Platforms.Steam && uint.TryParse(copy.Key.ProductId, out _))?.Key.ProductId;

    /// <summary>The game's place on one scale, its correction applied.</summary>
    public TraitAssessment Trait(Trait trait) => Traits.First(assessment => assessment.Trait == trait);

    public GameId Id => Game.Id;

    public string Title => Game.Title;

    /// <summary>Total playtime across every copy: time spent on each platform is time spent playing.</summary>
    public int PlaytimeMinutes => Copies.Sum(copy => copy.PlaytimeMinutes);

    public DateTimeOffset? LastPlayedAt => Copies.Max(copy => copy.LastPlayedAt);

    public IEnumerable<string> Platforms => Copies.Select(copy => copy.Platform).Distinct(StringComparer.Ordinal);

    public AchievementProgress? BestAchievements => Copies.Select(copy => copy.Achievements).Where(progress => progress is { Total: > 0 }).MaxBy(progress => progress!.Value.Fraction);
}

/// <summary>
/// The whole library, derived once from a snapshot: entries with preferred copies, lifecycle suggestions,
/// the ranked backlog, and identity candidates. Immutable, so the interface can read it from any thread.
/// </summary>
public sealed class LibraryView
{
    private readonly Dictionary<GameId, LibraryEntry> _byId;

    private LibraryView(IReadOnlyList<LibraryEntry> entries, IReadOnlyList<BacklogPlacement> backlog, IReadOnlyList<IdentityCandidate> identityCandidates, IReadOnlyList<RecommendationCandidate> candidates, IReadOnlyList<RecommendationEvent> recommendations, IReadOnlyDictionary<GameId, RecommendationFeedback> feedback, IReadOnlyList<IdentityDecision> decisions, TasteProfile taste, TagMeanings meanings, DateTimeOffset computedAt)
    {
        Meanings = meanings;
        Taste = taste;
        Entries = entries;
        Backlog = backlog;
        IdentityCandidates = identityCandidates;
        Candidates = candidates;
        Recommendations = recommendations;
        Feedback = feedback;
        Decisions = decisions;
        ComputedAt = computedAt;
        _byId = entries.ToDictionary(entry => entry.Id);
    }

    public static LibraryView Empty { get; } = Build(LibrarySnapshot.Empty, DateTimeOffset.UnixEpoch);

    /// <summary>Every live game, excluded ones included, ordered by title.</summary>
    public IReadOnlyList<LibraryEntry> Entries { get; }

    /// <summary>The active library: what ordinary views, statistics, and recommendations may see.</summary>
    public IEnumerable<LibraryEntry> Active => Entries.Where(entry => !entry.Game.IsExcluded);

    /// <summary>Excluded games, recoverable only through the explicit purgatory view.</summary>
    public IEnumerable<LibraryEntry> Purgatory => Entries.Where(entry => entry.Game.IsExcluded);

    public IReadOnlyList<BacklogPlacement> Backlog { get; }

    public IEnumerable<LibraryEntry> RemovedFromBacklog => Active.Where(entry => entry.Backlog.IsRemoved);

    public IReadOnlyList<IdentityCandidate> IdentityCandidates { get; }

    /// <summary>The active library as the recommendation policy sees it. The policy decides which are eligible.</summary>
    public IReadOnlyList<RecommendationCandidate> Candidates { get; }

    /// <summary>Every answer the person gave to a recommendation, newest first.</summary>
    public IReadOnlyList<RecommendationEvent> Recommendations { get; }

    /// <summary>What those answers mean for recommending each game again.</summary>
    public IReadOnlyDictionary<GameId, RecommendationFeedback> Feedback { get; }

    public IReadOnlyList<IdentityDecision> Decisions { get; }

    public DateTimeOffset ComputedAt { get; }

    /// <summary>What the person has said about DLC, by its ID.</summary>
    public IReadOnlyDictionary<string, DlcChoice> DlcChoices { get; private init; } = new Dictionary<string, DlcChoice>();

    /// <summary>What this person's play says about their taste, from which novelty is judged.</summary>
    public TasteProfile Taste { get; }

    /// <summary>The person's own meanings for tags, already applied to every game's scales.</summary>
    public TagMeanings Meanings { get; }

    public LibraryEntry? Find(GameId id) => _byId.GetValueOrDefault(id);

    public LibraryEntry this[GameId id] => _byId[id];

    public static LibraryView Build(LibrarySnapshot snapshot, DateTimeOffset now)
    {
        var copiesByGame = snapshot.Copies.ToLookup(copy => copy.GameId);
        var curations = snapshot.Backlog.ToDictionary(curation => curation.GameId);
        var games = snapshot.Games.ToDictionary(game => game.Id);
        var minutesByPlatform = snapshot.Copies
            .Where(copy => games.TryGetValue(copy.GameId, out var game) && !game.IsExcluded)
            .GroupBy(copy => copy.Platform, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Sum(copy => copy.PlaytimeMinutes), StringComparer.Ordinal);

        bool IsActive(GameId id) => games.TryGetValue(id, out var game) && !game.IsExcluded;
        BacklogCuration CurationOf(GameId id) => curations.GetValueOrDefault(id) ?? BacklogCuration.Default(id);

        var facts = snapshot.Games
            .Where(game => !game.IsExcluded)
            .Select(game => new BacklogFacts(game, [.. copiesByGame[game.Id]], CurationOf(game.Id),
                RelationshipRules.IsSuperseded(game.Id, snapshot.Relationships, IsActive)))
            .ToArray();
        var backlog = BacklogPolicy.Rank(facts, now);
        var placements = backlog.ToDictionary(placement => placement.GameId);

        // Traits: evidence as gathered, judged by this person's taste and what tags mean to them, with their corrections on top.
        var meanings = new TagMeanings(snapshot.TagMeanings);
        var evidenceByGame = snapshot.Evidence.ToLookup(item => item.GameId);
        var attemptsByGame = snapshot.Attempts.ToLookup(attempt => attempt.GameId);
        var overrides = snapshot.Overrides.ToDictionary(item => (item.GameId, item.Trait), item => item.Value);
        var firstImports = snapshot.Copies
            .Where(copy => games.ContainsKey(copy.GameId))
            .GroupBy(copy => copy.Platform, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Min(copy => games[copy.GameId].AddedAt), StringComparer.Ordinal);
        bool ArrivedWithFirstImport(Game game) => copiesByGame[game.Id].Any(copy => game.AddedAt - firstImports[copy.Platform] < TimeSpan.FromHours(1));
        TraitFacts TraitFactsOf(Game game) => new(game, [.. copiesByGame[game.Id]], [.. evidenceByGame[game.Id].OrderBy(item => item.Source)], ArrivedWithFirstImport(game));
        var taste = TraitPolicy.Taste(snapshot.Games.Select(TraitFactsOf));
        IReadOnlyList<TraitAssessment> TraitsOf(Game game) =>
        [
            .. TraitPolicy.Assess(TraitFactsOf(game), taste, now, meanings)
                .Select(assessment => overrides.TryGetValue((game.Id, assessment.Trait), out var value) ? assessment with { Override = value } : assessment),
        ];

        var listings = snapshot.Dlc.ToDictionary(listing => listing.AppId, StringComparer.Ordinal);
        var choices = snapshot.DlcChoices.ToDictionary(choice => choice.Id, StringComparer.Ordinal);

        var entries = snapshot.Games
            .OrderBy(game => game.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(game => game.Id.Value)
            .Select(game =>
            {
                IReadOnlyList<PlatformCopy> copies = [.. copiesByGame[game.Id].OrderByDescending(copy => copy.PlaytimeMinutes)];
                var related = snapshot.Relationships
                    .Where(relationship => relationship.Involves(game.Id) && games.ContainsKey(relationship.Other(game.Id)))
                    .Select(relationship => new RelatedGame(relationship, relationship.Other(game.Id),
                        RelationshipRules.Describe(relationship, game.Id, games[relationship.Other(game.Id)].Title)))
                    .ToArray();
                return new LibraryEntry(
                    game,
                    copies,
                    PreferredCopyPolicy.Choose(copies, minutesByPlatform),
                    CurationOf(game.Id),
                    placements.GetValueOrDefault(game.Id),
                    LifecyclePolicy.Suggest(game, copies, now),
                    related,
                    snapshot.Artwork.GetValueOrDefault(game.Id),
                    TraitsOf(game),
                    [.. evidenceByGame[game.Id].OrderBy(item => item.Source)],
                    [.. attemptsByGame[game.Id]]);
            })
            .Select(entry => entry.DlcAppId is { } appId && listings.TryGetValue(appId, out var listing)
                ? entry with { Dlc = DlcPolicy.Report(listing, choices, now) }
                : entry)
            .ToArray();

        var traits = entries.ToDictionary(entry => entry.Id, entry => entry.Traits);
        var candidates = facts
            .Select(item => new RecommendationCandidate(item.Game, item.Copies, item.Curation, item.IsSuperseded, placements.GetValueOrDefault(item.Game.Id), traits[item.Game.Id]))
            .ToArray();

        // Only the latest answer about a game counts: accepting it later settles an earlier rejection.
        var answers = snapshot.Recommendations.OrderByDescending(answer => answer.DecidedAt).ToArray();
        var rejections = answers.DistinctBy(answer => answer.GameId).Where(answer => answer.Decision == RecommendationDecision.Rejected).ToDictionary(answer => answer.GameId);
        var feedback = rejections.Keys.Union(snapshot.NeverRecommend).ToDictionary(id => id, id =>
        {
            var rejection = rejections.GetValueOrDefault(id);
            return new RecommendationFeedback(snapshot.NeverRecommend.Contains(id), rejection?.DecidedAt, rejection?.AfterCorrection ?? false);
        });

        var keptSeparate = snapshot.Decisions
            .Where(decision => decision is { Kind: IdentityDecisionKind.KeepSeparate, IsReverted: false })
            .ToArray();
        var identityCandidates = IdentityMatching.FindCandidates(
            snapshot.Games.Where(game => !game.IsExcluded),
            (first, second) => keptSeparate.Any(decision => decision.Concerns(first, second)));

        return new LibraryView(entries, backlog, identityCandidates, candidates, answers, feedback, [.. snapshot.Decisions.OrderByDescending(decision => decision.DecidedAt)], taste, meanings, now) { DlcChoices = choices };
    }
}
