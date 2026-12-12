namespace GameLibrary.Domain.Policies;

/// <summary>
/// Judges whether two titles plausibly name the same game. Matching only proposes; the person decides.
/// Sequels are never proposed: titles whose numbers differ are different games.
/// </summary>
public static class IdentityMatching
{
    private const double SimilarityThreshold = 0.8;

    public static IdentityMatch Compare(string first, string second) => Compare(TitleKey.From(first), TitleKey.From(second));

    public static IdentityMatch Compare(TitleKey first, TitleKey second)
    {
        if (first.IsEmpty || second.IsEmpty) return IdentityMatch.None;
        if (first.Normalized == second.Normalized)
            return new(MatchConfidence.High, "The titles match once case, punctuation, and numbering style are ignored.");
        if (!first.Numbers.SequenceEqual(second.Numbers)) return IdentityMatch.None;
        if (first.Core.Count > 0 && first.CoreText == second.CoreText)
            return new(MatchConfidence.Medium, $"The titles differ only by edition wording: {DescribeDifference(first, second)}.");

        var similarity = Similarity(first.Core, second.Core);
        return similarity >= SimilarityThreshold
            ? new(MatchConfidence.Low, $"The titles share {similarity:P0} of their words.")
            : IdentityMatch.None;
    }

    /// <summary>
    /// Finds plausible duplicate pairs among the given games, strongest first. Pairs the person already
    /// kept separate are omitted. Runs in near-linear time by only comparing games that share a word.
    /// </summary>
    public static IReadOnlyList<IdentityCandidate> FindCandidates(IEnumerable<Game> games, Func<GameId, GameId, bool> keptSeparate)
    {
        var keyed = games.Select(game => (game, key: TitleKey.From(game.Title))).Where(item => !item.key.IsEmpty).ToArray();
        var byWord = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var index = 0; index < keyed.Length; index++)
            foreach (var word in keyed[index].key.Core.Concat(keyed[index].key.Tokens).Distinct())
                (byWord.TryGetValue(word, out var list) ? list : byWord[word] = []).Add(index);

        var candidates = new List<IdentityCandidate>();
        var compared = new HashSet<(int, int)>();
        for (var index = 0; index < keyed.Length; index++)
        {
            // Any match shares the core title, so its rarest core word is a sufficient meeting point.
            var key = keyed[index].key;
            var rarest = (key.Core.Count > 0 ? key.Core : key.Tokens).Distinct().MinBy(word => byWord[word].Count)!;
            foreach (var other in byWord[rarest])
            {
                if (other == index || !compared.Add(index < other ? (index, other) : (other, index))) continue;
                var (first, second) = (keyed[index].game, keyed[other].game);
                if (keptSeparate(first.Id, second.Id)) continue;
                var match = Compare(keyed[index].key, keyed[other].key);
                if (match.Confidence != MatchConfidence.None)
                    candidates.Add(index < other ? new(first.Id, second.Id, match) : new(second.Id, first.Id, match));
            }
        }

        return [.. candidates.OrderByDescending(candidate => candidate.Match.Confidence)];
    }

    private static string DescribeDifference(TitleKey first, TitleKey second)
    {
        var words = first.EditionWords.Except(second.EditionWords).Concat(second.EditionWords.Except(first.EditionWords)).Distinct().ToArray();
        return words.Length == 0 ? "word order" : $"“{string.Join(' ', words)}”";
    }

    private static double Similarity(IReadOnlyList<string> first, IReadOnlyList<string> second)
    {
        if (first.Count == 0 || second.Count == 0) return 0;
        var shared = first.Intersect(second, StringComparer.Ordinal).Count();
        return 2.0 * shared / (first.Distinct().Count() + second.Distinct().Count());
    }
}
