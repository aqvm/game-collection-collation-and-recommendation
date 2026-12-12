using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Application.Tags;

/// <summary>The five things a person can say a tag means on a scale. Finer steps would ask for precision nobody has.</summary>
public enum TagLean { StronglyLow, LeansLow, Nothing, LeansHigh, StronglyHigh }

/// <summary>What a tag means on one scale now, and whether the person said so.</summary>
public sealed record TagScale(Trait Trait, double? Pull, bool IsPersonal)
{
    public TagLean Lean => TagLeans.Of(Pull);
}

/// <summary>One tag as it matters to this library.</summary>
/// <param name="Influence">How much the tag moves this library's games altogether; zero when it says nothing.</param>
/// <param name="Examples">A few games that carry it most strongly.</param>
public sealed record TagSummary(string Name, int Games, double Influence, IReadOnlyList<TagScale> Scales, IReadOnlyList<GameId> Examples)
{
    public bool SaysNothing => Scales.All(scale => scale.Pull is null);

    public bool IsPersonal => Scales.Any(scale => scale.IsPersonal);
}

/// <summary>One game that a change to a tag would move along one scale.</summary>
public sealed record TagMove(GameId Game, string Title, Trait Trait, double From, double To)
{
    public bool ChangesSide => Math.Sign(From - 0.5) != Math.Sign(To - 0.5);
}

/// <summary>What saving a change to a tag would do, worked out before anything is saved.</summary>
/// <param name="Moves">Games that would move: those changing sides first, then those moving furthest.</param>
/// <param name="HeldByCorrection">Games that stay put because the person corrected them one by one.</param>
public sealed record TagPreview(IReadOnlyList<TagMove> Moves, int HeldByCorrection)
{
    public static TagPreview Nothing { get; } = new([], 0);

    public int Games => Moves.Select(move => move.Game).Distinct().Count();

    public int ChangingSides => Moves.Where(move => move.ChangesSide).Select(move => move.Game).Distinct().Count();
}

/// <summary>A tag that the person's corrections to single games keep contradicting. Only ever offered, never applied.</summary>
public sealed record TagSuggestion(string Tag, Trait Trait, TagLean Lean, int Corrections);

public static class TagLeans
{
    public static TagLean Of(double? pull) => pull switch
    {
        null => TagLean.Nothing,
        <= 0.2 => TagLean.StronglyLow,
        < 0.5 => TagLean.LeansLow,
        >= 0.8 => TagLean.StronglyHigh,
        > 0.5 => TagLean.LeansHigh,
        _ => TagLean.Nothing,
    };

    public static double? Pull(this TagLean lean) => lean switch
    {
        TagLean.StronglyLow => 0.1,
        TagLean.LeansLow => 0.3,
        TagLean.LeansHigh => 0.7,
        TagLean.StronglyHigh => 0.9,
        _ => null,
    };
}

/// <summary>
/// What tags mean to this person: which tags shape the library, what changing one would do, and the change itself.
/// A correction to one game beats a personal meaning, and a personal meaning beats the app's default.
/// </summary>
public sealed class TagMeaningService(ITagMeaningStore store, LibraryState library, TimeProvider time)
{
    private const int ExamplesShown = 4;

    /// <summary>Corrections that must contradict a tag before changing the tag is suggested.</summary>
    private const int CorrectionsBeforeSuggesting = 3;

    /// <summary>Moves smaller than this would not be noticed on a scale.</summary>
    private const double SmallestMove = 0.01;

    /// <summary>Every tag in the active library, the most influential first and silent tags by how common they are.</summary>
    public static IReadOnlyList<TagSummary> Overview(LibraryView view)
    {
        var carriers = new Dictionary<string, List<(LibraryEntry Entry, double Strength)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in view.Active)
        {
            foreach (var tag in TraitPolicy.TagsOf(entry.Evidence))
            {
                if (!carriers.TryGetValue(tag.Name, out var games))
                    carriers[tag.Name] = games = [];
                games.Add((entry, tag.Strength));
            }
        }

        return
        [
            .. carriers.Select(item =>
                {
                    IReadOnlyList<TagScale> scales = Scales(item.Key, view.Meanings);
                    var pull = scales.Sum(scale => scale.Pull is { } set ? Math.Abs(set - 0.5) * 2 : 0);
                    return new TagSummary(
                        item.Key,
                        item.Value.Count,
                        pull * TraitPolicy.Importance(item.Key) * item.Value.Sum(game => game.Strength),
                        scales,
                        [.. item.Value.OrderByDescending(game => game.Strength).ThenByDescending(game => game.Entry.PlaytimeMinutes).ThenBy(game => game.Entry.Title, StringComparer.CurrentCultureIgnoreCase).Take(ExamplesShown).Select(game => game.Entry.Id)]);
                })
                .OrderByDescending(tag => tag.Influence)
                .ThenByDescending(tag => tag.Games)
                .ThenBy(tag => tag.Name, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    /// <summary>What each scale would hold if the person chose <paramref name="lean"/>. Agreeing with the default is not a personal meaning.</summary>
    public static PersonalMeaning? Choose(string tag, Trait trait, TagLean lean)
        => TagLeans.Of(TraitPolicy.DefaultMeaning(tag, trait)) == lean ? null : new PersonalMeaning(lean.Pull());

    /// <summary>Works out which games a change would move, without saving it.</summary>
    public static TagPreview Preview(LibraryView view, string tag, IReadOnlyDictionary<Trait, PersonalMeaning?> changes)
    {
        var after = view.Meanings.With(tag, changes);
        var moves = new List<TagMove>();
        var held = 0;
        foreach (var entry in view.Active.Where(entry => Carries(entry, tag)))
        {
            var isHeld = false;
            foreach (var trait in changes.Keys)
            {
                var current = entry.Trait(trait);
                var to = TraitPolicy.FromTags(trait, entry.Evidence, after).Value;
                if (Math.Abs(to - current.Value) < SmallestMove)
                    continue;
                if (current.IsOverridden)
                    isHeld = true;
                else
                    moves.Add(new TagMove(entry.Id, entry.Title, trait, current.Value, to));
            }
            if (isHeld)
                held++;
        }
        return new TagPreview(
            [.. moves.OrderByDescending(move => move.ChangesSide).ThenByDescending(move => Math.Abs(move.To - move.From)).ThenBy(move => move.Title, StringComparer.CurrentCultureIgnoreCase)],
            held);
    }

    /// <summary>Tags that several corrections to single games agree are wrong, most contradicted first.</summary>
    public static IReadOnlyList<TagSuggestion> Suggestions(LibraryView view)
    {
        var said = new Dictionary<(string Tag, Trait Trait), List<double>>();
        foreach (var entry in view.Active.Where(entry => entry.Traits.Any(trait => trait.IsOverridden)))
        {
            foreach (var tag in TraitPolicy.TagsOf(entry.Evidence))
            {
                foreach (var trait in TraitPolicy.FromTagMeanings)
                {
                    if (entry.Trait(trait).Override is not { } value || TraitPolicy.Meaning(tag.Name, trait, view.Meanings) is null)
                        continue;
                    if (!said.TryGetValue((tag.Name, trait), out var values))
                        said[(tag.Name, trait)] = values = [];
                    values.Add(value);
                }
            }
        }

        var suggestions = new List<TagSuggestion>();
        foreach (var ((tag, trait), values) in said)
        {
            var side = Math.Sign(TraitPolicy.Meaning(tag, trait, view.Meanings)!.Value - 0.5);
            var against = values.Count(value => (value - 0.5) * side < -0.05);
            var agreeing = values.Count(value => (value - 0.5) * side > 0.05);
            if (against < CorrectionsBeforeSuggesting || against <= agreeing * 2)
                continue;
            var average = values.Average();
            var lean = Math.Abs(average - 0.5) < 0.1 || Math.Sign(average - 0.5) == side ? TagLean.Nothing : TagLeans.Of(average);
            suggestions.Add(new TagSuggestion(tag, trait, lean, against));
        }
        return [.. suggestions.OrderByDescending(suggestion => suggestion.Corrections).ThenBy(suggestion => suggestion.Tag, StringComparer.Ordinal).ThenBy(suggestion => suggestion.Trait)];
    }

    /// <summary>
    /// Saves what a tag means on the given scales; a null meaning returns that scale to the default. Every game that
    /// carries the tag follows at once, and undoing restores whatever the person had said before.
    /// </summary>
    public async Task<Change> SetAsync(string tag, IReadOnlyDictionary<Trait, PersonalMeaning?> changes, CancellationToken cancellationToken = default)
    {
        var view = library.Current;
        var previous = changes.Keys.ToDictionary(trait => trait, trait => view.Meanings.Find(tag, trait));
        var moved = Preview(view, tag, changes).Games;
        await SaveAsync(changes, cancellationToken).ConfigureAwait(false);
        var games = moved switch
        {
            0 => "No games moved.",
            1 => "1 game moved.",
            _ => $"{moved:N0} games moved.",
        };
        var isDefault = TraitPolicy.FromTagMeanings.All(trait => library.Current.Meanings.Find(tag, trait) is null);
        return new Change(isDefault ? $"{tag} is back to the app's meaning. {games}" : $"{tag} now means what you said. {games}", token => SaveAsync(previous, token));

        async Task SaveAsync(IReadOnlyDictionary<Trait, PersonalMeaning?> to, CancellationToken token)
        {
            await store.SetTagMeaningsAsync(tag, to, time.GetUtcNow(), token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        }
    }

    private static TagScale[] Scales(string tag, TagMeanings meanings)
        => [.. TraitPolicy.FromTagMeanings.Select(trait => new TagScale(trait, TraitPolicy.Meaning(tag, trait, meanings), meanings.Find(tag, trait) is not null))];

    private static bool Carries(LibraryEntry entry, string tag)
        => TraitPolicy.TagsOf(entry.Evidence).Any(carried => string.Equals(carried.Name, tag, StringComparison.OrdinalIgnoreCase));
}
