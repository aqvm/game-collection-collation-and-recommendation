using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Tests.Domain;

public sealed class TitleMatchingTests
{
    [Theory]
    [InlineData("The Witcher 3: Wild Hunt", "Witcher III - Wild Hunt")]
    [InlineData("Pokémon™ Snap", "pokemon snap")]
    [InlineData("Baldur's Gate", "Baldurs Gate")]
    [InlineData("Ratchet & Clank", "Ratchet and Clank")]
    public void Equivalent_titles_match_with_high_confidence(string first, string second)
        => Assert.Equal(MatchConfidence.High, IdentityMatching.Compare(first, second).Confidence);

    [Theory]
    [InlineData("Dark Souls Remastered", "Dark Souls")]
    [InlineData("Fallout 3: Game of the Year Edition", "Fallout 3")]
    [InlineData("Divinity: Original Sin 2 - Definitive Edition", "Divinity Original Sin 2")]
    [InlineData("Arc Raiders Playtest", "Arc Raiders")]
    public void Editions_of_one_game_match_with_medium_confidence(string first, string second)
    {
        var match = IdentityMatching.Compare(first, second);
        Assert.Equal(MatchConfidence.Medium, match.Confidence);
        Assert.Contains("edition wording", match.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Dark Souls II", "Dark Souls III")]
    [InlineData("Call of Duty: Black Ops", "Call of Duty: Black Ops 2")]
    [InlineData("Portal", "Portal 2")]
    [InlineData("Hades", "Hollow Knight")]
    [InlineData("", "Anything")]
    public void Sequels_and_different_games_never_match(string first, string second)
        => Assert.Equal(MatchConfidence.None, IdentityMatching.Compare(first, second).Confidence);

    [Fact]
    public void Candidate_search_finds_pairs_and_honours_kept_separate_decisions()
    {
        Game Make(string title) => new(GameId.New(), title, new Lifecycle(LifecycleState.Unknown, Provenance.Default, DateTimeOffset.UnixEpoch), false, DateTimeOffset.UnixEpoch);
        var games = new[] { Make("Hades"), Make("HADES"), Make("Dark Souls"), Make("Dark Souls Remastered"), Make("Portal"), Make("Portal 2") };

        var all = IdentityMatching.FindCandidates(games, (_, _) => false);
        Assert.Equal(2, all.Count);
        Assert.Equal(MatchConfidence.High, all[0].Match.Confidence);

        var withoutHades = IdentityMatching.FindCandidates(games, (a, b) => new[] { a, b }.Contains(games[0].Id) && new[] { a, b }.Contains(games[1].Id));
        Assert.Single(withoutHades);
    }
}

public sealed class PreferredCopyTests
{
    private static PlatformCopy Copy(string platform, int minutes, CopyOrigin origin = CopyOrigin.Observed, DateTimeOffset? missing = null)
        => new(new CopyKey(platform, platform.ToLowerInvariant()), GameId.New(), "Game", OwnershipNature.Owned, origin, minutes, "Test", DateTimeOffset.UnixEpoch, MissingSince: missing);

    [Fact]
    public void Most_played_copy_wins_and_says_so()
    {
        var chosen = PreferredCopyPolicy.Choose([Copy("Steam", 30), Copy("GOG", 600)], new Dictionary<string, int>());
        Assert.Equal("GOG", chosen!.Copy.Platform);
        Assert.Equal("Most played copy (10 h).", chosen.Reason);
    }

    [Fact]
    public void Ties_go_to_the_platform_played_most_then_to_observed_copies()
    {
        var byPlatform = PreferredCopyPolicy.Choose([Copy("Steam", 0), Copy("GOG", 0)], new Dictionary<string, int> { ["GOG"] = 5000, ["Steam"] = 10 });
        Assert.Equal("GOG", byPlatform!.Copy.Platform);

        var byOrigin = PreferredCopyPolicy.Choose([Copy("A", 0, CopyOrigin.Manual), Copy("B", 0)], new Dictionary<string, int>());
        Assert.Equal("B", byOrigin!.Copy.Platform);
    }

    [Fact]
    public void Copies_no_longer_reported_are_passed_over()
    {
        var chosen = PreferredCopyPolicy.Choose([Copy("Steam", 900, missing: DateTimeOffset.UnixEpoch), Copy("GOG", 10)], new Dictionary<string, int>());
        Assert.Equal("GOG", chosen!.Copy.Platform);
    }
}

public sealed class LifecyclePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static Game Game(LifecycleState state, string title = "Game", Provenance source = Provenance.Default)
        => new(GameId.New(), title, new Lifecycle(state, source, Now), false, Now.AddYears(-1));

    private static PlatformCopy Copy(int minutes, DateTimeOffset? played = null, AchievementProgress? achievements = null)
        => new(new CopyKey("Steam", "1"), GameId.New(), "Game", OwnershipNature.Owned, CopyOrigin.Observed, minutes, "Test", Now, played, achievements);

    [Fact]
    public void Unplayed_games_are_recognised() => Assert.Equal(LifecycleState.Unplayed, LifecyclePolicy.Suggest(Game(LifecycleState.Unknown), [Copy(0)], Now)!.State);

    [Fact]
    public void Recent_play_means_playing() => Assert.Equal(LifecycleState.Playing, LifecyclePolicy.Suggest(Game(LifecycleState.Paused), [Copy(90, Now.AddDays(-3))], Now)!.State);

    [Fact]
    public void Stale_play_means_paused()
    {
        var suggestion = LifecyclePolicy.Suggest(Game(LifecycleState.Playing), [Copy(90, Now.AddDays(-45))], Now)!;
        Assert.Equal(LifecycleState.Paused, suggestion.State);
        Assert.Contains("a month ago", suggestion.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Full_achievements_mean_done() => Assert.Equal(LifecycleState.Done, LifecyclePolicy.Suggest(Game(LifecycleState.Playing), [Copy(90, Now, new AchievementProgress(10, 10))], Now)!.State);

    [Theory]
    [InlineData(LifecycleState.Done)]
    [InlineData(LifecycleState.Abandoned)]
    [InlineData(LifecycleState.Endless)]
    public void Settled_states_are_never_overturned(LifecycleState state)
        => Assert.Null(LifecyclePolicy.Suggest(Game(state), [Copy(90, Now)], Now));

    [Fact]
    public void Playtest_titles_are_playtests() => Assert.Equal(LifecycleState.Playtest, LifecyclePolicy.Suggest(Game(LifecycleState.Unknown, "Arc Raiders Playtest"), [Copy(0)], Now)!.State);

    [Fact]
    public void Person_chosen_states_do_not_accept_inference()
    {
        Assert.False(new Lifecycle(LifecycleState.Paused, Provenance.User, Now).AcceptsInference);
        Assert.False(new Lifecycle(LifecycleState.Paused, Provenance.Imported, Now).AcceptsInference);
        Assert.True(new Lifecycle(LifecycleState.Paused, Provenance.Inferred, Now).AcceptsInference);
        Assert.False(new Lifecycle(LifecycleState.Done, Provenance.Inferred, Now).AcceptsInference);
    }
}

public sealed class BacklogPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private static BacklogFacts Facts(string title, LifecycleState state, int minutes = 0, DateTimeOffset? played = null, int? pinned = null, bool removed = false, bool superseded = false, bool excluded = false)
    {
        var id = GameId.New();
        var game = new Game(id, title, new Lifecycle(state, Provenance.User, Now), excluded, Now.AddDays(-400));
        var copy = new PlatformCopy(new CopyKey("Steam", title), id, title, OwnershipNature.Owned, CopyOrigin.Observed, minutes, "Test", Now, played);
        return new BacklogFacts(game, [copy], new BacklogCuration(id, pinned, removed ? Now : null), superseded);
    }

    [Fact]
    public void Every_point_is_explained()
    {
        var score = BacklogPolicy.Score(Facts("A", LifecycleState.Paused, 600, Now.AddDays(-200)), Now);
        Assert.Equal(score.Total, Math.Round(score.Contributions.Sum(item => item.Points), 2));
        Assert.All(score.Contributions, item => Assert.False(string.IsNullOrWhiteSpace(item.Reason)));
    }

    [Fact]
    public void Playing_outranks_paused_outranks_unplayed_outranks_finished()
    {
        var ranked = BacklogPolicy.Rank([Facts("Done", LifecycleState.Done), Facts("Unplayed", LifecycleState.Unplayed), Facts("Paused", LifecycleState.Paused, 60, Now.AddDays(-40)), Facts("Playing", LifecycleState.Playing, 60, Now.AddDays(-1))], Now);
        Assert.Equal(new[] { 1, 2, 3, 4 }, ranked.Select(placement => placement.Rank));
        Assert.True(ranked[0].Score.Total > ranked[1].Score.Total);
    }

    [Fact]
    public void Pinned_games_come_first_in_the_persons_order_and_removed_or_excluded_games_are_absent()
    {
        var first = Facts("Pinned second", LifecycleState.Done, pinned: 2);
        var second = Facts("Pinned first", LifecycleState.Done, pinned: 1);
        var ranked = BacklogPolicy.Rank([Facts("Playing", LifecycleState.Playing, 60, Now), first, second, Facts("Removed", LifecycleState.Playing, removed: true), Facts("Excluded", LifecycleState.Playing, excluded: true)], Now);
        Assert.Equal([second.Game.Id, first.Game.Id], ranked.Take(2).Select(placement => placement.GameId));
        Assert.Equal(3, ranked.Count);
    }

    [Fact]
    public void Superseded_games_sink()
    {
        var plain = BacklogPolicy.Score(Facts("A", LifecycleState.Unplayed), Now);
        var superseded = BacklogPolicy.Score(Facts("A", LifecycleState.Unplayed, superseded: true), Now);
        Assert.Equal(-40, superseded.Total - plain.Total);
    }
}

public sealed class CurationRuleTests
{
    [Fact]
    public void Relationships_reject_self_duplicates_and_inverses()
    {
        var (a, b) = (GameId.New(), GameId.New());
        var existing = new[] { new GameRelationship(Guid.NewGuid(), a, b, RelationshipKind.Supersedes, DateTimeOffset.UnixEpoch) };
        Assert.NotNull(RelationshipRules.Validate(a, a, RelationshipKind.EditionOf, []));
        Assert.NotNull(RelationshipRules.Validate(a, b, RelationshipKind.Supersedes, existing));
        Assert.NotNull(RelationshipRules.Validate(b, a, RelationshipKind.Supersedes, existing));
        Assert.Null(RelationshipRules.Validate(a, b, RelationshipKind.EditionOf, existing));
    }

    [Fact]
    public void Merging_keeps_the_stronger_decision()
    {
        Game Make(Provenance source, LifecycleState state) => new(GameId.New(), "G", new Lifecycle(state, source, DateTimeOffset.UnixEpoch), false, DateTimeOffset.UnixEpoch);
        var user = Make(Provenance.User, LifecycleState.Abandoned);
        var inferred = Make(Provenance.Inferred, LifecycleState.Paused);
        Assert.Equal(LifecycleState.Abandoned, MergeRules.Lifecycle(user, inferred).State);
        Assert.Equal(LifecycleState.Paused, MergeRules.Lifecycle(Make(Provenance.Inferred, LifecycleState.Unplayed), inferred).State);

        var target = GameId.New();
        Assert.Equal(3, MergeRules.Backlog(new BacklogCuration(GameId.New(), 3, null), BacklogCuration.Default(target)).PinnedPosition);
        Assert.False(MergeRules.Backlog(new BacklogCuration(GameId.New(), null, DateTimeOffset.UnixEpoch), BacklogCuration.Default(target)).IsRemoved);
    }
}
