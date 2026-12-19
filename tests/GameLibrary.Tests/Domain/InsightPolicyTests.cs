using GameLibrary.Domain;

namespace GameLibrary.Tests.Domain;

public sealed class InsightPolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    private static InsightGame Game(string title, int minutes = 0, int? daysAgo = null, bool measured = true,
        LifecycleState state = LifecycleState.Unplayed, AchievementProgress? achievements = null, params string[] tags)
        => new(GameId.New(), title, minutes, daysAgo is { } days ? Now.AddDays(-days) : null, measured, state, achievements, tags);

    private static Insight? Of(string template, params InsightGame[] games)
        => InsightPolicy.Observe(games, Now).FirstOrDefault(insight => insight.Template == template);

    [Fact]
    public void Games_without_recorded_playtime_are_not_called_unplayed()
    {
        var games = Enumerable.Range(1, 5).Select(number => Game($"Steam {number}", number > 3 ? 100 : 0))
            .Concat([Game("By hand", measured: false), Game("Also by hand", measured: false)]).ToArray();

        var insight = Of("unplayed", games)!;

        Assert.Equal("3 of your games have never been played", insight.Headline);
        Assert.StartsWith("That is 60% of the 5 whose playtime is recorded.", insight.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Too_few_games_say_nothing_about_shares()
        => Assert.Empty(InsightPolicy.Observe([Game("One"), Game("Two", 6000, 1)], Now));

    [Fact]
    public void A_long_favourite_left_alone_for_a_year_is_noticed_unless_it_was_finished()
    {
        Assert.Equal("Last played over 2 years ago.", Of("dormant", Game("Old", 1800, 800))!.Evidence);
        Assert.Null(Of("dormant", Game("Recent", 1800, 100)));
        Assert.Null(Of("dormant", Game("Finished", 1800, 800, state: LifecycleState.Done)));
    }

    [Fact]
    public void A_tag_is_remarked_on_only_when_its_hours_far_outrun_its_count()
    {
        var games = Enumerable.Range(1, 3).Select(number => Game($"Grand {number}", 6000, 1, tags: ["Strategy", "Singleplayer"]))
            .Concat(Enumerable.Range(1, 7).Select(number => Game($"Small {number}", 100, 1, tags: ["Puzzle", "Singleplayer"])))
            .ToArray();

        var insight = Of("lean", games)!;

        Assert.Equal("Strategy", insight.Subject);
        Assert.StartsWith("They are 30% of your tagged games and 96% of the time", insight.Evidence, StringComparison.Ordinal);
    }

    [Fact]
    public void Kinds_take_turns_and_a_subject_waits_for_the_others()
    {
        InsightGame[] games = [Game("Old", 3000, 800), Game("Older", 2000, 900), Game("Won", 100, 1, state: LifecycleState.Done)];
        var candidates = InsightPolicy.Observe(games, Now);
        var history = new List<InsightSighting>();
        var shown = new List<Insight>();
        for (var turn = 0; turn < 4; turn++)
        {
            var next = InsightPolicy.Next(candidates, history)!;
            shown.Add(next);
            history.Add(new InsightSighting(next.Key, next.Template, Now.AddMinutes(turn)));
        }

        Assert.Equal(["dormant", "finished", "dormant", "finished"], shown.Select(insight => insight.Template));
        Assert.NotEqual(shown[0].Key, shown[2].Key);
    }
}
