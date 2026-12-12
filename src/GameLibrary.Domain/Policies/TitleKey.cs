using System.Globalization;
using System.Text;

namespace GameLibrary.Domain.Policies;

/// <summary>
/// A comparable form of a game title. Case, accents, punctuation, trademark marks, a leading "The",
/// and Roman numerals are normalised away; edition wording ("Definitive Edition", "GOTY", "Playtest")
/// is separated from the core title so editions of one game can be recognised as related.
/// </summary>
public sealed record TitleKey(IReadOnlyList<string> Tokens, IReadOnlyList<string> Core, IReadOnlyList<string> EditionWords)
{
    private static readonly Dictionary<string, string> RomanNumerals = new(StringComparer.Ordinal)
    {
        ["ii"] = "2",
        ["iii"] = "3",
        ["iv"] = "4",
        ["v"] = "5",
        ["vi"] = "6",
        ["vii"] = "7",
        ["viii"] = "8",
        ["ix"] = "9",
        ["x"] = "10",
        ["xi"] = "11",
        ["xii"] = "12",
        ["xiii"] = "13",
    };

    /// <summary>Words that, alone, mark an edition or build rather than a different game.</summary>
    private static readonly HashSet<string> EditionMarkers = new(StringComparer.Ordinal)
    {
        "edition", "goty", "remastered", "remaster", "definitive", "deluxe", "enhanced", "hd", "redux",
        "anniversary", "playtest", "demo", "beta", "remake", "bundle",
    };

    /// <summary>Words that mark an edition only when they qualify the word "edition".</summary>
    private static readonly HashSet<string> EditionQualifiers = new(StringComparer.Ordinal)
    {
        "complete", "ultimate", "gold", "premium", "special", "collectors", "standard", "digital",
        "legendary", "extended", "royal", "classic", "game", "of", "the", "year", "directors", "final",
    };

    private static readonly string[][] EditionPhrases =
    [
        ["game", "of", "the", "year"],
        ["directors", "cut"],
        ["final", "cut"],
    ];

    /// <summary>The whole normalised title as one comparable string.</summary>
    public string Normalized => string.Join(' ', Tokens);

    /// <summary>The normalised title without edition wording.</summary>
    public string CoreText => string.Join(' ', Core);

    public bool IsEmpty => Tokens.Count == 0;

    public IEnumerable<string> Numbers => Core.Where(token => token.All(char.IsAsciiDigit));

    public static TitleKey From(string title)
    {
        var tokens = Tokenize(title);
        var edition = new bool[tokens.Count];
        MarkPhrases(tokens, edition);
        for (var index = 0; index < tokens.Count; index++)
        {
            if (!EditionMarkers.Contains(tokens[index])) continue;
            edition[index] = true;
            if (tokens[index] != "edition") continue;
            for (var before = index - 1; before >= 0 && EditionQualifiers.Contains(tokens[before]); before--) edition[before] = true;
        }

        var core = tokens.Where((_, index) => !edition[index]).ToArray();
        var editionWords = tokens.Where((_, index) => edition[index]).ToArray();
        return new TitleKey(tokens, core, editionWords);
    }

    private static List<string> Tokenize(string title)
    {
        var decomposed = title.Normalize(NormalizationForm.FormD);
        var text = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            if (character is '\'' or '’' or '™' or '®' or '©') continue;
            if (character == '&') { text.Append(" and "); continue; }
            text.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }

        var tokens = text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        if (tokens.Count > 1 && tokens[0] == "the") tokens.RemoveAt(0);
        for (var index = 0; index < tokens.Count; index++)
        {
            if (RomanNumerals.TryGetValue(tokens[index], out var number)) tokens[index] = number;
            else if (tokens[index] == "i" && index == tokens.Count - 1 && index > 0) tokens[index] = "1";
        }

        return tokens;
    }

    private static void MarkPhrases(List<string> tokens, bool[] edition)
    {
        foreach (var phrase in EditionPhrases)
            for (var start = 0; start + phrase.Length <= tokens.Count; start++)
                if (phrase.Select((word, offset) => tokens[start + offset] == word).All(match => match))
                    for (var offset = 0; offset < phrase.Length; offset++) edition[start + offset] = true;
    }
}
