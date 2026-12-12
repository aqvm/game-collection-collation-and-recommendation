namespace GameLibrary.Domain.Policies;

/// <summary>Rules that keep relationships between canonical games meaningful.</summary>
public static class RelationshipRules
{
    /// <summary>Returns why a proposed relationship is invalid, or null when it may be recorded.</summary>
    public static string? Validate(GameId from, GameId to, RelationshipKind kind, IEnumerable<GameRelationship> existing)
    {
        if (from == to) return "A game cannot be related to itself.";
        foreach (var relationship in existing)
        {
            if (relationship.From == from && relationship.To == to && relationship.Kind == kind) return "These games are already related this way.";
            if (relationship.From == to && relationship.To == from && relationship.Kind == kind) return "The opposite relationship is already recorded.";
        }

        return null;
    }

    /// <summary>True when another active game in the library supersedes this one.</summary>
    public static bool IsSuperseded(GameId game, IEnumerable<GameRelationship> relationships, Func<GameId, bool> isActive)
        => relationships.Any(relationship => relationship.Kind == RelationshipKind.Supersedes && relationship.To == game && isActive(relationship.From));

    /// <summary>Describes a relationship from one participant's point of view.</summary>
    public static string Describe(GameRelationship relationship, GameId viewpoint, string otherTitle)
        => (relationship.Kind, relationship.From == viewpoint) switch
        {
            (RelationshipKind.EditionOf, true) => $"An edition of {otherTitle}",
            (RelationshipKind.EditionOf, false) => $"{otherTitle} is an edition of this game",
            (RelationshipKind.RemasterOf, true) => $"A remaster of {otherTitle}",
            (RelationshipKind.RemasterOf, false) => $"Remastered as {otherTitle}",
            (RelationshipKind.Supersedes, true) => $"Supersedes {otherTitle}",
            (RelationshipKind.Supersedes, false) => $"Superseded by {otherTitle}",
            _ => throw new ArgumentOutOfRangeException(nameof(relationship)),
        };
}

/// <summary>
/// Decides what survives when two canonical games merge. The target keeps its identity and title; the
/// person's decisions on either side are never silently lost.
/// </summary>
public static class MergeRules
{
    /// <summary>The lifecycle backed by the stronger provenance wins; on a tie the target's stands.</summary>
    public static Lifecycle Lifecycle(Game source, Game target)
        => source.Lifecycle.Source > target.Lifecycle.Source ? source.Lifecycle : target.Lifecycle;

    /// <summary>A pin on either side survives; removal survives only if both sides were removed.</summary>
    public static BacklogCuration Backlog(BacklogCuration source, BacklogCuration target)
        => new(target.GameId,
            target.PinnedPosition ?? source.PinnedPosition,
            target.IsRemoved && source.IsRemoved ? target.RemovedAt : null);
}
