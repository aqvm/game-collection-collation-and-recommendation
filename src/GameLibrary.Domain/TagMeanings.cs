namespace GameLibrary.Domain;

/// <summary>What a person says a tag means on one scale. A null pull means the tag says nothing about it.</summary>
public readonly record struct PersonalMeaning(double? Pull);

/// <summary>A saved <see cref="PersonalMeaning"/>: which tag, which scale, and when it was decided.</summary>
public sealed record TagMeaning(string Tag, Trait Trait, double? Pull, DateTimeOffset ChangedAt);

/// <summary>
/// The person's own meanings, kept apart from the app's defaults so that an update can improve the defaults
/// without touching them. A tag and scale without an entry here keeps its default meaning.
/// </summary>
public sealed class TagMeanings
{
    private readonly Dictionary<(string Tag, Trait Trait), PersonalMeaning> _personal = [];

    public TagMeanings(IEnumerable<TagMeaning> meanings)
    {
        foreach (var meaning in meanings)
            _personal[Key(meaning.Tag, meaning.Trait)] = new PersonalMeaning(meaning.Pull);
    }

    private TagMeanings(Dictionary<(string Tag, Trait Trait), PersonalMeaning> personal) => _personal = personal;

    public static TagMeanings None { get; } = new(Enumerable.Empty<TagMeaning>());

    public PersonalMeaning? Find(string tag, Trait trait) => _personal.TryGetValue(Key(tag, trait), out var meaning) ? meaning : null;

    /// <summary>The same meanings with one tag changed. A null meaning returns that scale to the default.</summary>
    public TagMeanings With(string tag, IReadOnlyDictionary<Trait, PersonalMeaning?> changes)
    {
        var personal = new Dictionary<(string Tag, Trait Trait), PersonalMeaning>(_personal);
        foreach (var (trait, meaning) in changes)
        {
            if (meaning is { } set)
                personal[Key(tag, trait)] = set;
            else
                personal.Remove(Key(tag, trait));
        }
        return new TagMeanings(personal);
    }

    private static (string Tag, Trait Trait) Key(string tag, Trait trait) => (tag.ToUpperInvariant(), trait);
}
