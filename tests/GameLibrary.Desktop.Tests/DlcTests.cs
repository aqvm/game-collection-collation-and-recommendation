using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>Checking a game's DLC and ticking what is owned, from the detail pane.</summary>
public sealed class DlcTests
{
    [AvaloniaFact]
    public async Task Missing_gameplay_DLC_is_priced_once_the_person_has_said_what_they_own()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Library);
        session.Shell.Library!.Reveal(session.Game("Cinder Accord"));
        await session.SettleAsync();
        var summary = session.Find<TextBlock>("DlcSummary");
        Assert.Equal("Not checked yet", summary.Text);

        session.Find<Button>("CheckDlc").Command!.Execute(null);
        await session.SettleAsync(() => summary.Text == "Tick what you own to see what is missing");
        Assert.Equal("Tick what you own to see what is missing", summary.Text);

        // Tick one by keyboard, then refuse the rest.
        var first = session.All<CheckBox>().First(box => box.Name == "DlcOwned");
        Assert.True(first.Focus());
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await session.SettleAsync(() => session.Workspace.CanUndo && session.Workspace.View[session.Game("Cinder Accord")].Dlc!.Lines.Any(line => line.Owned == true));
        Assert.True(first.IsFocused, "Ticking should not rebuild the row under the person's hands.");

        session.Find<Button>("RefuseRestDlc").Command!.Execute(null);
        await session.SettleAsync(() => summary.Text!.StartsWith("1 gameplay DLC", StringComparison.Ordinal));
        Assert.Equal("1 gameplay DLC you don't own · $14.99 at full price", summary.Text);
        session.Find<Button>("OwnAllDlc").BringIntoView();
        await session.CaptureAsync("23-detail-dlc");

        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => summary.Text == "Tick what you own to see what is missing");
        Assert.Equal("Tick what you own to see what is missing", summary.Text);
    }

    [AvaloniaFact]
    public async Task Missing_DLC_is_flagged_filtered_and_mentioned_tonight()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Library);
        var library = session.Shell.Library!;
        Assert.DoesNotContain(library.Items, card => card.HasMissingDlc);

        session.Find<Button>("CheckAllDlc").Command!.Execute(null);
        await session.SettleAsync(() => library.DlcStatus?.StartsWith("Checked", StringComparison.Ordinal) == true);
        var ids = session.Workspace.View.Entries.Where(entry => entry.Dlc is not null).SelectMany(entry => entry.Dlc!.Lines).Select(line => line.Item.Id).ToArray();
        await session.Workspace.RunAsync(token => session.Workspace.Services.Dlc.SetOwnedAsync(ids, false, "Refused", token));
        await session.SettleAsync(() => library.MissingDlcFilter.Count > 0);

        var flagged = library.Items.Where(card => card.HasMissingDlc).ToArray();
        Assert.NotEmpty(flagged);
        Assert.Equal(flagged.Length, library.MissingDlcFilter.Count);
        await session.CaptureAsync("24-library-missing-dlc");

        library.MissingDlcFilter.ChooseCommand.Execute(null);
        await session.SettleAsync();
        Assert.Equal(flagged.Length, library.Items.Count);
        library.MissingDlcFilter.ChooseCommand.Execute(null);
        await session.SettleAsync();
        Assert.True(library.Items.Count > flagged.Length);

        await session.GoAsync(Destination.Tonight);
        var tonight = session.Shell.Tonight!;
        tonight.CommitCommand.Execute(null);
        tonight.Arrive();
        await session.SettleAsync();
        var entry = session.Workspace.View[tonight.Pick!.Id];
        Assert.Equal(entry.HasMissingDlc, tonight.HasDlcNote);
        if (entry.HasMissingDlc)
            Assert.Equal("You are missing 2 pieces of DLC that add to the play: $24.98 at full price.", tonight.DlcNote);
        await session.CaptureAsync("25-tonight-missing-dlc");
    }
}
