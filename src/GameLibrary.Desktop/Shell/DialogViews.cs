using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features;
using GameLibrary.Desktop.Features.Connections;
using GameLibrary.Desktop.Features.Support;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Tactile;

namespace GameLibrary.Desktop.Shell;

/// <summary>The modal layer: a scrim over the window and the current dialog, centred.</summary>
internal sealed class DialogLayer : View<DialogHost>
{
    public DialogLayer()
    {
        var scrim = new Border { Background = Palette.Brush(Palette.Ink, 0.66) };
        scrim.PointerPressed += (_, _) => ViewModel?.Current?.Cancel();

        var card = new Border
        {
            Width = 520,
            MaxHeight = 640,
            Background = Palette.Brush(Palette.Raised),
            BorderBrush = Palette.Brush(Palette.Hairline),
            BorderThickness = new Thickness(1),
            CornerRadius = Radius.Large,
            BoxShadow = Shadows.Dialog,
            Padding = new Thickness(Space.XL),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new ContentControl
            {
                DataTemplates =
                {
                    new FuncDataTemplate<ConfirmDialogViewModel>((_, _) => new ConfirmDialogView()),
                    new FuncDataTemplate<TextPromptDialogViewModel>((_, _) => new TextPromptDialogView()),
                    new FuncDataTemplate<PickGameDialogViewModel>((_, _) => new PickGameDialogView()),
                    new FuncDataTemplate<DiagnosticDialogViewModel>((_, _) => new DiagnosticDialogView()),
                    new FuncDataTemplate<DisconnectDialogViewModel>((_, _) => new DisconnectDialogView()),
                },
            }.Bound(ContentControl.ContentProperty, B(vm => vm.Current)),
        }.Named("Dialog");

        Content = new Panel { Children = { scrim, card } };
        var transform = new Avalonia.Media.ScaleTransform();
        card.RenderTransform = transform;
        var spring = new Spring(Feel.Playful, 1);
        var driver = new SpringDriver(this, () =>
        {
            (transform.ScaleX, transform.ScaleY) = (0.8 + 0.2 * spring.Value, 0.8 + 0.2 * spring.Value);
            (card.Opacity, scrim.Opacity) = (Math.Clamp(spring.Value * 2.5, 0, 1), Math.Clamp(spring.Value * 1.5, 0, 1));
        }, spring);
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty || !IsVisible)
                return;
            Sound.Play(Cue.Menu);
            spring.Jump(Motion.IsEnabled ? 0 : 1);
            spring.Target = 1;
            if (Motion.IsEnabled)
                (card.Opacity, scrim.Opacity) = (0, 0);
            driver.Wake();
        };
        this.Bound(IsVisibleProperty, B(host => host.Current, current => current is not null));
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && ViewModel?.Current is { } dialog)
            {
                dialog.Cancel();
                e.Handled = true;
            }
        };
    }

    /// <summary>The title row every dialog shares, with a close button.</summary>
    internal static Grid Title<TDialog>() where TDialog : DialogViewModel => Ui.Columns("*,Auto",
        Ui.Text(null, "title", "wrap").Bound(TextBlock.TextProperty, Bindings.Of((TDialog dialog) => dialog.Title)),
        Ui.IconButton(Icons.Close, "Close", classes: "ghost").Bound(Button.CommandProperty, Bindings.Of((TDialog dialog) => dialog.DismissCommand))
            .Also(button => button.VerticalAlignment = VerticalAlignment.Top));

    /// <summary>Focuses a control once the dialog is on screen, so typing can begin at once.</summary>
    internal static void FocusWhenShown(Control control) =>
        control.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => control.Focus(), DispatcherPriority.Input);
}

internal sealed class ConfirmDialogView : View<ConfirmDialogViewModel>
{
    public ConfirmDialogView()
    {
        var confirm = new Button().Bound(ContentControl.ContentProperty, B(vm => vm.ConfirmLabel)).Bound(Button.CommandProperty, B(vm => vm.ConfirmCommand)).Named("DialogConfirm");
        confirm.IsDefault = true;
        DataContextChanged += (_, _) =>
        {
            confirm.Classes.Clear();
            confirm.Classes.Add(ViewModel?.IsDestructive == true ? "danger" : "primary");
        };
        DialogLayer.FocusWhenShown(confirm);

        Content = Ui.Column(Space.L,
            DialogLayer.Title<ConfirmDialogViewModel>(),
            Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Message)),
            Ui.Row(Space.S, confirm, Ui.Button("Cancel", classes: "ghost").Bound(Button.CommandProperty, B(vm => vm.DismissCommand)))
                .Also(row => row.HorizontalAlignment = HorizontalAlignment.Right));
    }
}

internal sealed class TextPromptDialogView : View<TextPromptDialogViewModel>
{
    public TextPromptDialogView()
    {
        var input = new TextBox().Named("DialogText").Bound(TextBox.TextProperty, B(vm => vm.Text, Avalonia.Data.BindingMode.TwoWay));
        DataContextChanged += (_, _) =>
        {
            if (ViewModel is { IsMultiline: true })
            {
                input.AcceptsReturn = true;
                input.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
                input.Height = 120;
            }
        };
        DialogLayer.FocusWhenShown(input);

        var confirm = new Button { IsDefault = false }.Styled("primary").Named("DialogConfirm")
            .Bound(ContentControl.ContentProperty, B(vm => vm.ConfirmLabel))
            .Bound(Button.CommandProperty, B(vm => vm.ConfirmCommand));
        input.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && (ViewModel?.IsMultiline != true || e.KeyModifiers.HasFlag(KeyModifiers.Control)) && ViewModel?.ConfirmCommand.CanExecute(null) == true)
            {
                ViewModel.ConfirmCommand.Execute(null);
                e.Handled = true;
            }
        };

        Content = Ui.Column(Space.L,
            DialogLayer.Title<TextPromptDialogViewModel>(),
            Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Prompt)),
            input,
            Ui.Row(Space.S, confirm, Ui.Button("Cancel", classes: "ghost").Bound(Button.CommandProperty, B(vm => vm.DismissCommand)))
                .Also(row => row.HorizontalAlignment = HorizontalAlignment.Right));
    }
}

internal sealed class PickGameDialogView : View<PickGameDialogViewModel>
{
    public PickGameDialogView()
    {
        var search = new TextBox
        {
            PlaceholderText = "Search for a game",
            InnerLeftContent = Icons.Glyph(Icons.Search, 14, Palette.Brush(Palette.TextFaint)).Also(icon => icon.Margin = new Thickness(10, 0, 0, 0)),
        }.Named("PickSearch").Bound(TextBox.TextProperty, B(vm => vm.Query, Avalonia.Data.BindingMode.TwoWay))
         .VisibleWhen((PickGameDialogViewModel vm) => vm.HasSearch);
        DialogLayer.FocusWhenShown(search);

        var list = new ListBox
        {
            Height = 260,
            Background = Palette.Brush(Palette.Surface),
            CornerRadius = Radius.Medium,
            ItemTemplate = Ui.Template<GameChoice>(choice => Ui.Column(0, Ui.Text(choice.Title, "strong", "trim"), Ui.Text(choice.Detail, "caption", "faint"))),
        }.Named("PickList")
         .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Matches))
         .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Selected, Avalonia.Data.BindingMode.TwoWay))
         .VisibleWhen((PickGameDialogViewModel vm) => vm.HasSearch);
        list.DoubleTapped += (_, _) =>
        {
            if (ViewModel?.ConfirmCommand.CanExecute(null) == true)
                ViewModel.ConfirmCommand.Execute(null);
        };
        search.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Down && list.ItemCount > 0)
            {
                list.SelectedIndex = Math.Max(0, list.SelectedIndex);
                list.ContainerFromIndex(list.SelectedIndex)?.Focus();
                e.Handled = true;
            }
        };

        var relationships = new ListBox
        {
            Background = Palette.Brush(Palette.Surface),
            CornerRadius = Radius.Medium,
            ItemTemplate = Ui.Template<RelationshipChoice>(choice => Ui.Text(choice.Label, "wrap")),
        }.Named("PickRelationship")
         .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Relationships))
         .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Relationship, Avalonia.Data.BindingMode.TwoWay))
         .VisibleWhen((PickGameDialogViewModel vm) => vm.HasRelationships);

        var confirm = new Button().Styled("primary").Named("DialogConfirm")
            .Bound(ContentControl.ContentProperty, B(vm => vm.ConfirmLabel))
            .Bound(Button.CommandProperty, B(vm => vm.ConfirmCommand));

        Content = Ui.Column(Space.L,
            DialogLayer.Title<PickGameDialogViewModel>(),
            Ui.Text(null, "muted", "wrap").Bound(TextBlock.TextProperty, B(vm => vm.Prompt)),
            relationships,
            search,
            list,
            Ui.Row(Space.S, confirm, Ui.Button("Cancel", classes: "ghost").Bound(Button.CommandProperty, B(vm => vm.DismissCommand)))
                .Also(row => row.HorizontalAlignment = HorizontalAlignment.Right));
    }
}

internal sealed class DisconnectDialogView : View<DisconnectDialogViewModel>
{
    public DisconnectDialogView()
    {
        var confirm = Ui.Button("Disconnect", classes: "danger").Bound(Button.CommandProperty, B(vm => vm.ConfirmCommand)).Named("DialogConfirm");
        Content = Ui.Column(Space.L,
            DialogLayer.Title<DisconnectDialogViewModel>(),
            Ui.Text("Syncing stops. Games already in your library stay unless you choose to remove them.", "muted", "wrap"),
            new CheckBox { Content = Ui.Column(0, Ui.Text("Forget the API key", "strong"), Ui.Text("Removes it from Windows Credential Manager.", "caption")) }
                .Bound(ToggleButton.IsCheckedProperty, B(vm => vm.RemoveKey, Avalonia.Data.BindingMode.TwoWay)),
            new CheckBox { Content = Ui.Column(0, Ui.Text("Remove Steam games from the library", "strong"), Ui.Text("Deletes every copy Steam reported, and games left with no copies. Cannot be undone.", "caption", "wrap")) }
                .Bound(ToggleButton.IsCheckedProperty, B(vm => vm.RemoveData, Avalonia.Data.BindingMode.TwoWay)),
            Ui.Row(Space.S, confirm, Ui.Button("Cancel", classes: "ghost").Bound(Button.CommandProperty, B(vm => vm.DismissCommand)))
                .Also(row => row.HorizontalAlignment = HorizontalAlignment.Right));
    }
}
