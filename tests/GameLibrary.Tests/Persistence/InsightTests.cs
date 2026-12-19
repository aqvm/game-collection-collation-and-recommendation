using GameLibrary.Application.Insights;
using GameLibrary.Application.Ports;
using GameLibrary.Tests.Support;

namespace GameLibrary.Tests.Persistence;

public sealed class InsightTests
{
    [Fact]
    public async Task What_was_shown_is_remembered_so_the_next_one_differs()
    {
        await using var library = await TestLibrary.CreateAsync();
        var view = await library.ObserveSteamAsync(
            [.. Enumerable.Range(1, 6).Select(number => new ObservedCopy($"{number}", $"Game {number}", number <= 3 ? 0 : 20, null))]);

        var first = await new InsightService(library.Store, library.Clock).NextAsync(view);
        library.Clock.Advance(TimeSpan.FromDays(1));
        // As after a restart: nothing is carried over but what was saved.
        var second = await new InsightService(library.Store, library.Clock).NextAsync(view);

        Assert.NotEqual(first!.Template, second!.Template);
        Assert.Equal(2, (await library.Store.LoadInsightSightingsAsync(default)).Count);
    }
}
