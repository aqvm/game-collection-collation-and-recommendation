using GameLibrary.Domain;

namespace GameLibrary.Application.Ports;

/// <summary>Everything the library knows, read in one consistent pass.</summary>
public sealed record LibrarySnapshot(
    IReadOnlyList<Game> Games,
    IReadOnlyList<PlatformCopy> Copies,
    IReadOnlyList<BacklogCuration> Backlog,
    IReadOnlyList<GameRelationship> Relationships,
    IReadOnlyList<IdentityDecision> Decisions,
    IReadOnlyDictionary<GameId, CoverArt> Artwork,
    IReadOnlyList<GameEvidence> Evidence,
    IReadOnlyList<TraitOverride> Overrides,
    IReadOnlyList<ResearchAttempt> Attempts,
    IReadOnlyList<RecommendationEvent> Recommendations,
    IReadOnlySet<GameId> NeverRecommend,
    IReadOnlyList<TagMeaning> TagMeanings)
{
    public IReadOnlyList<DlcListing> Dlc { get; init; } = [];

    public IReadOnlyList<DlcChoice> DlcChoices { get; init; } = [];

    public static LibrarySnapshot Empty { get; } = new([], [], [], [], [], new Dictionary<GameId, CoverArt>(), [], [], [], [], new HashSet<GameId>(), []);
}

/// <summary>A cached cover image and the colour drawn from it.</summary>
public sealed record CoverArt(Uri Source, string CacheKey, uint? AccentArgb, DateTimeOffset UpdatedAt);

public interface ILibraryStore
{
    /// <summary>Reads all live (unmerged) games, including excluded ones, with everything attached to them.</summary>
    Task<LibrarySnapshot> LoadAsync(CancellationToken cancellationToken);
}

/// <summary>The person's curation. Platform facts are never written here.</summary>
public interface ICurationStore
{
    Task SetLifecyclesAsync(IReadOnlyDictionary<GameId, Lifecycle> lifecycles, CancellationToken cancellationToken);

    Task SetExcludedAsync(IReadOnlyCollection<GameId> games, bool excluded, string reason, CancellationToken cancellationToken);

    /// <summary>Saves the given curations, replacing any existing curation for the same games.</summary>
    Task SaveBacklogAsync(IReadOnlyCollection<BacklogCuration> curations, CancellationToken cancellationToken);

    Task AddRelationshipAsync(GameRelationship relationship, CancellationToken cancellationToken);

    Task RemoveRelationshipAsync(Guid relationshipId, CancellationToken cancellationToken);

    Task SetNoteAsync(CopyKey copy, string? note, CancellationToken cancellationToken);
}

/// <summary>Reversible identity decisions. Each runs in one transaction and is recorded for audit.</summary>
public interface IIdentityStore
{
    Task<IdentityDecision> MergeAsync(GameId source, GameId target, string reason, CancellationToken cancellationToken);

    Task<IdentityDecision> SplitAsync(CopyKey copy, string title, CancellationToken cancellationToken);

    Task<IdentityDecision> KeepSeparateAsync(GameId first, GameId second, CancellationToken cancellationToken);

    /// <summary>Reverses a merge, split, or keep-separate decision as far as later changes allow.</summary>
    Task RevertAsync(Guid decisionId, CancellationToken cancellationToken);
}

/// <summary>Ownership facts: platform observations and the person's manual entries.</summary>
public interface IOwnershipStore
{
    Task<ReconcileResult> ReconcileAsync(OwnershipObservation observation, CancellationToken cancellationToken);

    /// <summary>Classifies each entry as a create, an update, or a conflict, without writing anything.</summary>
    Task<IReadOnlyList<ImportOutcome>> PlanManualImportAsync(IReadOnlyList<ManualCopyEntry> entries, CancellationToken cancellationToken);

    /// <summary>Applies all entries in one transaction, or none of them.</summary>
    Task<ImportResult> ImportManualAsync(IReadOnlyList<ManualCopyEntry> entries, CancellationToken cancellationToken);

    Task SetAchievementsAsync(CopyKey copy, AchievementProgress? progress, DateTimeOffset checkedAt, CancellationToken cancellationToken);

    /// <summary>Copies whose achievements were never checked, or whose playtime changed since the last check.</summary>
    Task<IReadOnlyList<CopyKey>> CopiesNeedingAchievementCheckAsync(string platform, CancellationToken cancellationToken);

    /// <summary>Deletes a platform's observations and copies, and any game left with no copies.</summary>
    Task DeletePlatformDataAsync(string platform, CancellationToken cancellationToken);
}

public interface IArtworkStore
{
    Task SetArtworkAsync(GameId game, CoverArt artwork, CancellationToken cancellationToken);

    Task SetAccentAsync(GameId game, uint accentArgb, CancellationToken cancellationToken);
}

public interface IConnectionStore
{
    Task<SteamConnection?> GetSteamAsync(CancellationToken cancellationToken);

    Task SaveSteamAsync(SteamConnection? connection, CancellationToken cancellationToken);

    Task RecordSyncAsync(SyncRun run, CancellationToken cancellationToken);

    Task<SyncRun?> LastSyncAsync(string platform, CancellationToken cancellationToken);
}

/// <summary>Evidence gathered about games, what was tried, and the person's corrections.</summary>
public interface IResearchStore
{
    /// <summary>Keeps the latest evidence per game and source, and records each attempt, in one transaction.</summary>
    Task SaveResearchAsync(IReadOnlyList<GameEvidence> evidence, IReadOnlyList<ResearchAttempt> attempts, CancellationToken cancellationToken);

    /// <summary>Forgets everything one source said and every attempt to ask it, as when it is disconnected.</summary>
    Task DeleteResearchAsync(EvidenceSource source, CancellationToken cancellationToken);

    /// <summary>Sets or (with null) clears a correction. Every change is kept in the correction history.</summary>
    Task SetTraitOverrideAsync(GameId game, Trait trait, double? value, DateTimeOffset changedAt, CancellationToken cancellationToken);
}

/// <summary>The person's own meanings for tags, kept apart from the app's defaults.</summary>
public interface ITagMeaningStore
{
    /// <summary>Saves what one tag means on the given scales, in one transaction. A null meaning returns that scale to the default.</summary>
    Task SetTagMeaningsAsync(string tag, IReadOnlyDictionary<Trait, PersonalMeaning?> changes, DateTimeOffset changedAt, CancellationToken cancellationToken);
}

/// <summary>What the person said to each recommendation, and the games they never want recommended.</summary>
public interface IRecommendationStore
{
    /// <summary>
    /// Records an answer. The store itself notes whether the person corrected the game's scales within
    /// <paramref name="correctionWindow"/> before answering.
    /// </summary>
    Task RecordRecommendationAsync(RecommendationEvent answer, TimeSpan correctionWindow, CancellationToken cancellationToken);

    Task RemoveRecommendationAsync(Guid id, CancellationToken cancellationToken);

    Task SetNeverRecommendAsync(GameId game, bool never, DateTimeOffset changedAt, CancellationToken cancellationToken);
}

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken);

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken);
}

/// <summary>Holds secrets in the operating system's credential vault, never in the database.</summary>
public interface ISecretVault
{
    Task StoreAsync(string reference, string secret, CancellationToken cancellationToken);

    Task<string?> GetAsync(string reference, CancellationToken cancellationToken);

    Task RemoveAsync(string reference, CancellationToken cancellationToken);
}

/// <summary>A structured, redacting local log. Callers pass only fields that are safe to keep.</summary>
public interface IStructuredLogger
{
    void Write(string eventName, IReadOnlyDictionary<string, object?> fields);
}

/// <summary>DLC as the store listed it, and what the person has said about it, kept apart so a fresh check never undoes them.</summary>
public interface IDlcStore
{
    Task SaveDlcAsync(DlcListing listing, CancellationToken cancellationToken);

    /// <summary>Sets what the person has said about each item. A choice that says nothing is forgotten.</summary>
    Task SetDlcChoicesAsync(IReadOnlyCollection<DlcChoice> choices, CancellationToken cancellationToken);
}

/// <summary>Which insights have been shown, and when.</summary>
public interface IInsightStore
{
    Task<IReadOnlyList<InsightSighting>> LoadInsightSightingsAsync(CancellationToken cancellationToken);

    Task SaveInsightSightingAsync(InsightSighting sighting, CancellationToken cancellationToken);
}
