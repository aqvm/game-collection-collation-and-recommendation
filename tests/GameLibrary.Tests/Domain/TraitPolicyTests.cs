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
        Assert.Equal(1, forgotten.Value);
        Assert.Equal(1, recent.Confidence);
        Assert.StartsWith("In your library a year, never played", untouched.Reasons.Single().Description, StringComparison.Ordinal);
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
}
