using GameLibrary.Domain;

namespace GameLibrary.Application.Ports;

/// <summary>The parts of the Steam Web API the library uses. Implementations never log the key.</summary>
public interface ISteamApi
{
    /// <summary>Turns a profile URL, vanity URL, or SteamID64 into a SteamID64.</summary>
    Task<string> ResolveProfileAsync(string profile, CancellationToken cancellationToken);

    Task<OwnershipObservation> GetOwnedGamesAsync(string steamId, CancellationToken cancellationToken);

    /// <summary>Returns achievement progress, or null when the game has none or the profile hides them.</summary>
    Task<AchievementProgress?> GetAchievementsAsync(string steamId, string appId, CancellationToken cancellationToken);
}

public interface ISteamApiFactory
{
    ISteamApi Create(string apiKey);
}

/// <summary>Raised when Steam refuses the API key, so the person can be told exactly what to fix.</summary>
public sealed class SteamKeyRejectedException : Exception
{
    public SteamKeyRejectedException() : base("Steam rejected the API key.") { }

    public SteamKeyRejectedException(string message) : base(message) { }

    public SteamKeyRejectedException(string message, Exception innerException) : base(message, innerException) { }
}

/// <summary>Knows where a platform publishes cover art for its products.</summary>
public interface IArtworkSource
{
    /// <summary>Reads whatever <see cref="Locate"/> will need, given the copies that are still without a cover.</summary>
    Task PrepareAsync(IReadOnlyList<PlatformCopy> missing, CancellationToken cancellationToken) => Task.CompletedTask;

    Uri? Locate(PlatformCopy copy);
}

/// <summary>Looks up a cover by title, for games no platform publishes one for.</summary>
public interface IArtworkSearch
{
    /// <summary>Where covers are, for those of the games that could be matched.</summary>
    Task<IReadOnlyDictionary<GameId, Uri>> FindAsync(IReadOnlyList<(GameId Game, string Title)> games, CancellationToken cancellationToken);
}

/// <summary>A bounded local cache of downloaded images, keyed by a hash of their source.</summary>
public interface IArtworkCache
{
    Task<string> CacheAsync(Uri source, CancellationToken cancellationToken);

    /// <summary>The local file for a key, or null when it is not (or no longer) cached.</summary>
    string? PathFor(string cacheKey);

    long SizeInBytes { get; }

    void Clear();
}

/// <summary>A second opinion on which DLC are expansions, for those the store's own words do not settle.</summary>
public interface IDlcExpansions
{
    ValueTask<bool> IsReadyAsync(CancellationToken cancellationToken);

    /// <summary>Which of these Steam DLC IDs are listed as expansions.</summary>
    Task<IReadOnlySet<string>> FindExpansionsAsync(IReadOnlyCollection<string> dlcIds, CancellationToken cancellationToken);
}

/// <summary>Raised when the store has no page for a game, so there is nothing to list and nothing wrong to retry.</summary>
public sealed class DlcUnlistedException(string message = "Steam's store has no page for this game, so its DLC cannot be listed.")
    : InvalidOperationException(message);

/// <summary>Where a game's DLC is looked up.</summary>
public interface IDlcSource
{
    /// <summary>Every piece of DLC the platform lists for a game, marked where this computer proves it is owned.</summary>
    Task<IReadOnlyList<DlcItem>> FetchAsync(string appId, CancellationToken cancellationToken);
}
