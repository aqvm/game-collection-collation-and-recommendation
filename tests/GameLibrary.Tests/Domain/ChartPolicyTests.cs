using GameLibrary.Domain;

namespace GameLibrary.Tests.Domain;

public sealed class ChartPolicyTests
{
    private static ChartGame Game(int minutes, string[] platforms, params string[] tags)
        => new(minutes, LifecycleState.Unplayed, platforms, tags, []);

    [Fact]
    public void Sources_own_words_are_read_as_the_same_few_genres()
    {
        Assert.Equal(["Action", "Adventure", "RPG"], ChartPolicy.GenresOf(["Action-Adventure", "role-playing video game"]));
        Assert.Equal(["Simulation", "Platformer"], ChartPolicy.GenresOf(["Life Sim", "platform game"]));
        Assert.Empty(ChartPolicy.GenresOf(["Similar", "Great Soundtrack"]));
    }

    [Fact]
    public void Shares_count_games_and_hours_separately_and_leave_out_the_untagged()
    {
        var figures = ChartPolicy.Count(
        [
            Game(900, ["Steam"], "Strategy"),
            Game(100, ["Steam", "GOG"], "Puzzle"),
            Game(0, ["GOG"], "Puzzle", "Strategy"),
            Game(500, ["Steam"]),
        ]);

        var strategy = figures.Genres.Single(genre => genre.Genre == "Strategy");
        Assert.Equal((2, 900), (strategy.Games, strategy.Minutes));
        Assert.Equal((2d / 3, 0.9), (strategy.OfGames, strategy.OfHours));
        Assert.Equal((4, 1, 1), (figures.Games, figures.Unclassified, figures.OnSeveral));
        Assert.Equal([new PlatformCount("Steam", 3), new PlatformCount("GOG", 2)], figures.Platforms);
    }
}
