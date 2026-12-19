using Avalonia.Headless.XUnit;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>Starting, pausing, setting aside, arriving and clearing each get a moment of their own, as finishing does.</summary>
public sealed class MomentTests : IDisposable
{
    public void Dispose() => Motion.Configure(AppSettings.Default);

    [AvaloniaTheory]
    [InlineData(LifecycleState.Playing, "Start", "Let's play!")]
    [InlineData(LifecycleState.Paused, "Pause", "Paused")]
    [InlineData(LifecycleState.Abandoned, "SetAside", "Set aside, with thanks")]
    [InlineData(LifecycleState.Endless, "Endless", "Endless")]
    [InlineData(LifecycleState.Done, "Finish", "Finished!")]
    public async Task Each_state_worth_marking_has_its_own_moment_and_repeating_it_is_quiet(LifecycleState state, string moment, string words)
    {
        var kind = Enum.Parse<MomentKind>(moment);
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var celebration = session.Find<CelebrationLayer>("Celebration");
        var id = session.Workspace.View.Active.First(entry => entry.Game.State != state && entry.Game.State != LifecycleState.Done).Id;

        // The test library's seed sends a game to purgatory as the window opens; let that moment finish first.
        var decisions = session.All<DecisionLayer>().Single();
        await session.SettleAsync(() => decisions.Playing is null);

        await session.Workspace.MarkAsync([id], state);
        await session.SettleAsync();
        Assert.True(celebration.IsPlaying);
        Assert.Equal(kind, celebration.Kind);
        Assert.Equal(words, celebration.Words);
        Assert.True(celebration.PiecesInTheAir > 0);
        await session.CaptureAsync($"moment-{kind}");
        await session.SettleAsync(() => !celebration.IsPlaying);

        await session.Workspace.MarkAsync([id], state);
        await session.SettleAsync();
        Assert.False(celebration.IsPlaying);
    }

    [AvaloniaFact]
    public async Task Unplayed_passes_quietly()
    {
        await using var session = await UiSession.OpenAsync();
        var celebration = session.Find<CelebrationLayer>("Celebration");
        var id = session.Workspace.View.Active.First(entry => entry.Game.State != LifecycleState.Unplayed).Id;
        await session.Workspace.MarkAsync([id], LifecycleState.Unplayed);
        await session.SettleAsync();
        Assert.False(celebration.IsPlaying);
    }

    [AvaloniaFact]
    public async Task A_sync_that_brings_new_games_counts_them_in_and_one_with_nothing_new_stays_quiet()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Connections);
        var celebration = session.Find<CelebrationLayer>("Celebration");
        var connections = session.Shell.Connections!;

        await connections.SyncCommand.ExecuteAsync(null);
        await session.SettleAsync();
        Assert.False(celebration.IsPlaying);
        Assert.Equal("Steam sync finished. Nothing new.", session.Workspace.Notifications.Items[0].Message);

        session.Steam.Bought.Add(new ObservedCopy("990001", "Starfall Relay", 0, null));
        session.Steam.Bought.Add(new ObservedCopy("990002", "Brine and Bellows", 0, null));
        await connections.SyncCommand.ExecuteAsync(null);
        await session.SettleAsync(() => celebration.IsPlaying);
        Assert.Equal(MomentKind.Arrival, celebration.Kind);
        Assert.Equal("Steam sync finished. 2 new games.", session.Workspace.Notifications.Items[0].Message);
        await session.SettleAsync(() => celebration.Words == "2 new games");
        await session.CaptureAsync("moment-arrival");
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_an_arrival_shows_its_whole_count_at_once()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Reduced, JuiceLevel.Deranged, false));
        var celebration = session.Find<CelebrationLayer>("Celebration");
        session.Workspace.Mark(new Moment(MomentKind.Arrival, "{0} games arrived from Steam", Palette.Accent, 438));
        Assert.Equal("438 games arrived from Steam", celebration.Words);
        Assert.Equal(0, celebration.PiecesInTheAir);
    }

    [AvaloniaFact]
    public async Task Adding_a_game_by_hand_marks_its_arrival()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Connections);
        var celebration = session.Find<CelebrationLayer>("Celebration");
        var connections = session.Shell.Connections!;
        connections.ManualTitle = "Hollow {Tide}";
        connections.ManualPlatform = "Test Store A";

        await connections.AddGameCommand.ExecuteAsync(null);
        await session.SettleAsync(() => celebration.IsPlaying);
        Assert.Equal(MomentKind.Arrival, celebration.Kind);
        Assert.Equal("“Hollow {Tide}” added", celebration.Words);
    }

    [AvaloniaFact]
    public async Task Deciding_the_last_duplicate_clears_the_queue_with_a_moment()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Duplicates);
        var celebration = session.Find<CelebrationLayer>("Celebration");
        var duplicates = session.Shell.Duplicates!;
        Assert.NotEmpty(duplicates.Candidates);

        while (duplicates.Candidates.Count > 0)
        {
            await duplicates.Candidates[0].KeepSeparateCommand.ExecuteAsync(null);
            await session.SettleAsync();
            if (duplicates.Candidates.Count > 0) Assert.False(celebration.IsPlaying && celebration.Kind == MomentKind.AllClear);
        }
        await session.SettleAsync(() => celebration.IsPlaying && celebration.Kind == MomentKind.AllClear, timeoutMs: 4000);
        Assert.Equal("All clear: no duplicates left", celebration.Words);
    }
}
