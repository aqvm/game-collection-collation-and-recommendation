namespace GameLibrary.Domain.Policies;

/// <summary>Where a value falls among the person's own games.</summary>
/// <param name="Position">From 0 (the lowest in the library) to 1 (the highest); half for a game in the middle.</param>
/// <param name="ShareBelow">The share of games strictly lower on the scale.</param>
/// <param name="ShareAbove">The share of games strictly higher on the scale.</param>
public readonly record struct Standing(double Position, double ShareBelow, double ShareAbove);

/// <summary>
/// Compares values with the rest of the library. Raw values bunch together (most games are neither wholly
/// familiar nor wholly novel), so a slider aimed at raw values would hardly change the answer. Aimed at
/// standings, each end of a slider means "the most like this of the games you own".
/// </summary>
public sealed class TraitStandings
{
    /// <summary>With few games a ranking says little, so it is blended with the raw value; at this many, half and half.</summary>
    private const double SmallLibrary = 5;

    private readonly Dictionary<Trait, double[]> _values;

    private TraitStandings(Dictionary<Trait, double[]> values) => _values = values;

    /// <summary>Guesses are left out: a pile of unknown games in the middle would distort everyone else's standing.</summary>
    public static TraitStandings Of(IEnumerable<IReadOnlyList<TraitAssessment>> library)
        => new(library
            .SelectMany(traits => traits)
            .Where(assessment => !assessment.IsLowConfidence)
            .GroupBy(assessment => assessment.Trait)
            .ToDictionary(group => group.Key, group => group.Select(assessment => assessment.Effective).Order().ToArray()));

    public Standing Find(Trait trait, double value)
    {
        if (!_values.TryGetValue(trait, out var values))
            return new Standing(value, 0, 0);
        double below = values.Count(other => other < value);
        double above = values.Count(other => other > value);
        var count = values.Length;
        var rank = (below + (count - below - above) / 2) / count;
        var trust = count / (count + SmallLibrary);
        return new Standing(trust * rank + (1 - trust) * value, below / count, above / count);
    }
}
