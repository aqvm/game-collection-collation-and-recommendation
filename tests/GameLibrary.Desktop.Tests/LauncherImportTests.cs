using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Launchers;

namespace GameLibrary.Desktop.Tests;

/// <summary>Bringing in Epic and GOG games: listed first, chosen by the person, and never overwritten.</summary>
public sealed class LauncherImportTests
{
    [AvaloniaFact]
    public async Task Games_are_listed_unticked_ones_stay_out_and_importing_again_changes_nothing()
    {
        var reads = 0;
        IReadOnlyList<LauncherSource> sources =
        [
            new("Epic Games launcher", SyntheticLibrary.Now.AddDays(-6),
                [new(LauncherReader.Epic, "app-lantern", "Lantern Deep", 90), new(LauncherReader.Epic, "app-moth", "Moth Harbour")]),
            new("GOG Galaxy", SyntheticLibrary.Now.AddDays(-7), [new(LauncherReader.Gog, "100", "Kite and Cairn")]),
        ];
        await using var session = await UiSession.OpenAsync(configure: options => options with
        {
            ReadLaunchers = () => { reads++; return Task.FromResult(sources); },
        });
        await session.GoAsync(Destination.Connections);
        var import = session.Shell.Connections!.Launchers;
        Assert.Equal(0, reads);
        var before = session.Workspace.View.Entries.Count;

        await import.LookCommand.ExecuteAsync(null);
        await session.SettleAsync();
        Assert.Equal(3, import.Shown.Count);
        Assert.Equal("Import 3 games", import.ImportLabel);
        Assert.Equal(before, session.Workspace.View.Entries.Count);
        session.Find<Button>("LauncherImport").BringIntoView();
        await session.CaptureAsync("34-launcher-import");

        import.Shown.Single(pick => pick.Title == "Moth Harbour").IsPicked = false;
        Assert.Equal("Import 2 games", import.ImportLabel);
        await import.ImportCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.View.Entries.Count == before + 2);
        var lantern = session.Workspace.View.Entries.Single(entry => entry.Title == "Lantern Deep");
        Assert.Equal(90, Assert.Single(lantern.Copies).PlaytimeMinutes);

        await session.Workspace.MarkAsync([lantern.Id], LifecycleState.Done);
        await import.LookCommand.ExecuteAsync(null);
        await session.SettleAsync();
        Assert.Equal("Moth Harbour", Assert.Single(import.Shown).Title);
        Assert.Contains("2 already in your library", import.Summary);
        import.UnpickShownCommand.Execute(null);
        Assert.False(import.ImportCommand.CanExecute(null));
        Assert.Equal(LifecycleState.Done, session.Workspace.View.Find(lantern.Id)!.Game.State);
    }

    [AvaloniaFact]
    public async Task A_sandbox_never_reads_the_real_launchers()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        await session.GoAsync(Destination.Connections);
        await session.Shell.Connections!.Launchers.LookCommand.ExecuteAsync(null);
        await session.SettleAsync();
        Assert.StartsWith("Neither", session.Find<TextBlock>("LauncherSources").Text!, StringComparison.Ordinal);
    }
}
