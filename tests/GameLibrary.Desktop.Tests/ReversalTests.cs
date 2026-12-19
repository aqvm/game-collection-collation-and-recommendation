using Avalonia.Threading;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>"No" and "take that back" have bodies too: refusals shake their heads, and undo winds time back.</summary>
public sealed class ReversalTests : IDisposable
{
    public void Dispose() => Motion.Configure(AppSettings.Default);

    [AvaloniaFact]
    public async Task A_form_that_turns_down_what_was_typed_shakes_its_head_every_time()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;
        connections.ManualTitle = "Hollow Tide";
        connections.ManualPlatform = "Test Store A";
        connections.ManualHours = "a while";

        await connections.AddGameCommand.ExecuteAsync(null);
        await session.SettleAsync();
        var message = session.Text("Hours played should be a number, such as 12 or 3.5.");
        var form = (Control)message.Parent!;
        Assert.True(Refuse.IsShaking(form));
        await session.SettleAsync(() => !Refuse.IsShaking(form));

        await connections.AddGameCommand.ExecuteAsync(null);
        await session.SettleAsync();
        Assert.True(Refuse.IsShaking(form), "The same refusal again should shake again.");
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_a_refusal_keeps_its_message_and_does_not_move()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Reduced, JuiceLevel.Deranged, false));
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;
        connections.ManualTitle = "Hollow Tide";
        connections.ManualPlatform = "Test Store A";
        connections.ManualHours = "-3";

        await connections.AddGameCommand.ExecuteAsync(null);
        await session.SettleAsync();
        var message = session.Text("Hours played should be a number, such as 12 or 3.5.");
        Assert.False(Refuse.IsShaking((Control)message.Parent!));
    }

    [AvaloniaFact]
    public async Task A_failure_notification_lands_and_then_shakes_once()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        var bell = session.Find<Button>("Notifications");
        session.Workspace.Notifications.Show("The sync failed.", ToastKind.Error);
        // The shake is timed by the clock: look before waiting, or a busy machine finds it already over.
        Dispatcher.UIThread.RunJobs();
        Assert.True(Refuse.IsShaking(bell));
        await session.SettleAsync();
        var dot = bell.GetVisualDescendants().OfType<Border>().First(border => border.IsVisible && border.Child is TextBlock);
        Assert.Equal(Palette.Danger, ((Avalonia.Media.ISolidColorBrush)dot.Background!).Color);

        var flyout = (Flyout)bell.Flyout!;
        flyout.ShowAt(bell);
        await session.SettleAsync(() => ((Control)flyout.Content!).GetVisualDescendants().OfType<Grid>().Any(Refuse.IsShaking));
        Assert.Equal(Palette.Accent, ((Avalonia.Media.ISolidColorBrush)dot.Background!).Color);
    }

    [AvaloniaFact]
    public async Task Undo_with_nothing_left_shakes_the_promise_and_undo_itself_winds_back()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        while (session.Workspace.CanUndo) await session.Workspace.UndoLatestAsync();
        await session.SettleAsync();
        var hint = session.Find<TextBlock>("UndoHint");
        var ink = session.Window.GetVisualDescendants().OfType<PointerInk>().Single();

        session.Shell.UndoCommand.Execute(null);
        await session.SettleAsync();
        Assert.True(Refuse.IsShaking(hint));
        Assert.Equal(Palette.Danger, ((Avalonia.Media.ISolidColorBrush)hint.Foreground!).Color);
        await session.SettleAsync(() => (hint.Foreground as Avalonia.Media.ISolidColorBrush)?.Color != Palette.Danger, timeoutMs: 2000);

        var id = session.Game("Cinder Accord");
        await session.Workspace.RunAsync(token => session.Services.Curation.PinAsync([id], token));
        await session.SettleAsync();
        await session.Workspace.UndoLatestAsync();
        Assert.True(ink.Rewinds > 0);
        await session.SettleAsync(() => ink.Rewinds == 0);
    }

    [AvaloniaFact]
    public async Task Unpinning_and_restoring_each_answer_back_and_undoing_a_removal_restores()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        await session.GoAsync(Destination.Backlog);
        var layer = session.All<DecisionLayer>().Single();
        var id = session.Game("Cinder Accord");

        await session.Workspace.RunAsync(token => session.Services.Curation.PinAsync([id], token));
        await session.SettleAsync(() => layer.LastBacklog == DecisionLayer.BacklogChange.Pin);
        await session.Workspace.RunAsync(token => session.Services.Curation.UnpinAsync([id], token));
        await session.SettleAsync(() => layer.LastBacklog == DecisionLayer.BacklogChange.Unpin && layer.Playing == Cue.Snap);
        await session.SettleAsync(() => layer.Playing == null);
        Assert.Empty(layer.Children);

        await session.Workspace.RunAsync(token => session.Services.Curation.RemoveFromBacklogAsync([id], token));
        await session.SettleAsync(() => layer.LastBacklog == DecisionLayer.BacklogChange.Remove);
        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => layer.LastBacklog == DecisionLayer.BacklogChange.Restore && layer.Playing == Cue.Deal);
        Assert.False(session.Workspace.View[id].Backlog.IsRemoved);
    }
}
