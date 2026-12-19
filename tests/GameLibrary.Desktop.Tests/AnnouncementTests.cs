using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>What the window only shows is also said to a screen reader.</summary>
public sealed class AnnouncementTests : IDisposable
{
    public void Dispose() => Motion.Configure(AppSettings.Default);

    [AvaloniaFact]
    public async Task Notifications_are_said_and_only_failures_interrupt()
    {
        await using var session = await UiSession.OpenAsync();
        var polite = Heard(session, "Announce");
        var urgent = Heard(session, "AnnounceUrgent");

        session.Workspace.Notifications.Show("Steam sync finished. Nothing new.", ToastKind.Success);
        session.Workspace.Notifications.Show("The sync failed.", ToastKind.Error);
        session.Workspace.Notifications.Show("The sync failed.", ToastKind.Error);

        Assert.Equal(["Steam sync finished. Nothing new."], polite);
        Assert.Equal(["The sync failed.", "The sync failed."], urgent);
        var region = session.Find<TextBlock>("AnnounceUrgent");
        Assert.Equal(AutomationLiveSetting.Assertive, AutomationProperties.GetLiveSetting(region));
        Assert.Equal("The sync failed.", region.Text!.TrimEnd('\u200B'));
    }

    [AvaloniaTheory]
    [InlineData(MotionPreference.Full)]
    [InlineData(MotionPreference.Reduced)]
    public async Task A_moment_says_its_words_once_with_the_whole_count(MotionPreference motion)
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(motion, JuiceLevel.Standard, false));
        var polite = Heard(session, "Announce");

        session.Workspace.Mark(new Moment(MomentKind.Arrival, "{0} games arrived from Steam", Palette.Accent, 438));
        await session.SettleAsync();

        Assert.Equal(["438 games arrived from Steam"], polite);
    }

    [AvaloniaFact]
    public async Task Undo_with_nothing_left_says_so()
    {
        await using var session = await UiSession.OpenAsync();
        while (session.Workspace.CanUndo) await session.Workspace.UndoLatestAsync();
        await session.SettleAsync();
        var polite = Heard(session, "Announce");

        await session.Workspace.UndoLatestAsync();

        Assert.Equal(["Nothing left to undo"], polite);
    }

    [AvaloniaFact]
    public async Task A_form_that_turns_something_down_says_why()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Connections);
        var urgent = Heard(session, "AnnounceUrgent");
        var connections = session.Shell.Connections!;
        connections.ManualTitle = string.Empty;

        await connections.AddGameCommand.ExecuteAsync(null);
        await session.SettleAsync();

        Assert.NotEmpty(urgent);
    }

    /// <summary>Everything a region says from now on.</summary>
    private static List<string> Heard(UiSession session, string region)
    {
        var heard = new List<string>();
        session.Find<TextBlock>(region).PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBlock.TextProperty && e.NewValue is string { Length: > 0 } words)
                heard.Add(words.TrimEnd('\u200B'));
        };
        return heard;
    }
}
