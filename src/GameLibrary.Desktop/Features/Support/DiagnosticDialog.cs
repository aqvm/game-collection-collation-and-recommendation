using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using Avalonia.Layout;
using Avalonia.Platform.Storage;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Shell;

namespace GameLibrary.Desktop.Features.Support;

/// <summary>Shows the whole report before anything is written; saving writes exactly what is shown.</summary>
internal sealed partial class DiagnosticDialogViewModel(string report) : DialogViewModel<bool>("Diagnostic report")
{
    public string Report { get; } = report;

    /// <summary>Why the last save failed; the dialog stays open so another place can be chosen.</summary>
    [ObservableProperty]
    public partial string Problem { get; private set; } = string.Empty;

    public async Task SaveToAsync(string path)
    {
        try
        {
            await File.WriteAllTextAsync(path, Report);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Problem = "The report could not be saved there. Choose another place.";
            return;
        }

        Close(true);
    }
}

internal sealed class DiagnosticDialogView : View<DiagnosticDialogViewModel>
{
    public DiagnosticDialogView()
    {
        var text = new TextBox { IsReadOnly = true, AcceptsReturn = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Height = 340, FontSize = TypeScale.Caption }
            .Named("DiagnosticText").Labelled("Diagnostic report").Bound(TextBox.TextProperty, Bindings.Of((DiagnosticDialogViewModel vm) => vm.Report));

        var save = Ui.Button("Save…", classes: "primary").Named("DialogConfirm");
        save.Click += async (_, _) =>
        {
            if (ViewModel is not { } viewModel || TopLevel.GetTopLevel(this) is not { } top) return;
            var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save the diagnostic report",
                SuggestedFileName = "game-library-diagnostics.txt",
                DefaultExtension = "txt",
            });
            if (file?.TryGetLocalPath() is { } path)
                await viewModel.SaveToAsync(path);
        };
        DialogLayer.FocusWhenShown(save);

        Content = Ui.Column(Space.L,
            DialogLayer.Title<DiagnosticDialogViewModel>(),
            Ui.Text("This is everything the file will hold. Nothing is sent anywhere; you choose whether to share it.", "muted", "wrap"),
            text,
            Ui.Text(null, "caption", "wrap").Named("DiagnosticProblem").Also(problem => problem.Foreground = Palette.Brush(Palette.Danger)).Bound(TextBlock.TextProperty, B(vm => vm.Problem))
                .Bound(IsVisibleProperty, Bindings.Of((DiagnosticDialogViewModel vm) => vm.Problem, problem => !string.IsNullOrEmpty(problem))),
            Ui.Row(Space.S, save, Ui.Button("Close", classes: "ghost").Bound(Button.CommandProperty, B(vm => vm.DismissCommand)))
                .Also(row => row.HorizontalAlignment = HorizontalAlignment.Right));
    }
}
