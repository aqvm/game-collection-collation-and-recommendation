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
    CoverArt? Artwork)
{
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

    private LibraryView(IReadOnlyList<LibraryEntry> entries, IReadOnlyList<BacklogPlacement> backlog, IReadOnlyList<IdentityCandidate> candidates, IReadOnlyList<IdentityDecision> decisions, DateTimeOffset computedAt)
    {
        Entries = entries;
        Backlog = backlog;
        IdentityCandidates = candidates;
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

    public IReadOnlyList<IdentityDecision> Decisions { get; }

    public DateTimeOffset ComputedAt { get; }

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
                    snapshot.Artwork.GetValueOrDefault(game.Id));
            })
            .ToArray();

        var keptSeparate = snapshot.Decisions
            .Where(decision => decision is { Kind: IdentityDecisionKind.KeepSeparate, IsReverted: false })
            .ToArray();
        var candidates = IdentityMatching.FindCandidates(
            snapshot.Games.Where(game => !game.IsExcluded),
            (first, second) => keptSeparate.Any(decision => decision.Concerns(first, second)));

        return new LibraryView(entries, backlog, candidates, [.. snapshot.Decisions.OrderByDescending(decision => decision.DecidedAt)], now);
    }
}
