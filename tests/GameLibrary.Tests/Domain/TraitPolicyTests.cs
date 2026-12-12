using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Tests.Domain;

public sealed class TraitPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static TraitFacts Facts(int minutes = 0, DateTimeOffset? played = null, params GameEvidence[] evidence)
    {
        var id = GameId.New();
        var game = new Game(id, "Game", new Lifecycle(LifecycleState.Unknown, Provenance.Default, Now), false, Now.AddYears(-1));
        var copy = new PlatformCopy(new CopyKey("Steam", "1"), id, "Game", OwnershipNature.Owned, CopyOrigin.Observed, minutes, "Test", Now, played);
        return new TraitFacts(game, [copy], evidence);
    }

    private static GameEvidence Tags(EvidenceSource source, params (string Name, double Strength)[] tags)
        => new(GameId.New(), source, Now, [.. tags.Select(tag => new WeightedTag(tag.Name, tag.Strength))]);

    private static TraitAssessment Assess(Trait trait, TraitFacts facts, TasteProfile? taste = null)
        => TraitPolicy.Assess(facts, taste ?? TasteProfile.Empty, Now).Single(assessment => assessment.Trait == trait);

    [Fact]
    public void Every_scale_is_assessed_and_versioned()
    {
        var assessments = TraitPolicy.Assess(Facts(), TasteProfile.Empty, Now);
        Assert.Equal(TraitPolicy.All, assessments.Select(assessment => assessment.Trait));
        Assert.All(assessments, assessment => Assert.Equal(TraitPolicy.Version, assessment.PolicyVersion));
    }

    [Fact]
    public void Without_evidence_a_scale_is_neutral_and_flagged_as_a_guess()
    {
        var thinking = Assess(Trait.Thinking, Facts());
        Assert.Equal(0.5, thinking.Value);
        Assert.Equal(0, thinking.Confidence);
        Assert.True(thinking.IsLowConfidence);
        Assert.Empty(thinking.Reasons);
    }

    [Fact]
    public void Player_tags_place_a_cozy_game_and_a_soulslike_at_opposite_ends()
    {
        var cozy = Facts(evidence: Tags(EvidenceSource.SteamTags, ("Cozy", 1), ("Farming Sim", 0.9), ("Relaxing", 0.8)));
        var brutal = Facts(evidence: Tags(EvidenceSource.SteamTags, ("Souls-like", 1), ("Difficult", 0.9), ("Action", 0.7)));

        Assert.True(Assess(Trait.Intensity, cozy).Value < 0.15);
        Assert.True(Assess(Trait.Intensity, brutal).Value > 0.8);
        Assert.True(Assess(Trait.Thinking, cozy).Value > 0.8, "Cozy games lean toward vibing.");
        Assert.False(Assess(Trait.Intensity, brutal).IsLowConfidence);
    }

    [Fact]
    public void Every_value_is_explained_by_the_tags_that_moved_it()
    {
        var intensity = Assess(Trait.Intensity, Facts(evidence: Tags(EvidenceSource.SteamTags, ("Horror", 1), ("Puzzle", 0.4), ("Indie", 0.9))));
        Assert.Equal(["Tagged Horror", "Tagged Puzzle"], intensity.Reasons.Select(reason => reason.Description));
        var weighted = intensity.Reasons.Sum(reason => reason.Pull * reason.Weight) / intensity.Reasons.Sum(reason => reason.Weight);
        Assert.Equal(weighted, intensity.Value, 6);
    }

    [Fact]
    public void Broad_store_genres_count_for_less_than_player_tags()
    {
        var store = Assess(Trait.Session, Facts(evidence: Tags(EvidenceSource.SteamStore, ("RPG", 1))));
        var players = Assess(Trait.Session, Facts(evidence: Tags(EvidenceSource.SteamTags, ("RPG", 1))));
        Assert.Equal(store.Value, players.Value);
        Assert.True(store.Confidence < players.Confidence);
    }

    [Fact]
    public void Other_sources_genre_names_are_understood()
    {
        var session = Assess(Trait.Session, Facts(evidence: Tags(EvidenceSource.Igdb, ("Role-playing (RPG)", 1))));
        Assert.Equal("Tagged RPG", Assert.Single(session.Reasons).Description);
        Assert.Equal(EvidenceSource.Igdb, session.Reasons[0].Source);
    }

    [Fact]
    public void A_measured_completion_time_outweighs_tags()
    {
        var shortRpg = Facts(evidence:
        [
            Tags(EvidenceSource.SteamTags, ("RPG", 1), ("Open World", 0.8)),
            new GameEvidence(GameId.New(), EvidenceSource.Igdb, Now, [], new TimeToBeat(4, 9, 250)),
        ]);
        var commitment = Assess(Trait.Commitment, shortRpg);

        Assert.True(commitment.Value < 0.45, $"Four hours to finish should read as short, not {commitment.Value:F2}.");
        Assert.Equal("About 4 h to finish", commitment.Reasons[0].Description);
    }

    [Fact]
    public void Neglect_comes_from_the_library_with_full_confidence()
    {
        var recent = Assess(Trait.Neglect, Facts(120, Now.AddDays(-2)));
        var forgotten = Assess(Trait.Neglect, Facts(120, Now.AddYears(-3)));
        var untouched = Assess(Trait.Neglect, Facts());

        Assert.True(recent.Value < 0.2);
        Assert.InRange(forgotten.Value, 0.75, 0.9);
        Assert.Equal(1, recent.Confidence);
        Assert.StartsWith("In your library a year, never played", untouched.Reasons.Single().Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Games_neglected_for_years_are_still_told_apart()
    {
        var values = new[] { 2, 4, 8, 12 }.Select(years => Assess(Trait.Neglect, Facts(120, Now.AddYears(-years))).Value).ToArray();
        Assert.Equal(values.Order(), values);
        Assert.Equal(4, values.Distinct().Count());
    }

    [Fact]
    public void A_game_already_owned_at_the_first_import_has_an_unknown_age_until_it_is_played()
    {
        var untouched = Assess(Trait.Neglect, Facts() with { ArrivedWithFirstImport = true });
        Assert.True(untouched.IsLowConfidence);
        Assert.Equal("In your library at least a year, never played", untouched.Reasons.Single().Description);

        var played = Assess(Trait.Neglect, Facts(120, Now.AddDays(-40)) with { ArrivedWithFirstImport = true });
        Assert.Equal(1, played.Confidence);
    }

    [Fact]
    public void Novelty_compares_a_game_with_what_this_person_plays()
    {
        var played = Facts(3000, Now.AddDays(-5), Tags(EvidenceSource.SteamTags, ("Roguelike", 1), ("Deckbuilding", 0.9)));
        var taste = TraitPolicy.Taste([played]);

        var familiar = Assess(Trait.Novelty, Facts(evidence: Tags(EvidenceSource.SteamTags, ("Roguelike", 1), ("Deckbuilding", 1))), taste);
        var novel = Assess(Trait.Novelty, Facts(evidence: Tags(EvidenceSource.SteamTags, ("Farming Sim", 1), ("Cozy", 1))), taste);

        Assert.True(familiar.Value < 0.2);
        Assert.True(novel.Value > 0.9);
        Assert.Contains(familiar.Reasons, reason => reason.Description == "Roguelike, which you play often");
    }

    [Fact]
    public void Without_play_history_novelty_is_not_guessed()
    {
        var novelty = Assess(Trait.Novelty, Facts(evidence: Tags(EvidenceSource.SteamTags, ("Puzzle", 1))));
        Assert.Equal(0, novelty.Confidence);
    }

    [Fact]
    public void A_persons_correction_wins_and_is_never_flagged_as_a_guess()
    {
        var corrected = TraitAssessment.Provisional(Trait.Intensity, TraitPolicy.Version) with { Override = 0.9 };
        Assert.Equal(0.9, corrected.Effective);
        Assert.False(corrected.IsLowConfidence);
    }

    [Theory]
    [InlineData("Difficult")]
    [InlineData("Souls-like")]
    [InlineData("Competitive")]
    [InlineData("Roguelike")]
    public void How_demanding_a_game_is_says_nothing_about_thinking(string tag)
        => Assert.Empty(Assess(Trait.Thinking, Facts(evidence: Tags(EvidenceSource.SteamTags, (tag, 1)))).Reasons);

    // Calibration: real Steam player tags (and some Wikidata genres) for well-known games, recorded 2026-12-12.
    // If a change to the tables moves any of these to the wrong side of a scale, the change is wrong. Only the person
    // can redefine a side: their review of what tags mean moved Dark Souls III from thinking to vibing in version 3.
    private static TraitFacts Golden(string title) => title switch
    {
        "Portal 2" => Facts(evidence:
        [
            Tags(EvidenceSource.SteamTags, ("Singleplayer", 1), ("Platformer", 0.972), ("Puzzle", 0.97), ("First-Person", 0.927), ("Dark Humor", 0.922), ("Story Rich", 0.919), ("Puzzle Platformer", 0.909), ("Funny", 0.896), ("Female Protagonist", 0.891), ("3D Platformer", 0.879), ("Co-op", 0.859), ("Action-Adventure", 0.854), ("Action", 0.848), ("FPS", 0.846), ("Physics", 0.667), ("Sci-fi", 0.649), ("Level Editor", 0.639), ("Science", 0.632), ("Comedy", 0.631), ("Atmospheric", 0.626)),
            Tags(EvidenceSource.Wikidata, ("Puzzle video game", 1), ("First-person shooter", 1), ("Science fiction video game", 1), ("Post-apocalyptic video game", 1)),
        ]),
        "Stardew Valley" => Facts(evidence:
        [
            Tags(EvidenceSource.SteamTags, ("Farming Sim", 1), ("Pixel Graphics", 0.919), ("Multiplayer", 0.907), ("Life Sim", 0.894), ("Relaxing", 0.796), ("RPG", 0.796), ("Simulation", 0.645), ("Agriculture", 0.637), ("Crafting", 0.548), ("Sandbox", 0.548), ("Indie", 0.547), ("Building", 0.449), ("Open World", 0.427), ("Casual", 0.424), ("Singleplayer", 0.414), ("Dating Sim", 0.369), ("2D", 0.369), ("Cute", 0.349), ("Great Soundtrack", 0.308), ("Fishing", 0.281)),
            Tags(EvidenceSource.Wikidata, ("Farm life sim", 1)),
        ]),
        "Hero Siege" => Facts(evidence: Tags(EvidenceSource.SteamTags, ("Action RPG", 1), ("Pixel Graphics", 0.969), ("Hack and Slash", 0.955), ("Action Roguelike", 0.937), ("RPG", 0.913), ("Multiplayer", 0.715), ("Co-op", 0.661), ("Roguelike", 0.631), ("Action", 0.618), ("Top-Down", 0.618), ("Indie", 0.616), ("Adventure", 0.612), ("2D", 0.608), ("Local Co-Op", 0.605), ("Bullet Hell", 0.587), ("Roguelite", 0.581), ("Fantasy", 0.252), ("Loot", 0.243), ("Difficult", 0.232), ("Singleplayer", 0.229))),
        "Slay the Spire" => Facts(evidence: Tags(EvidenceSource.SteamTags, ("Roguelike Deckbuilder", 1), ("Card Game", 0.911), ("Card Battler", 0.878), ("Roguelike", 0.836), ("Deckbuilding", 0.657), ("Turn-Based", 0.601), ("Strategy", 0.475), ("Singleplayer", 0.413), ("Roguelite", 0.386), ("Replay Value", 0.328), ("Indie", 0.312), ("Difficult", 0.217), ("Dungeon Crawler", 0.197), ("Mouse Only", 0.164), ("RPG", 0.149), ("2D", 0.099), ("Fantasy", 0.089), ("Procedural Generation", 0.087), ("Great Soundtrack", 0.083), ("Casual", 0.058))),
        "Dark Souls III" => Facts(evidence:
        [
            Tags(EvidenceSource.SteamTags, ("Souls-like", 1), ("Dark Fantasy", 0.814), ("Difficult", 0.719), ("RPG", 0.614), ("Atmospheric", 0.545), ("Lore-Rich", 0.466), ("Third Person", 0.439), ("Exploration", 0.392), ("Story Rich", 0.389), ("Action RPG", 0.369), ("Co-op", 0.359), ("Great Soundtrack", 0.353), ("Adventure", 0.342), ("Action", 0.34), ("Multiplayer", 0.332), ("PvP", 0.322), ("Open World", 0.319), ("Singleplayer", 0.253), ("Character Customization", 0.203), ("Replay Value", 0.201)),
            Tags(EvidenceSource.Wikidata, ("Action role-playing game", 1), ("Soulslike", 1), ("Dark fantasy video game", 1)),
        ]),
        _ => throw new ArgumentOutOfRangeException(nameof(title), title, "No calibration tags are recorded for that game."),
    };

    [Theory]
    [InlineData("Portal 2", Trait.Thinking, 0.0, 0.45)]
    [InlineData("Stardew Valley", Trait.Thinking, 0.7, 1.0)]
    [InlineData("Dark Souls III", Trait.Thinking, 0.6, 0.9)]
    [InlineData("Hero Siege", Trait.Thinking, 0.7, 1.0)]
    [InlineData("Slay the Spire", Trait.Thinking, 0.0, 0.3)]
    [InlineData("Hero Siege", Trait.Intensity, 0.65, 1.0)]
    [InlineData("Stardew Valley", Trait.Intensity, 0.0, 0.25)]
    [InlineData("Dark Souls III", Trait.Intensity, 0.8, 1.0)]
    [InlineData("Portal 2", Trait.Session, 0.0, 0.5)]
    [InlineData("Stardew Valley", Trait.Session, 0.6, 1.0)]
    public void Calibration_games_land_on_the_right_side_of_each_scale(string title, Trait trait, double low, double high)
    {
        var assessment = Assess(trait, Golden(title));
        Assert.InRange(assessment.Value, low, high);
        Assert.False(assessment.IsLowConfidence, $"{title} has plenty of evidence for {trait}.");
    }
}
