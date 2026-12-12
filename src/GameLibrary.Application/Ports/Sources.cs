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
    Uri? Locate(PlatformCopy copy);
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
