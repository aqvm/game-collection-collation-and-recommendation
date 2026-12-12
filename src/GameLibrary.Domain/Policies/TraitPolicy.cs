using System.Collections.Frozen;

namespace GameLibrary.Domain.Policies;

/// <summary>What this person's play says about their taste: how much each tag weighs across the games they played.</summary>
public sealed record TasteProfile(IReadOnlyDictionary<string, double> TagWeights)
{
    public static TasteProfile Empty { get; } = new(new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase));

    public bool IsEmpty => TagWeights.Count == 0;
}

/// <summary>Everything the trait policy may consider about one game.</summary>
/// <param name="ArrivedWithFirstImport">
/// True when the game was already owned when its platform was first imported, so the date it was added says
/// only that it has been owned at least that long.
/// </param>
public sealed record TraitFacts(Game Game, IReadOnlyList<PlatformCopy> Copies, IReadOnlyList<GameEvidence> Evidence, bool ArrivedWithFirstImport = false);

/// <summary>
/// Places a game on the six recommendation scales from named evidence. Every value is a weighted average of
/// pulls from specific tags or facts, so it can always be explained, and its confidence grows with how much
/// evidence agrees. Nothing here is learned or opaque: the tables below are the whole policy.
/// </summary>
public static class TraitPolicy
{
    /// <summary>Recorded with every assessment so a changed table is never mistaken for changed evidence.</summary>
    public const int Version = 2;

    /// <summary>Evidence weight at which confidence reaches about two thirds.</summary>
    private const double ConfidenceScale = 1.0;

    private const int ReasonsShown = 4;

    /// <summary>Neglect keeps growing to here. A shorter span would make most of an old library tie at the top.</summary>
    private static readonly double LongestNeglectDays = 15 * 365.25;

    /// <summary>How sure the app is about neglect when all it knows is the least time a game can have been owned.</summary>
    private const double UnknownAcquisitionConfidence = 0.25;

    public static IReadOnlyList<Trait> All { get; } = Enum.GetValues<Trait>();

    public static IReadOnlyList<TraitAssessment> Assess(TraitFacts facts, TasteProfile taste, DateTimeOffset now)
    {
        var tags = TagsOf(facts.Evidence);
        return
        [
            Novelty(tags, taste),
            FromTags(Trait.Thinking, tags, Tables.Thinking),
            FromTags(Trait.Session, tags, Tables.Session),
            FromTags(Trait.Intensity, tags, Tables.Intensity),
            Commitment(tags, facts.Evidence),
            Neglect(facts, now),
        ];
    }

    /// <summary>
    /// Builds the taste profile from the games a person has actually played, weighting each game's tags by the
    /// logarithm of its playtime so one very long game does not define their whole taste.
    /// </summary>
    public static TasteProfile Taste(IEnumerable<TraitFacts> library)
    {
        var weights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var facts in library.Where(facts => !facts.Game.IsExcluded))
        {
            var minutes = facts.Copies.Count == 0 ? 0 : facts.Copies.Max(copy => copy.PlaytimeMinutes);
            if (minutes < 60)
                continue;
            var played = Math.Log(1 + minutes / 60.0);
            foreach (var tag in TagsOf(facts.Evidence))
                weights[tag.Name] = weights.GetValueOrDefault(tag.Name) + played * tag.Strength;
        }
        return weights.Count == 0 ? TasteProfile.Empty : new TasteProfile(weights);
    }

    /// <summary>
    /// Collapses evidence from every source into one strength per canonical tag. Sources are trusted differently:
    /// tags voted on by many players say more about how a game feels than a broad store genre.
    /// </summary>
    public static IReadOnlyList<SourcedTag> TagsOf(IEnumerable<GameEvidence> evidence)
    {
        var tags = new Dictionary<string, SourcedTag>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in evidence)
        {
            var trust = Trust(item.Source);
            foreach (var tag in item.Tags)
            {
                var name = Tables.Canonical(tag.Name);
                var strength = Math.Clamp(tag.Strength, 0, 1) * trust;
                if (!tags.TryGetValue(name, out var existing) || existing.Strength < strength)
                    tags[name] = new SourcedTag(name, strength, item.Source);
            }
        }
        return [.. tags.Values.OrderByDescending(tag => tag.Strength).ThenBy(tag => tag.Name, StringComparer.Ordinal)];
    }

    private static double Trust(EvidenceSource source) => source switch
    {
        EvidenceSource.SteamTags => 1.0,
        EvidenceSource.Igdb => 0.8,
        EvidenceSource.SteamStore => 0.6,
        EvidenceSource.Wikidata => 0.5,
        _ => 0.5,
    };

    private static TraitAssessment FromTags(Trait trait, IReadOnlyList<SourcedTag> tags, FrozenDictionary<string, double> table)
    {
        var reasons = tags
            .Where(tag => table.ContainsKey(tag.Name))
            .Select(tag => new TraitReason($"Tagged {tag.Name}", tag.Source, table[tag.Name], tag.Strength * Tables.Importance(tag.Name)))
            .ToList();
        return Combine(trait, reasons);
    }

    private static TraitAssessment Commitment(IReadOnlyList<SourcedTag> tags, IReadOnlyList<GameEvidence> evidence)
    {
        var reasons = tags
            .Where(tag => Tables.Commitment.ContainsKey(tag.Name))
            .Select(tag => new TraitReason($"Tagged {tag.Name}", tag.Source, Tables.Commitment[tag.Name], tag.Strength * Tables.Importance(tag.Name) * 0.5))
            .ToList();

        // A measured completion time outweighs any tag; the more people reported it, the more it counts.
        var measured = evidence
            .Where(item => item.TimeToBeat?.MainHours is > 0)
            .OrderByDescending(item => item.TimeToBeat!.Submissions ?? 0)
            .FirstOrDefault();
        if (measured?.TimeToBeat is { MainHours: { } hours } time)
        {
            var reports = time.Submissions ?? 0;
            var weight = 1.5 + Math.Min(1.5, Math.Log(1 + reports) / 3);
            reasons.Add(new TraitReason($"About {Playtime.Format((int)Math.Round(hours * 60))} to finish", measured.Source, Logarithmic(hours, 2, 100), weight));
        }
        return Combine(Trait.Commitment, reasons);
    }

    /// <summary>
    /// Neglect is a library fact, not research. It is certain, except for a never-played game that was already
    /// owned at the first import: nobody told the app when that one was acquired, so it is only a guess.
    /// </summary>
    private static TraitAssessment Neglect(TraitFacts facts, DateTimeOffset now)
    {
        var lastPlayed = facts.Copies.Max(copy => copy.LastPlayedAt);
        var since = lastPlayed ?? facts.Game.AddedAt;
        var days = Math.Max(0, (now - since).TotalDays);
        var isFloor = lastPlayed is null && facts.ArrivedWithFirstImport;
        var description = lastPlayed is not null
            ? $"Last played {Elapsed.Ago(now - since)}"
            : $"In your library {(isFloor ? "at least " : string.Empty)}{Elapsed.Span(now - since)}, never played";
        var pull = Math.Clamp(Math.Log(1 + days) / Math.Log(1 + LongestNeglectDays), 0, 1);
        return new TraitAssessment(Trait.Neglect, pull, isFloor ? UnknownAcquisitionConfidence : 1, [new TraitReason(description, EvidenceSource.Library, pull, 1)], Version);
    }

    /// <summary>
    /// Novelty compares a game's tags with the person's taste profile. Tags they rarely play pull toward novel;
    /// tags they play a great deal pull toward familiar.
    /// </summary>
    private static TraitAssessment Novelty(IReadOnlyList<SourcedTag> tags, TasteProfile taste)
    {
        if (taste.IsEmpty || tags.Count == 0)
            return TraitAssessment.Provisional(Trait.Novelty, Version);
        var strongest = taste.TagWeights.Values.Max();
        var reasons = tags
            .Take(12)
            .Select(tag =>
            {
                var familiarity = taste.TagWeights.GetValueOrDefault(tag.Name) / strongest;
                var description = familiarity >= 0.25 ? $"{tag.Name}, which you play often" : $"{tag.Name}, which you rarely play";
                return new TraitReason(description, tag.Source, 1 - Math.Sqrt(familiarity), tag.Strength);
            })
            .ToList();
        return Combine(Trait.Novelty, reasons);
    }

    private static TraitAssessment Combine(Trait trait, List<TraitReason> reasons)
    {
        var weight = reasons.Sum(reason => reason.Weight);
        if (weight <= 0)
            return TraitAssessment.Provisional(trait, Version);
        var value = reasons.Sum(reason => reason.Pull * reason.Weight) / weight;
        var confidence = 1 - Math.Exp(-weight / ConfidenceScale);
        var shown = reasons.OrderByDescending(reason => reason.Weight).ThenBy(reason => reason.Description, StringComparer.Ordinal).Take(ReasonsShown).ToList();
        return new TraitAssessment(trait, Math.Clamp(value, 0, 1), Math.Round(confidence, 3), shown, Version);
    }

    /// <summary>Places a positive quantity on a 0–1 scale where <paramref name="low"/> is 0 and <paramref name="high"/> is 1.</summary>
    private static double Logarithmic(double value, double low, double high)
        => Math.Clamp(Math.Log(Math.Max(value, low) / low) / Math.Log(high / low), 0, 1);

    /// <summary>
    /// The policy's tables: for each tag, where it pulls a game on a scale (0 is the first pole, 1 the second).
    /// Tags absent from a table say nothing about that scale. Names are Steam's player tags; other sources' genre
    /// names are mapped onto them first.
    /// </summary>
    private static class Tables
    {
        public static readonly FrozenDictionary<string, double> Thinking = Table(
            ("Puzzle", 0.1), ("Logic", 0.05), ("Strategy", 0.15), ("Turn-Based Strategy", 0.1), ("Turn-Based Tactics", 0.1),
            ("Tactical", 0.2), ("Grand Strategy", 0.05), ("4X", 0.05), ("Deckbuilding", 0.15), ("Card Game", 0.25),
            ("Programming", 0.0), ("Automation", 0.1), ("Management", 0.2), ("Detective", 0.15), ("Investigation", 0.15),
            ("City Builder", 0.25), ("Real Time Tactics", 0.15), ("RTS", 0.15), ("Chess", 0.0), ("Immersive Sim", 0.3),
            ("Souls-like", 0.2), ("Difficult", 0.25), ("Precision Platformer", 0.25), ("Bullet Hell", 0.3), ("Competitive", 0.3),
            ("Relaxing", 0.9), ("Atmospheric", 0.8), ("Walking Simulator", 0.95), ("Casual", 0.85), ("Exploration", 0.75),
            ("Cozy", 0.95), ("Wholesome", 0.9), ("Visual Novel", 0.8), ("Idler", 1.0), ("Farming Sim", 0.85),
            ("Life Sim", 0.85), ("Beautiful", 0.75), ("Story Rich", 0.7), ("Sandbox", 0.65), ("Music", 0.8), ("Driving", 0.75));

        public static readonly FrozenDictionary<string, double> Session = Table(
            ("Arcade", 0.1), ("Score Attack", 0.1), ("Party Game", 0.15), ("Shoot 'Em Up", 0.15), ("Bullet Hell", 0.15),
            ("Fighting", 0.2), ("Rhythm", 0.2), ("Short", 0.2), ("Twin Stick Shooter", 0.2), ("Idler", 0.1),
            ("Roguelike", 0.25), ("Roguelite", 0.3), ("Card Game", 0.3), ("Puzzle", 0.3), ("Racing", 0.3), ("Sports", 0.35),
            ("Platformer", 0.4), ("Grand Strategy", 0.95), ("4X", 0.95), ("MMORPG", 0.95), ("Colony Sim", 0.9),
            ("Automation", 0.85), ("CRPG", 0.85), ("JRPG", 0.8), ("Open World", 0.8), ("City Builder", 0.8),
            ("RPG", 0.75), ("Survival", 0.75), ("Management", 0.75), ("Sandbox", 0.7), ("Simulation", 0.65), ("Story Rich", 0.6));

        public static readonly FrozenDictionary<string, double> Intensity = Table(
            ("Relaxing", 0.0), ("Cozy", 0.05), ("Idler", 0.05), ("Wholesome", 0.1), ("Farming Sim", 0.1),
            ("Walking Simulator", 0.1), ("Life Sim", 0.15), ("Casual", 0.2), ("Family Friendly", 0.2), ("Cute", 0.25),
            ("Visual Novel", 0.25), ("Puzzle", 0.3), ("Souls-like", 1.0), ("Bullet Hell", 0.95), ("Difficult", 0.9),
            ("Precision Platformer", 0.9), ("Survival Horror", 0.9), ("Horror", 0.85), ("Psychological Horror", 0.85),
            ("Fast-Paced", 0.85), ("Competitive", 0.85), ("PvP", 0.85), ("FPS", 0.8), ("Fighting", 0.8),
            ("Hack and Slash", 0.8), ("Shooter", 0.75), ("Gore", 0.75), ("Action", 0.7), ("Survival", 0.7),
            ("Roguelike", 0.7), ("Stealth", 0.65));

        public static readonly FrozenDictionary<string, double> Commitment = Table(
            ("Short", 0.1), ("Arcade", 0.2), ("Linear", 0.3), ("Visual Novel", 0.4), ("Metroidvania", 0.5),
            ("Story Rich", 0.5), ("RPG", 0.75), ("Open World", 0.8), ("JRPG", 0.85), ("CRPG", 0.85),
            ("Grand Strategy", 0.95), ("4X", 0.9), ("MMORPG", 1.0));

        /// <summary>
        /// How much a tag says about a game, whatever the scale. Core descriptors of how a game plays count for more
        /// than words about its mood or setting, so "Atmospheric" cannot outvote "Souls-like". Unlisted tags count 1.
        /// </summary>
        private static readonly FrozenDictionary<string, double> Weights = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase)
        {
            ["Puzzle"] = 1.6,
            ["Logic"] = 1.6,
            ["Souls-like"] = 1.6,
            ["Difficult"] = 1.4,
            ["Strategy"] = 1.3,
            ["Turn-Based Strategy"] = 1.4,
            ["Turn-Based Tactics"] = 1.4,
            ["Grand Strategy"] = 1.4,
            ["4X"] = 1.4,
            ["Relaxing"] = 1.4,
            ["Cozy"] = 1.4,
            ["Roguelike"] = 1.3,
            ["Roguelite"] = 1.2,
            ["Bullet Hell"] = 1.3,
            ["Atmospheric"] = 0.5,
            ["Story Rich"] = 0.5,
            ["Beautiful"] = 0.4,
            ["Exploration"] = 0.6,
            ["Sandbox"] = 0.7,
            ["Simulation"] = 0.6,
            ["Open World"] = 0.8,
            ["Action"] = 0.6,
            ["Casual"] = 0.8,
            ["FPS"] = 0.8,
            ["Shooter"] = 0.8,
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

        public static double Importance(string tag) => Weights.GetValueOrDefault(tag, 1.0);

        /// <summary>Genre names used by IGDB, Wikidata and the Steam store, mapped onto Steam player tags.</summary>
        private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Role-playing (RPG)"] = "RPG",
            ["Role-playing video game"] = "RPG",
            ["Role-Playing"] = "RPG",
            ["Turn-based strategy (TBS)"] = "Turn-Based Strategy",
            ["Real Time Strategy (RTS)"] = "RTS",
            ["Real-time strategy"] = "RTS",
            ["Platform"] = "Platformer",
            ["Platform game"] = "Platformer",
            ["Shooter game"] = "Shooter",
            ["First-person shooter"] = "FPS",
            ["Puzzle video game"] = "Puzzle",
            ["Hack and slash/Beat 'em up"] = "Hack and Slash",
            ["Card & Board Game"] = "Card Game",
            ["Simulator"] = "Simulation",
            ["Sport"] = "Sports",
            ["Open world"] = "Open World",
            ["4X (explore, expand, exploit, and exterminate)"] = "4X",
            ["Massively Multiplayer"] = "MMORPG",
            ["Survival horror"] = "Survival Horror",
            ["Roguelike video game"] = "Roguelike",
            ["Metroidvania video game"] = "Metroidvania",
            ["Visual novel"] = "Visual Novel",
            ["Walking simulator"] = "Walking Simulator",
            ["Farm life sim"] = "Farming Sim",
            ["Life simulation game"] = "Life Sim",
            ["Action game"] = "Action",
            ["Adventure game"] = "Adventure",
            ["Action role-playing game"] = "RPG",
            ["Massively multiplayer online role-playing game"] = "MMORPG",
            ["Survival game"] = "Survival",
            ["Horror game"] = "Horror",
            ["Simulation video game"] = "Simulation",
            ["Strategy video game"] = "Strategy",
            ["Turn-based strategy"] = "Turn-Based Strategy",
            ["Turn-based tactics"] = "Turn-Based Tactics",
            ["Grand strategy wargame"] = "Grand Strategy",
            ["City-building game"] = "City Builder",
            ["Colony simulation"] = "Colony Sim",
            ["Racing video game"] = "Racing",
            ["Fighting game"] = "Fighting",
            ["Rhythm game"] = "Rhythm",
            ["Stealth game"] = "Stealth",
            ["Soulslike"] = "Souls-like",
            ["Deck-building game"] = "Deckbuilding",
            ["Interactive fiction"] = "Visual Novel",
            ["Massively Multiplayer Online (MMO)"] = "MMORPG",
            ["Point-and-click"] = "Point & Click",
            ["Bird view / Isometric"] = "Isometric",
            ["Science fiction"] = "Sci-fi",
            ["Single player"] = "Singleplayer",
            ["Co-operative"] = "Co-op",
            ["Quiz/Trivia"] = "Trivia",
            ["Roguelite video game"] = "Roguelite",
        };

        public static string Canonical(string name)
        {
            var trimmed = name.Trim();
            return Aliases.TryGetValue(trimmed, out var canonical) ? canonical : trimmed;
        }

        private static FrozenDictionary<string, double> Table(params (string Tag, double Pull)[] entries)
            => entries.ToFrozenDictionary(entry => entry.Tag, entry => entry.Pull, StringComparer.OrdinalIgnoreCase);
    }
}

/// <summary>A tag after sources are combined: its strongest weighted assertion and the source that made it.</summary>
public sealed record SourcedTag(string Name, double Strength, EvidenceSource Source);
