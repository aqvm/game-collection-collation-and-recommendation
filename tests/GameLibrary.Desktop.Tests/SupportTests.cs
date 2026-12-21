using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using GameLibrary.Desktop.Composition;
using GameLibrary.Desktop.Features.Support;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Infrastructure.Backup;

namespace GameLibrary.Desktop.Tests;

/// <summary>Keeping the library safe and getting help: backup, restore, starting over, diagnostics and first run.</summary>
public sealed class SupportTests
{
    [AvaloniaFact]
    public async Task A_first_run_names_the_launchers_found_and_connects_nothing()
    {
        await using var session = await UiSession.OpenAsync(seed: false, useDefaults: true, startPage: Destination.Home,
            configure: options => options with { FindLaunchers = () => [new("Steam"), new("Epic Games")] });
        await session.Shell.Home!.Pending;
        await session.SettleAsync();

        var found = session.Find<TextBlock>("FoundLaunchers").Text!;
        Assert.Contains("Steam, Epic Games", found);
        Assert.Contains("import Epic and GOG games", found);
        Assert.Null(await session.Services.Store.GetSteamAsync(default));
        await session.CaptureAsync("30-welcome");
    }

    [AvaloniaFact]
    public async Task The_diagnostic_report_names_no_game_account_key_or_folder()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Settings);
        session.Services.Crashes.Enabled = true;
        session.Services.Crashes.Record(new InvalidOperationException("Gloamwood SYNTHETIC-KEY"), "0.8.0", SyntheticLibrary.Now);

        var shown = session.Shell.Settings!.Support.ShowDiagnosticsCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Shell.Dialogs.Current is DiagnosticDialogViewModel);
        var dialog = (DiagnosticDialogViewModel)session.Shell.Dialogs.Current!;
        var report = dialog.Report;
        await session.CaptureAsync("31-diagnostics");

        Assert.Contains("Games: ", report);
        Assert.Contains("Steam connected: True", report);
        Assert.Contains("System.InvalidOperationException", report);
        Assert.Contains("activity.finished", report);
        foreach (var title in session.Workspace.View.Entries.Select(entry => entry.Title))
            Assert.DoesNotContain(title, report, StringComparison.OrdinalIgnoreCase);
        foreach (var secret in new[] { SyntheticLibrary.SteamId, "SYNTHETIC-KEY", "steamcommunity", session.Services.Profile.Directory, "Nintendo", "Finished on the train" })
            Assert.DoesNotContain(secret, report, StringComparison.OrdinalIgnoreCase);

        // A folder cannot be written as a file: the dialog says so and stays open.
        await dialog.SaveToAsync(session.Services.Profile.Directory);
        await session.SettleAsync();
        Assert.Same(dialog, session.Shell.Dialogs.Current);
        Assert.True(session.Find<TextBlock>("DiagnosticProblem").IsEffectivelyVisible);

        var file = Path.Combine(session.Services.Profile.Directory, "report.txt");
        await dialog.SaveToAsync(file);
        await shown;
        Assert.Equal(report, await File.ReadAllTextAsync(file));
    }

    [AvaloniaFact]
    public async Task A_backup_is_confirmed_before_it_replaces_the_library_at_the_next_launch()
    {
        var restarts = 0;
        await using var session = await UiSession.OpenAsync(configure: options => options with { Restart = () => restarts++ });
        await session.GoAsync(Destination.Settings);
        var support = session.Shell.Settings!.Support;
        var file = Path.Combine(session.Services.Profile.Directory, "mine.glbackup");
        var games = session.Workspace.View.Entries.Count;
        await support.BackUpAsync(file);
        Assert.Equal(games, (await LibraryBackup.InspectAsync(file)).Games);

        var declined = support.RestoreAsync(file);
        await session.SettleAsync(() => session.Shell.Dialogs.Current is ConfirmDialogViewModel);
        await session.CaptureAsync("32-restore");
        session.Shell.Dialogs.Current!.Cancel();
        await declined;
        Assert.Equal(0, restarts);

        var accepted = support.RestoreAsync(file);
        await session.SettleAsync(() => session.Shell.Dialogs.Current is ConfirmDialogViewModel);
        ((ConfirmDialogViewModel)session.Shell.Dialogs.Current!).ConfirmCommand.Execute(null);
        await accepted;
        Assert.Equal(1, restarts);

        await using var reopened = await AppServices.OpenAsync(session.Services.Profile, session.Services.Options);
        Assert.Equal(PendingOutcome.Restored, reopened.Pending.Outcome);
        Assert.Equal(games, reopened.Library.Current.Entries.Count);
    }

    [AvaloniaFact]
    public async Task Deleting_everything_removes_the_keys_and_leaves_an_empty_library()
    {
        var restarts = 0;
        await using var session = await UiSession.OpenAsync(configure: options => options with { Restart = () => restarts++ });
        await session.GoAsync(Destination.Settings);
        var vault = session.Services.Vault;
        Assert.NotNull(await vault.GetAsync(Application.Ports.SteamConnection.KeyReference, default));

        var erase = session.Shell.Settings!.Support.EraseCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Shell.Dialogs.Current is ConfirmDialogViewModel);
        ((ConfirmDialogViewModel)session.Shell.Dialogs.Current!).ConfirmCommand.Execute(null);
        await erase;

        Assert.Equal(1, restarts);
        Assert.Null(await vault.GetAsync(Application.Ports.SteamConnection.KeyReference, default));
        // A real restart waits for the old app to exit. This one is still running and may be reading a file, which
        // leaves the request for the next launch, so launch again until it has gone through.
        var reopened = await AppServices.OpenAsync(session.Services.Profile, session.Services.Options);
        for (var launch = 0; reopened.Pending.Outcome == PendingOutcome.Failed && launch < 50; launch++)
        {
            await reopened.DisposeAsync();
            await session.SettleAsync();
            reopened = await AppServices.OpenAsync(session.Services.Profile, session.Services.Options);
        }

        await using var open = reopened;
        Assert.Equal(PendingOutcome.Erased, reopened.Pending.Outcome);
        Assert.Empty(reopened.Library.Current.Entries);
    }

    [AvaloniaFact]
    public async Task Crash_reports_are_off_until_ticked_and_the_update_check_says_what_it_found()
    {
        await using var session = await UiSession.OpenAsync(seed: false, useDefaults: true);
        await session.GoAsync(Destination.Settings);
        var settings = session.Shell.Settings!;
        var box = session.Find<CheckBox>("CrashReports");
        Assert.False(box.IsChecked);
        Assert.False(session.Services.Crashes.Enabled);

        box.IsChecked = true;
        await settings.Pending;
        Assert.True(session.Services.Crashes.Enabled);
        Assert.True((await session.Services.Settings.LoadAsync(default)).CrashReports);

        await settings.Support.CheckForUpdateCommand.ExecuteAsync(null);
        await session.SettleAsync();
        Assert.Equal("No newer version has been published.", session.Find<TextBlock>("UpdateStatus").Text);
        session.Find<Button>("Diagnostics").BringIntoView();
        await session.CaptureAsync("33-support-cards");
    }
}
