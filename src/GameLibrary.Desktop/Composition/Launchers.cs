using GameLibrary.Integrations.Steam;

namespace GameLibrary.Desktop.Composition;

/// <summary>A game launcher found on this computer, and whether the app can connect to it.</summary>
internal sealed record Launcher(string Name, bool CanConnect);

/// <summary>Looks only for whether launchers are installed. Nothing of theirs is opened or read.</summary>
internal static class Launchers
{
    public static IReadOnlyList<Launcher> Find()
    {
        List<Launcher> found = [];
        if (SteamStoreDlc.FindSteam() is { } steam && Directory.Exists(steam)) found.Add(new("Steam", true));
        if (Exists(Environment.SpecialFolder.CommonApplicationData, "Epic", "EpicGamesLauncher")) found.Add(new("Epic Games", false));
        if (Exists(Environment.SpecialFolder.ProgramFilesX86, "GOG Galaxy")) found.Add(new("GOG Galaxy", false));
        return found;
    }

    private static bool Exists(Environment.SpecialFolder root, params string[] parts)
        => Directory.Exists(Path.Combine([Environment.GetFolderPath(root), .. parts]));
}
