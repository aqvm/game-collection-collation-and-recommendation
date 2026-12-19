using System.Text.RegularExpressions;

namespace GameLibrary.Domain;

/// <summary>Whether a piece of DLC changes what there is to play.</summary>
public enum DlcKind { Gameplay, Unsure, Cosmetic }

/// <summary>Whether a piece of DLC can be counted toward what completing a game would cost.</summary>
public enum DlcStanding
{
    /// <summary>Sold on its own at a price.</summary>
    Priced,
    Free,
    Unreleased,

    /// <summary>The store offers no way to buy it now.</summary>
    NotSold,

    /// <summary>A pass or bundle that may hold others on the same list, so adding it could count them twice.</summary>
    Pass,
}

/// <summary>One piece of DLC as the store described it.</summary>
/// <param name="PriceCents">The full price before any sale, in US cents.</param>
/// <param name="IsListedExpansion">Whether IGDB, a public game database, lists it as an expansion.</param>
/// <param name="SeenInstalled">Whether the platform's own files on this computer show it, which proves it is owned.</param>
public sealed record DlcItem(string Id, string Name, string Blurb, bool IsSoundtrack, int? PriceCents, DateTimeOffset? ReleasedAt, bool IsFree, bool SeenInstalled = false, bool IsListedExpansion = false);

/// <summary>What the person has said about one piece of DLC. Null means they have not said.</summary>
public sealed record DlcChoice(string Id, bool? Owned, DlcKind? Kind);

/// <summary>Everything the store listed for one game, and when it was asked.</summary>
public sealed record DlcListing(string AppId, DateTimeOffset CheckedAt, IReadOnlyList<DlcItem> Items);

/// <summary>One piece of DLC with everything decided about it.</summary>
/// <param name="Owned">True or false when known; null while nobody has said and nothing proves it.</param>
public sealed record DlcLine(DlcItem Item, DlcKind Kind, string Reason, bool IsYourKind, bool? Owned, DlcStanding Standing)
{
    public bool IsMissingGameplay => Kind == DlcKind.Gameplay && Owned == false && Standing == DlcStanding.Priced;
}

/// <summary>A game's DLC: what is missing that changes the play, and what it would cost at full price.</summary>
public sealed record DlcReport(string AppId, DateTimeOffset CheckedAt, IReadOnlyList<DlcLine> Lines)
{
    public int MissingGameplay => Lines.Count(line => line.IsMissingGameplay);

    public int MissingCents => Lines.Where(line => line.IsMissingGameplay).Sum(line => line.Item.PriceCents ?? 0);

    /// <summary>Items nobody has ticked or refused yet, leaving out what could not be bought anyway.</summary>
    public int Unanswered => Lines.Count(line => line.Owned is null && line.Standing is DlcStanding.Priced or DlcStanding.Pass && line.Kind != DlcKind.Cosmetic);
}

/// <summary>
/// Judges DLC from its name and the store's own words, and says why. It guesses only when the words are plain:
/// anything else is <see cref="DlcKind.Unsure"/>, which is never counted, and the person's correction always wins.
/// </summary>
public static partial class DlcPolicy
{
    [GeneratedRegex(@"\b(soundtrack|ost|art ?book|wallpapers?|portraits?|skins?|cosmetics?|costumes?|outfits?|supporter pack|avatar|emotes?|stuff)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CosmeticName();

    [GeneratedRegex(@"\b(expansion|story pack|campaign|chapter|episode)\b", RegexOptions.IgnoreCase)]
    private static partial Regex GameplayName();

    [GeneratedRegex(@"\b(expansion|new (story|campaign|missions?|quests?|chapter|scenarios?|civilizations?|factions?|dungeons?))\b", RegexOptions.IgnoreCase)]
    private static partial Regex GameplayBlurb();

    [GeneratedRegex(@"\b(season pass|expansion pass|leader pass|frontier pass|season \d+|bundle|subscription)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PassName();

    public static (DlcKind Kind, string Reason) Classify(DlcItem item)
    {
        if (item.IsSoundtrack) return (DlcKind.Cosmetic, "The store sells it as music");
        if (CosmeticName().Match(item.Name) is { Success: true } looks) return (DlcKind.Cosmetic, $"Named “{looks.Value}”");
        if (item.IsListedExpansion) return (DlcKind.Gameplay, "IGDB lists it as an expansion");
        if (GameplayName().Match(item.Name) is { Success: true } named) return (DlcKind.Gameplay, $"Named “{named.Value}”");
        if (GameplayBlurb().Match(item.Blurb) is { Success: true } said) return (DlcKind.Gameplay, $"Its description says “{said.Value}”");
        return (DlcKind.Unsure, "Neither its name nor its description says");
    }

    public static DlcStanding Standing(DlcItem item, DateTimeOffset now)
    {
        if (item.ReleasedAt > now) return DlcStanding.Unreleased;
        if (item.IsFree) return DlcStanding.Free;
        if (item.PriceCents is not > 0) return DlcStanding.NotSold;
        return PassName().IsMatch(item.Name) ? DlcStanding.Pass : DlcStanding.Priced;
    }

    public static DlcReport Report(DlcListing listing, IReadOnlyDictionary<string, DlcChoice> choices, DateTimeOffset now) => new(listing.AppId, listing.CheckedAt,
    [
        .. listing.Items.Select(item =>
        {
            var choice = choices.GetValueOrDefault(item.Id);
            var (kind, reason) = choice?.Kind is { } yours ? (yours, "You said so") : Classify(item);
            // The person's answer wins; failing that, files on this computer prove ownership and prove nothing else.
            var owned = choice?.Owned ?? (item.SeenInstalled ? true : null);
            return new DlcLine(item, kind, reason, choice?.Kind is not null, owned, Standing(item, now));
        })
        .OrderBy(line => line.Kind)
        .ThenBy(line => line.Item.ReleasedAt)
        .ThenBy(line => line.Item.Name, StringComparer.OrdinalIgnoreCase),
    ]);
}
