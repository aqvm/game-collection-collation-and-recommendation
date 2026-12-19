using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Tests.Support;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Persistence;

public sealed class RecommendationTests
{
    private static readonly TonightRequest Mood = new(new Dictionary<Trait, double> { [Trait.Intensity] = 0.25 });

    private static async Task<TestLibrary> TwoGamesAsync()
    {
        var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync(
            new ObservedCopy("10", "First", 600, library.Clock.Now.AddDays(-60)),
            new ObservedCopy("20", "Second", 60, library.Clock.Now.AddDays(-60)));
        return library;
    }

    private static string Title(TestLibrary library, TonightRequest? request = null)
        => library.Recommendations.Recommend(request ?? TonightRequest.Anything).Chosen is { } chosen ? library.View[chosen.GameId].Title : "nothing";

    [Fact]
    public async Task A_version_9_library_gains_recommendation_tables_after_a_backup()
    {
        await using var library = await TestLibrary.CreateAsync();
        var path = Path.Combine(library.Directory, "upgrade.db");
        await Database.OpenAsync(path);
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync("DROP TABLE recommendation; DROP TABLE never_recommend; DROP TABLE tag_meaning; DROP TABLE dlc; DROP TABLE dlc_check; DROP TABLE dlc_choice; DROP TABLE insight_seen; PRAGMA user_version = 9;");
        }

        var (_, report) = await Database.OpenAsync(path);

        Assert.Equal((9, Schema.Version), (report.FromVersion, report.ToVersion));
        Assert.True(File.Exists(report.BackupPath));
    }

    [Fact]
    public async Task Turning_a_game_down_offers_another_and_undo_brings_it_back()
    {
        await using var library = await TwoGamesAsync();
        Assert.Equal("First", Title(library));

        var change = await library.Recommendations.RejectAsync(library.Recommendations.Recommend(TonightRequest.Anything), TonightRequest.Anything);
        Assert.Equal("Second", Title(library));

        await change.Undo!(default);
        Assert.Equal("First", Title(library));
        Assert.Empty(library.View.Recommendations);
    }

    [Fact]
    public async Task An_answer_keeps_everything_that_produced_it()
    {
        await using var library = await TwoGamesAsync();
        var result = library.Recommendations.Recommend(Mood);
        await library.Recommendations.AcceptAsync(result, Mood);

        var saved = Assert.Single(library.View.Recommendations);
        Assert.Equal(RecommendationDecision.Accepted, saved.Decision);
        Assert.Equal(Mood.Targets, saved.Request.Targets);
        Assert.Equal(2, saved.EligibleCount);
        Assert.Equal(600, saved.PlaytimeMinutes);
        Assert.Equal(result.Chosen!.Contributions, saved.Recommendation.Contributions);
        Assert.Equal((result.Chosen.Total, result.Chosen.PolicyVersion), (saved.Recommendation.Total, saved.Recommendation.PolicyVersion));
    }

    [Fact]
    public async Task Never_recommend_lasts_until_it_is_reversed_and_survives_a_merge()
    {
        await using var library = await TwoGamesAsync();
        var (first, second) = (library.Entry("First").Id, library.Entry("Second").Id);
        await library.Recommendations.SetNeverAsync(first, true);
        library.Clock.Advance(TimeSpan.FromDays(400));
        Assert.Equal("Second", Title(library));

        await library.Store.MergeAsync(first, second, "Test", default);
        await library.State.RefreshAsync();
        Assert.Equal("nothing", Title(library));

        await library.Recommendations.SetNeverAsync(second, false);
        Assert.Equal("Second", Title(library));
    }

    [Fact]
    public async Task Turning_a_game_down_after_correcting_it_blames_the_data_not_the_game()
    {
        await using var library = await TwoGamesAsync();
        var first = library.Entry("First").Id;
        await library.Store.SetTraitOverrideAsync(first, Trait.Intensity, 0.9, library.Clock.Now, default);
        await library.State.RefreshAsync();
        await library.Recommendations.RejectAsync(library.Recommendations.Recommend(TonightRequest.Anything), TonightRequest.Anything);

        Assert.Equal("Second", Title(library));
        library.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal("First", Title(library));
    }

    [Theory]
    [InlineData(1, 90, true)]   // Played the next day.
    [InlineData(1, 0, false)]   // Launched, but no playtime was recorded.
    [InlineData(10, 90, false)] // Played much later, so the pick gets no credit.
    public async Task Play_is_credited_only_when_it_soon_follows_an_accepted_pick(int daysLater, int minutes, bool credited)
    {
        await using var library = await TwoGamesAsync();
        await library.Recommendations.AcceptAsync(library.Recommendations.Recommend(TonightRequest.Anything), TonightRequest.Anything);
        var played = library.Clock.Now.AddDays(daysLater);
        library.Clock.Advance(TimeSpan.FromDays(daysLater + 1));
        await library.ObserveSteamAsync(new ObservedCopy("10", "First", 600 + minutes, played), new ObservedCopy("20", "Second", 60, null));

        Assert.Equal(credited ? played : null, Assert.Single(library.View.Recommendations).PlayedAt);
    }
}
