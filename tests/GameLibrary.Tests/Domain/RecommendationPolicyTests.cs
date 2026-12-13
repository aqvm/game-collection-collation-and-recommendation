using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Tests.Domain;

public sealed class RecommendationPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly Dictionary<GameId, RecommendationFeedback> NoFeedback = [];

    private static RecommendationCandidate Game(string title, int rank = 1, LifecycleState state = LifecycleState.Paused, double confidence = 1, params (Trait Trait, double Value)[] traits)
    {
        var id = GameId.New();
        var game = new Game(id, title, new Lifecycle(state, Provenance.User, Now), false, Now.AddYears(-1));
        var copy = new PlatformCopy(new CopyKey("Steam", title), id, title, OwnershipNature.Owned, CopyOrigin.Observed, 60, "Test", Now);
        var assessments = TraitPolicy.All.Select(trait => traits.Any(item => item.Trait == trait)
            ? new TraitAssessment(trait, traits.Single(item => item.Trait == trait).Value, confidence, [], TraitPolicy.Version)
            : TraitAssessment.Provisional(trait, TraitPolicy.Version)).ToArray();
        return new RecommendationCandidate(game, [copy], BacklogCuration.Default(id), false, new BacklogPlacement(id, rank, false, BacklogScore.From([])), assessments);
    }

    private static RecommendationCandidate[] IntensityLibrary() =>
        [.. Enumerable.Range(0, 20).Select(index => Game($"Game {index}", index + 1, traits: (Trait.Intensity, 0.4 + index * 0.01)))];

    private static TonightRequest Want(params (Trait Trait, double Target)[] targets) => new(targets.ToDictionary(item => item.Trait, item => item.Target));

    private static RecommendationResult Recommend(IReadOnlyCollection<RecommendationCandidate> games, TonightRequest? request = null, Dictionary<GameId, RecommendationFeedback>? feedback = null, DateTimeOffset? now = null)
        => RecommendationPolicy.Recommend(games, request ?? TonightRequest.Anything, feedback ?? NoFeedback, now ?? Now);

    [Fact]
    public void Without_a_mood_the_top_of_the_backlog_wins()
    {
        var games = IntensityLibrary();
        Assert.Equal(games[0].Game.Id, Recommend(games).Chosen!.GameId);
    }

    [Fact]
    public void Each_end_of_a_slider_reaches_a_different_game_even_when_values_bunch_together()
    {
        var games = IntensityLibrary();
        var relaxing = Recommend(games, Want((Trait.Intensity, 0))).Chosen!;
        var intense = Recommend(games, Want((Trait.Intensity, 1))).Chosen!;

        Assert.Equal(games[0].Game.Id, relaxing.GameId);
        Assert.Equal(games[^1].Game.Id, intense.GameId);
        Assert.Equal("More intense than 95% of your games", intense.Contributions[0].Reason);
        Assert.Equal(Trait.Intensity, intense.Contributions[0].Trait);
    }

    [Fact]
    public void The_explanation_adds_up_to_the_score()
    {
        var chosen = Recommend(IntensityLibrary(), Want((Trait.Intensity, 0.7), (Trait.Session, 0.2))).Chosen!;
        Assert.Equal(chosen.Total, chosen.Contributions.Sum(item => item.Points), 9);
        Assert.Equal(RecommendationPolicy.Version, chosen.PolicyVersion);
    }

    [Fact]
    public void Any_game_can_be_explained_and_the_winner_gets_the_same_score_either_way()
    {
        var games = IntensityLibrary();
        var request = Want((Trait.Intensity, 0));
        var chosen = Recommend(games, request).Chosen!;

        var winner = RecommendationPolicy.Explain(chosen.GameId, games, request, NoFeedback, Now)!;
        Assert.Equal(chosen.Contributions, winner.Contributions);
        Assert.True(RecommendationPolicy.Explain(games[^1].Game.Id, games, request, NoFeedback, Now)!.Total < chosen.Total);
        Assert.Null(RecommendationPolicy.Explain(GameId.New(), games, request, NoFeedback, Now));
    }

    [Fact]
    public void The_order_games_are_listed_in_never_changes_the_answer()
    {
        var tied = new[] { Game("A"), Game("B"), Game("C") };
        Assert.Equal(Recommend(tied).Chosen!.GameId, Recommend([.. tied.Reverse()]).Chosen!.GameId);
    }

    [Fact]
    public void An_unknown_game_is_treated_as_typical_and_says_so()
    {
        var unknown = Game("Unknown", 21);
        var chosen = Recommend([unknown], Want((Trait.Intensity, 1))).Chosen!;
        var fit = chosen.Contributions.Single(item => item.Trait == Trait.Intensity);
        Assert.Equal(0, fit.Points);
        Assert.Equal("Not sure how intense it is", fit.Reason);
    }

    [Fact]
    public void A_sure_match_beats_an_unsure_one()
    {
        var sure = Game("Sure", 2, confidence: 0.95, traits: (Trait.Intensity, 0.9));
        var unsure = Game("Unsure", 1, confidence: 0.35, traits: (Trait.Intensity, 0.9));
        Assert.Equal(sure.Game.Id, Recommend([.. IntensityLibrary(), sure, unsure], Want((Trait.Intensity, 1))).Chosen!.GameId);
    }

    [Fact]
    public void Correcting_a_scale_changes_the_answer()
    {
        var games = IntensityLibrary();
        games[5] = games[5] with { Traits = [.. games[5].Traits.Select(trait => trait.Trait == Trait.Intensity ? trait with { Override = 1 } : trait)] };
        Assert.Equal(games[5].Game.Id, Recommend(games, Want((Trait.Intensity, 1))).Chosen!.GameId);
    }

    [Fact]
    public void Pinning_outweighs_the_calculated_order_but_not_a_clear_mood()
    {
        var games = IntensityLibrary();
        var pinned = games[10] with { Curation = games[10].Curation with { PinnedPosition = 0 }, Placement = games[10].Placement! with { IsPinned = true } };
        games[10] = pinned;
        Assert.Equal(pinned.Game.Id, Recommend(games).Chosen!.GameId);
        Assert.NotEqual(pinned.Game.Id, Recommend(games, Want((Trait.Intensity, 0))).Chosen!.GameId);
    }

    [Theory]
    [InlineData(LifecycleState.Done, Ineligibility.Finished)]
    [InlineData(LifecycleState.Abandoned, Ineligibility.Abandoned)]
    [InlineData(LifecycleState.Playtest, Ineligibility.Playtest)]
    public void Settled_games_are_set_aside(LifecycleState state, Ineligibility reason)
    {
        var result = Recommend([Game("Only", state: state)]);
        Assert.Null(result.Chosen);
        Assert.Equal(1, result.SetAside[reason]);
    }

    [Fact]
    public void Purgatory_removal_supersession_and_missing_copies_are_absolute()
    {
        var game = Game("Game");
        Ineligibility? Why(RecommendationCandidate candidate) => RecommendationPolicy.WhyNot(candidate, RecommendationFeedback.None, Now);

        Assert.Null(Why(game));
        Assert.Null(Why(Game("Endless", state: LifecycleState.Endless)));
        Assert.Equal(Ineligibility.Excluded, Why(game with { Game = game.Game with { IsExcluded = true } }));
        Assert.Equal(Ineligibility.RemovedFromBacklog, Why(game with { Curation = game.Curation with { RemovedAt = Now } }));
        Assert.Equal(Ineligibility.Superseded, Why(game with { IsSuperseded = true }));
        Assert.Equal(Ineligibility.NoAvailableCopy, Why(game with { Copies = [game.Copies[0] with { MissingSince = Now }] }));
        Assert.Equal(Ineligibility.NeverRecommend, RecommendationPolicy.WhyNot(game, new RecommendationFeedback(NeverRecommend: true), Now));
    }

    [Fact]
    public void A_rejected_game_rests_tonight_then_counts_against_itself_less_each_day()
    {
        var games = IntensityLibrary();
        var first = games[0].Game.Id;
        var feedback = new Dictionary<GameId, RecommendationFeedback> { [first] = new(LastRejectedAt: Now) };

        var tonight = Recommend(games, feedback: feedback);
        Assert.Equal(games[1].Game.Id, tonight.Chosen!.GameId);
        Assert.Equal(1, tonight.SetAside[Ineligibility.RejectedRecently]);
        Assert.NotEqual(first, Recommend(games, feedback: feedback, now: Now.AddDays(2)).Chosen!.GameId);
        Assert.Equal(first, Recommend(games, feedback: feedback, now: Now.AddDays(15)).Chosen!.GameId);
    }

    [Fact]
    public void Rejecting_everything_ends_with_no_answer_rather_than_a_repeat()
    {
        var games = IntensityLibrary();
        var feedback = new Dictionary<GameId, RecommendationFeedback>();
        for (var turn = 0; turn < games.Length; turn++)
            Assert.True(feedback.TryAdd(Recommend(games, feedback: feedback).Chosen!.GameId, new(LastRejectedAt: Now)));
        Assert.Null(Recommend(games, feedback: feedback).Chosen);
        Assert.Null(Recommend([]).Chosen);
    }
}
