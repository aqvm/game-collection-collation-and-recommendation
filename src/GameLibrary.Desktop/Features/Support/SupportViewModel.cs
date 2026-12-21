using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Desktop.Shell;
using GameLibrary.Infrastructure.Backup;

namespace GameLibrary.Desktop.Features.Support;

/// <summary>Backup, restore, starting over, the diagnostic report and checking for a newer version.</summary>
internal sealed partial class SupportViewModel(Workspace workspace, string version) : ObservableObject
{
    private Uri? _release;

    [ObservableProperty]
    public partial string UpdateStatus { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasUpdate { get; private set; }

    public Task BackUpAsync(string path)
        => workspace.TryAsync(
            () => Task.Run(() => LibraryBackup.CreateAsync(workspace.Services.Profile, path, version, workspace.Now)),
            "Backup saved. It holds your library and Steam ID, but no keys.");

    /// <summary>Checks the file, says what it holds, and restarts into it if the person agrees.</summary>
    public async Task RestoreAsync(string path)
    {
        BackupContents contents;
        try
        {
            contents = await Task.Run(() => LibraryBackup.InspectAsync(path));
        }
        catch (Exception exception) when (exception is BackupException or IOException or UnauthorizedAccessException)
        {
            workspace.Notifications.Show(exception.Message, ToastKind.Error);
            return;
        }

        var message = $"The backup from {contents.CreatedAt.ToLocalTime():d MMMM yyyy, HH:mm} holds {Presentation.Count(contents.Games, "game")}. "
            + $"It replaces the {Presentation.Count(workspace.View.Entries.Count, "game")} here now, and a copy of those is kept in the backups folder. "
            + "Game Library restarts to finish. Keys are not in a backup, so on a new computer connect Steam again.";
        if (!await workspace.Dialogs.ConfirmAsync("Restore this backup?", message, "Restore and restart", destructive: true)) return;
        if (await workspace.TryAsync(() => Task.Run(() => LibraryBackup.StageRestoreAsync(workspace.Services.Profile, path))))
            workspace.Services.Options.Restart?.Invoke();
    }

    [RelayCommand]
    private async Task Erase()
    {
        if (!await workspace.Dialogs.ConfirmAsync("Delete everything Game Library has stored?",
                "Your library, corrections, covers, logs, the backups in the data folder and your saved keys are deleted from this computer. "
                + "This cannot be undone. Backup files you saved elsewhere are kept. Game Library restarts empty.",
                "Delete everything", destructive: true))
            return;
        var erased = await workspace.TryAsync(async () =>
        {
            await workspace.Services.RemoveSecretsAsync();
            LibraryBackup.RequestErase(workspace.Services.Profile);
        });
        if (erased) workspace.Services.Options.Restart?.Invoke();
    }

    [RelayCommand]
    private async Task ShowDiagnostics()
    {
        var report = string.Empty;
        if (await workspace.TryAsync(async () => report = await DiagnosticReport.BuildAsync(workspace.Services, version))
            && await workspace.Dialogs.ShowAsync(new DiagnosticDialogViewModel(report)))
            workspace.Notifications.Show("Diagnostic report saved.", ToastKind.Success);
    }

    [RelayCommand]
    private async Task CheckForUpdate()
    {
        HasUpdate = false;
        UpdateStatus = "Checking…";
        try
        {
            var newer = await workspace.Services.FindNewerReleaseAsync(Version.Parse(version.Split('-')[0]));
            _release = newer?.Page;
            HasUpdate = newer is not null;
            UpdateStatus = newer is null ? "No newer version has been published." : $"Version {newer.Version} is available.";
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            UpdateStatus = "Could not check for a newer version. Try again later.";
        }
    }

    [RelayCommand]
    private void OpenRelease()
    {
        if (_release is { } page)
            Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });
    }
}
