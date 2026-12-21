using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>The first page: one thing about the collection, and the way to Tonight.</summary>
public sealed class HomeTests
{
    [AvaloniaFact]
    public async Task The_app_opens_on_one_insight_that_changes_when_asked_and_leads_on()
    {
        await using var session = await UiSession.OpenAsync(startPage: Destination.Home);
        var home = session.Shell.Home!;
        await home.Pending;
        await session.SettleAsync();
        var headline = session.Find<TextBlock>("InsightHeadline");
        var first = headline.Text;
        Assert.NotEmpty(first!);
        Assert.NotEmpty(session.Find<TextBlock>("InsightEvidence").Text!);
        await session.CaptureAsync("26-home");

        await session.GoAsync(Destination.Library);
        await session.GoAsync(Destination.Home);
        await home.Pending;
        Assert.Equal(first, session.Find<TextBlock>("InsightHeadline").Text);

        session.Find<Button>("AnotherInsight").Command!.Execute(null);
        await home.Pending;
        await session.SettleAsync();
        Assert.NotEqual(first, session.Find<TextBlock>("InsightHeadline").Text);

        session.Find<Button>("GoTonight").Command!.Execute(null);
        await session.SettleAsync();
        Assert.Same(session.Shell.Tonight, session.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task A_corrected_title_reaches_the_games_under_the_insight()
    {
        await using var session = await UiSession.OpenAsync(startPage: Destination.Home);
        var home = session.Shell.Home!;
        await home.Pending;
        await session.SettleAsync();
        var shown = home.Games[0];
        var copy = session.Workspace.View.Find(shown.Id)!.Copies.Single();
        var corrected = shown.Title + " Remastered";
        session.Steam.Renamed[int.Parse(copy.Key.ProductId, System.Globalization.CultureInfo.InvariantCulture)] = corrected;

        await session.Services.Steam.SyncAsync();
        await session.SettleAsync(() => home.Pending.IsCompleted && session.Workspace.View.Find(shown.Id)!.Title == corrected);
        await home.Pending;

        Assert.Equal(corrected, home.Games.Single(game => game.Id == shown.Id).Title);
    }

    [AvaloniaFact]
    public async Task An_empty_library_is_told_how_to_begin()
    {
        await using var session = await UiSession.OpenAsync(seed: false, startPage: Destination.Home);
        await session.Shell.Home!.Pending;
        await session.SettleAsync();

        Assert.StartsWith("No game launchers were found", session.Find<TextBlock>("FoundLaunchers").Text!, StringComparison.Ordinal);
        Assert.DoesNotContain(session.All<Button>(), button => button.Name == "GoTonight");

        session.Find<Button>("WelcomeConnect").Command!.Execute(null);
        await session.SettleAsync();
        Assert.Same(session.Shell.Connections, session.Shell.CurrentPage);
    }
}
