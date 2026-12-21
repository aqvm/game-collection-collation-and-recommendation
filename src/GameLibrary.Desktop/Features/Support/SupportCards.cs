using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Settings;
using GameLibrary.Desktop.Markup;
using GameLibrary.Infrastructure.Backup;

namespace GameLibrary.Desktop.Features.Support;

/// <summary>The cards on Settings for keeping the library safe and getting help.</summary>
internal static class SupportCards
{
    private static FilePickerFileType Backups { get; } = new("Game Library backup") { Patterns = [$"*.{LibraryBackup.Extension}"] };

    public static Border Backup()
    {
        var backUp = Ui.Button("Back up…", classes: "subtle").Named("BackUp");
        backUp.Click += async (_, _) =>
        {
            if (Model(backUp) is not { } support || TopLevel.GetTopLevel(backUp) is not { } top) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save a backup",
                SuggestedFileName = $"game-library-{DateTime.Now:yyyy-MM-dd}.{LibraryBackup.Extension}",
                DefaultExtension = LibraryBackup.Extension,
                FileTypeChoices = [Backups],
            });
            if (file?.TryGetLocalPath() is { } path)
                await support.BackUpAsync(path);
        };

        var restore = Ui.Button("Restore from a backup…", classes: "ghost").Named("Restore");
        restore.Click += async (_, _) =>
        {
            if (Model(restore) is not { } support || TopLevel.GetTopLevel(restore) is not { } top) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Choose a backup", FileTypeFilter = [Backups] });
            if (files is [var file, ..] && file.TryGetLocalPath() is { } path)
                await support.RestoreAsync(path);
        };

        return Ui.Card(Ui.Column(Space.M,
            Ui.Text("Backup", "title"),
            Ui.Text("A backup holds your library and everything you have told it. It does not hold your keys or cover images. Keep it somewhere other than this computer.", "caption", "wrap"),
            Ui.Row(Space.S, backUp, restore),
            Ui.Text("To remove Game Library completely, delete its data here first, then uninstall it from Windows Settings.", "caption", "wrap"),
            Ui.Button("Delete everything…", classes: "ghost").Bound(Button.CommandProperty, Bindings.Of((SettingsViewModel vm) => vm.Support.EraseCommand))
                .Named("Erase").Also(button => button.HorizontalAlignment = HorizontalAlignment.Left)));
    }

    public static Border Help() => Ui.Card(Ui.Column(Space.M,
        Ui.Text("Help and updates", "title"),
        Ui.Text("If something goes wrong, the diagnostic report says what the app was doing without saying what you own. You see all of it before saving it.", "caption", "wrap"),
        Ui.Button("Preview a diagnostic report…", classes: "subtle").Bound(Button.CommandProperty, Bindings.Of((SettingsViewModel vm) => vm.Support.ShowDiagnosticsCommand))
            .Named("Diagnostics").Also(button => button.HorizontalAlignment = HorizontalAlignment.Left),
        new CheckBox { Content = "Keep a report on this computer if Game Library closes unexpectedly" }.Named("CrashReports")
            .Bound(ToggleButton.IsCheckedProperty, Bindings.Of((SettingsViewModel vm) => vm.CrashReports, Avalonia.Data.BindingMode.TwoWay)),
        Ui.Text("Off unless you turn it on. A report is never sent; it is included in the diagnostic report above.", "caption", "wrap"),
        Ui.Row(Space.S,
            Ui.Button("Check for a newer version", classes: "subtle").Bound(Button.CommandProperty, Bindings.Of((SettingsViewModel vm) => vm.Support.CheckForUpdateCommand)).Named("CheckForUpdate"),
            Ui.Button("Open the download page", classes: "ghost").Bound(Button.CommandProperty, Bindings.Of((SettingsViewModel vm) => vm.Support.OpenReleaseCommand))
                .VisibleWhen((SettingsViewModel vm) => vm.Support.HasUpdate)),
        Ui.Text(null, "caption", "wrap").Named("UpdateStatus").Bound(TextBlock.TextProperty, Bindings.Of((SettingsViewModel vm) => vm.Support.UpdateStatus))));

    private static SupportViewModel? Model(Control control) => (control.DataContext as SettingsViewModel)?.Support;
}
