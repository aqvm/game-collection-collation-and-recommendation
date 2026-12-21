using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Tags;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Tags;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>Saving what a tag means is shown happening: the games it moved ride their scales to where they now sit.</summary>
public sealed class RetuneTests : IDisposable
{
    public void Dispose() => Motion.Configure(AppSettings.Default);

    private static async Task<(TagsViewModel Page, RetuneLayer Layer)> OpenStrategyAsync(UiSession session)
    {
        await session.GoAsync(Destination.Tags);
        var page = session.Shell.Tags!;
        page.Open("Strategy", null);
        await session.SettleAsync();
        return (page, session.Find<RetuneLayer>("Retune"));
    }

    private static async Task SaveAsync(UiSession session)
    {
        var chip = session.Find<ToggleButton>("TagThinkingStronglyHigh");
        Assert.True(chip.Focus());
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await session.SettleAsync();
        var save = session.Find<Button>("SaveTag");
        Assert.True(save.Focus());
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public async Task Saving_a_meaning_sends_every_moved_game_along_its_scale_and_counts_them_all()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var (_, layer) = await OpenStrategyAsync(session);
        Assert.Null(layer.Shown);

        await SaveAsync(session);
        await session.SettleAsync(() => layer.Shown is not null);
        var shown = layer.Shown!;
        Assert.Equal("Strategy", shown.Tag);
        Assert.False(shown.ToAppsMeaning);
        Assert.Equal(2, shown.Games);
        Assert.All(shown.Moves, move => Assert.Equal(Trait.Thinking, move.Trait));
        Assert.Equal(shown.Moves.Count, layer.Movers);
        Assert.False(layer.IsHitTestVisible);
        Assert.True(layer.Landed < layer.Movers, "The games should still be on their way when the moment starts.");

        await session.SettleAsync(() => layer.Landed == layer.Movers && layer.Counted == shown.Games);
        await session.CaptureAsync("22-tags-retune");
        var said = session.Find<Avalonia.Controls.TextBlock>("Announce").Text!;
        Assert.StartsWith("“Strategy” now means what you say. 2 games moved", said, StringComparison.Ordinal);
        await session.SettleAsync(() => layer.Shown is null);
        Assert.Null(layer.Shown);
        Assert.Single(layer.Children);
    }

    [AvaloniaFact]
    public async Task A_key_hurries_the_moment_to_its_end()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var (_, layer) = await OpenStrategyAsync(session);

        await SaveAsync(session);
        await session.SettleAsync(() => layer.Shown is not null);
        Assert.True(layer.Landed < layer.Movers);
        // Hurried along, the moment may already be over and cleared when its figures are read.
        var shown = layer.Shown!;
        session.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        // Checked at once: skipping completes on the press, and a later frame on a busy machine may have cleared it.
        Assert.Equal(layer.Movers, layer.Landed);
        Assert.Equal(shown.Games, layer.Counted);
        session.Window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_the_end_is_shown_still_and_then_goes()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Reduced, JuiceLevel.Deranged, false));
        var (_, layer) = await OpenStrategyAsync(session);

        await SaveAsync(session);
        await session.SettleAsync(() => layer.Shown is not null);
        Assert.Equal(layer.Movers, layer.Landed);
        Assert.Equal(2, layer.Counted);
        await session.SettleAsync(() => layer.Shown is null, timeoutMs: 6000);
    }

    [AvaloniaFact]
    public async Task Going_back_to_the_apps_meaning_has_its_own_moment()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        var (page, layer) = await OpenStrategyAsync(session);
        await SaveAsync(session);
        await session.SettleAsync(() => layer.Shown is not null);
        await session.SettleAsync(() => layer.Shown is null);

        await page.Editor!.ResetCommand.ExecuteAsync(null);
        await session.SettleAsync(() => layer.Shown is { ToAppsMeaning: true, Games: 2 });
        Assert.Null(session.Workspace.View.Meanings.Find("Strategy", Trait.Thinking));
    }

    [AvaloniaFact]
    public async Task Leaving_the_page_ends_the_moment()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var (_, layer) = await OpenStrategyAsync(session);
        await SaveAsync(session);
        await session.SettleAsync(() => layer.Shown is not null);

        await session.GoAsync(Destination.Library);
        Assert.Null(layer.Shown);
    }

    [AvaloniaTheory]
    [InlineData(JuiceLevel.Standard, 12)]
    [InlineData(JuiceLevel.Deranged, 18)]
    public async Task A_scale_that_moves_many_games_leaves_room_for_the_others(JuiceLevel juice, int most)
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, juice, false));
        var (_, layer) = await OpenStrategyAsync(session);
        RetuneMove[] moves =
        [
            .. Enumerable.Range(0, 30).Select(i => new RetuneMove($"Game {i}", Trait.Thinking, "Vibing", "Thinking", 0.3, 0.8, null, null)),
            new RetuneMove("Game 30", Trait.Commitment, "Short", "Long", 0.2, 0.7, null, null),
            new RetuneMove("Game 31", Trait.Intensity, "Calm", "Intense", 0.2, 0.7, null, null),
        ];

        layer.Play(new TagRetune("Strategy", false, 32, 32, moves));

        Assert.Equal(most, layer.Movers);
        Assert.Equal([Trait.Thinking, Trait.Commitment, Trait.Intensity], layer.Scales);
    }
}
