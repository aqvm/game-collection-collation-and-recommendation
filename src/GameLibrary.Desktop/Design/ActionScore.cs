namespace GameLibrary.Desktop.Design;

/// <summary>Short call and response motifs. Pitches are semitones above D4, delay is in milliseconds.</summary>
internal static class ActionScore
{
    internal static readonly (string Action, int Root, int Answer, int Delay)[] Notes =
    [
        ("Open", 0, 7, 36), ("Close", 7, 0, 36), ("Clear", 12, -5, 45),
        ("Notifications", 12, 19, 56), ("Recent activity", 9, 14, 68),
        ("Dismiss", 16, 9, 24), ("Clear all", 19, 0, 56), ("Undo", 12, 2, 64),
        ("Cancel", 5, -3, 38), ("Save", 0, 12, 54), ("Accept", 7, 16, 48),
        ("Library", -5, 4, 29), ("Purgatory", -5, -12, 53), ("Shuffle", 9, -5, 16),
        ("Research now", 4, 14, 67), ("Correct", 14, 19, 32), ("Use researched value", 14, 4, 67),
        ("Add note", 2, 9, 43), ("Edit note", 4, 9, 32), ("Save note", 2, 14, 54),
        ("Clear selection", 7, -5, 23), ("Open in library", -5, 7, 41), ("Show in backlog", 2, -5, 41),
        ("Pin", -12, 7, 12), ("Pin all", -12, 12, 18), ("Unpin", 7, -12, 30),
        ("Move up", 7, 12, 27), ("Move down", 12, 7, 27), ("Show removed", -7, 2, 60),
        ("Remove", 4, -8, 32), ("Remove all", 4, -15, 52), ("Restore", -8, 4, 32), ("Restore all", -15, 4, 52),
        ("Send to purgatory", 0, -12, 61), ("Send all to purgatory", 0, -17, 71),
        ("Restore from purgatory", -12, 0, 61), ("Restore all from purgatory", -17, 0, 71),
        ("Merge into…", 9, 4, 41), ("Merge", 16, 4, 48), ("Keep first", 9, 0, 29), ("Keep second", 0, 9, 29),
        ("Split off", 4, 16, 57), ("Split", 4, 19, 41), ("Different games", 12, -3, 73),
        ("Related…", 0, 4, 35), ("Relate…", 2, 7, 43), ("Relate", 4, 7, 35),
        ("Remove this relationship", 7, -8, 42), ("Related game", 9, 12, 48),
        ("CommitMood", -12, 4, 52), ("ClearMood", 16, 0, 56), ("Change my mood", 16, 7, 69),
        ("Pick again", 2, 16, 43), ("I'll play this", -5, 12, 37), ("Not tonight", 9, -3, 42),
        ("Never suggest it", 9, -15, 55), ("Allow again", -15, 9, 55),
        ("Take a look", 4, 12, 34), ("TagsBack", 12, 4, 34), ("Use the app's meaning", 14, 2, 61),
        ("TagFilterInUse", 0, 5, 26), ("TagFilterSilent", 0, -3, 26), ("TagFilterYours", 0, 9, 26),
        ("StronglyLow", 7, -10, 42), ("LeansLow", 7, 2, 42), ("Nothing", 7, 7, 42),
        ("LeansHigh", 7, 14, 42), ("StronglyHigh", 7, 21, 42),
        ("ConnectSteam", -7, 12, 62), ("ConnectIgdb", -3, 16, 62),
        ("Disconnect…", 16, -3, 62), ("Disconnect", 12, -7, 62), ("Change…", 2, 12, 39),
        ("SteamTerms", 0, 16, 31), ("IgdbTerms", 4, 21, 31), ("Sync now", 2, 19, 58),
        ("Add to library", -7, 9, 45), ("Show it", 9, 19, 37), ("Choose a file…", -3, 7, 42),
        ("Preview", 5, 12, 40), ("Import", -10, 9, 63), ("Source", 5, 16, 51),
        ("Open the data folder", -5, 9, 41), ("Fetch missing covers", 0, 14, 46),
        ("Clear cached covers…", 14, -5, 46), ("Clear covers", 14, -12, 63),
        ("RandomizeTune", 5, 19, 46), ("SoundEnabled", 12, 24, 68), ("Reduce motion", 4, 0, 24), ("Full motion", 4, 17, 44),
        ("Follow Windows", 4, 5, 32), ("Mark as", 7, 9, 28),
        ("Unsorted", 0, 2, 32), ("Unplayed", 0, 4, 32), ("Playing", 0, 12, 32), ("Paused", 0, 0, 48),
        ("Done", 0, 19, 32), ("Abandoned", 0, -8, 32), ("Endless", 0, 16, 32), ("Playtest", 0, 7, 32),
        ("Filter All", 12, 12, 21), ("Filter Unsorted", 12, 2, 21), ("Filter Unplayed", 12, 4, 21),
        ("Filter Playing", 12, 16, 21), ("Filter Paused", 12, 9, 21), ("Filter Done", 12, 19, 21),
        ("Filter Abandoned", 12, -8, 21), ("Filter Endless", 12, 21, 21), ("Filter Playtest", 12, 7, 21),
    ];

    private static readonly Dictionary<string, int> Index = Notes.Select((note, i) => (note.Action, i))
        .ToDictionary(pair => pair.Action, pair => pair.i, StringComparer.Ordinal);

    public static int Find(string action) => Index.GetValueOrDefault(action, -1);
}
