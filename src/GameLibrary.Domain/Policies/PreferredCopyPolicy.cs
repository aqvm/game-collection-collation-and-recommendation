namespace GameLibrary.Domain.Policies;

/// <summary>The copy that represents a game, and the plain-language reason it was chosen.</summary>
public sealed record PreferredCopy(PlatformCopy Copy, string Reason);

/// <summary>
/// Chooses the meaningful copy of a game: the one with the most playtime, then the one on the platform the
/// person plays most, then a platform-reported copy over a manual one. Name order breaks any remaining tie
/// so the choice never flickers between launches.
/// </summary>
public static class PreferredCopyPolicy
{
    public static PreferredCopy? Choose(IReadOnlyList<PlatformCopy> copies, IReadOnlyDictionary<string, int> minutesByPlatform)
    {
        var present = copies.Where(copy => !copy.IsMissing).ToArray();
        var pool = present.Length > 0 ? present : [.. copies];
        if (pool.Length == 0) return null;

        int PlatformMinutes(PlatformCopy copy) => minutesByPlatform.GetValueOrDefault(copy.Platform);
        var ranked = pool
            .OrderByDescending(copy => copy.PlaytimeMinutes)
            .ThenByDescending(PlatformMinutes)
            .ThenBy(copy => copy.Origin)
            .ThenBy(copy => copy.Platform, StringComparer.Ordinal)
            .ThenBy(copy => copy.Key.ProductId, StringComparer.Ordinal)
            .ToArray();

        var chosen = ranked[0];
        if (ranked.Length == 1) return new(chosen, pool.Length == copies.Count ? "The only copy." : "The only copy still reported by its platform.");

        var runnerUp = ranked[1];
        var reason = chosen.PlaytimeMinutes != runnerUp.PlaytimeMinutes
            ? $"Most played copy ({Playtime.Format(chosen.PlaytimeMinutes)})."
            : PlatformMinutes(chosen) != PlatformMinutes(runnerUp)
                ? $"Tied on playtime; {chosen.Platform} is where you play most."
                : chosen.Origin != runnerUp.Origin
                    ? "Tied on playtime; platform-reported copies are preferred over manual entries."
                    : "Tied on playtime and platform use; chosen by name so the choice stays stable.";
        return new(chosen, reason);
    }
}

public static class Playtime
{
    public static string Format(int minutes) => minutes switch
    {
        0 => "not played",
        < 60 => $"{minutes} min",
        _ when minutes % 60 == 0 => $"{minutes / 60} h",
        _ => $"{minutes / 60} h {minutes % 60} min",
    };
}
