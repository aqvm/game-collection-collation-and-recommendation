namespace GameLibrary.Infrastructure.Launchers;

/// <summary>A game a launcher's own files say belongs to the person.</summary>
public sealed record LauncherGame(string Platform, string ProductId, string Title, int? PlaytimeMinutes = null, Uri? Cover = null);

/// <summary>
/// What one file said: its games and how old it is, or why it could not be read. A file that is simply not
/// there produces nothing at all.
/// </summary>
public sealed record LauncherSource(string Name, DateTimeOffset AsOf, IReadOnlyList<LauncherGame> Games, string? Problem = null);

/// <summary>Where the launchers keep their data. Tests point these at folders of invented games.</summary>
public sealed record LauncherPaths(string LocalData, string CommonData)
{
    public static LauncherPaths Current { get; } = new(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));

    /// <summary>The catalog cache of Epic's current launcher.</summary>
    public string EpicCatalog => Path.Combine(LocalData, "com.epicgames.eglv2", "cache", "prod", "catalog-cache.json");

    /// <summary>The catalog cache of Epic's older launcher.</summary>
    public string EpicOldCatalog => Path.Combine(CommonData, "Epic", "EpicGamesLauncher", "Data", "Catalog", "catcache.bin");

    public string GalaxyDatabase => Path.Combine(CommonData, "GOG.com", "Galaxy", "storage", "galaxy-2.0.db");
}
