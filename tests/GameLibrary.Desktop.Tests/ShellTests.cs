using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>The window as a person meets it: opening, navigating, notifications, undo, and preferences.</summary>
public sealed class ShellTests
{
    [AvaloniaFact]
    public async Task Opening_an_empty_library_never_touches_the_network_and_explains_what_to_do()
    {
        await using var session = await UiSession.OpenAsync(seed: false);

        Assert.Equal(0, session.Network.Requests);
        Assert.True(session.Shows("Your library is empty. Connect Steam or add games in Connections to begin."));
        Assert.Equal(0, session.Shell.Navigation.Single(item => item.Page == Destination.Duplicates).Badge);
    }

    [AvaloniaFact]
    public async Task Keyboard_shortcuts_move_between_pages()
    {
        await using var session = await UiSession.OpenAsync(seed: false);

        session.Window.KeyPress(Key.D3, RawInputModifiers.Control, PhysicalKey.Digit3, "3");
        await session.SettleAsync();
        Assert.IsType<Features.Backlog.BacklogViewModel>(session.Shell.CurrentPage);
        Assert.True(session.Shell.Navigation.Single(item => item.Page == Destination.Backlog).IsSelected);

        session.Window.KeyPress(Key.D7, RawInputModifiers.Control, PhysicalKey.Digit7, "7");
        await session.SettleAsync();
        Assert.IsType<Features.Settings.SettingsViewModel>(session.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task A_change_offers_undo_and_ctrl_z_takes_it_back()
    {
        await using var session = await UiSession.OpenAsync();
        var game = session.Game("Echoes of Amaranth");
        session.Shell.Library!.Reveal(game);
        await session.SettleAsync(() => session.Shell.Library.HasDetail);

        await session.Shell.Library.Detail!.Lifecycle.Single(option => option.State == LifecycleState.Abandoned).Choose.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.View[game].Game.State == LifecycleState.Abandoned);
        var toast = Assert.Single(session.Workspace.Notifications.Items);
        Assert.True(toast.CanUndo);
        Assert.Equal(Provenance.User, session.Workspace.View[game].Game.Lifecycle.Source);

        session.Window.KeyPress(Key.Z, RawInputModifiers.Control, PhysicalKey.Z, "z");
        await session.SettleAsync(() => session.Workspace.View[game].Game.State == LifecycleState.Paused);
        Assert.Equal(Provenance.Inferred, session.Workspace.View[game].Game.Lifecycle.Source);
        Assert.Contains(session.Workspace.Notifications.Items, item => item.Message.StartsWith("Undone", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Clicking_a_cover_selects_it_and_opens_its_detail()
    {
        await using var session = await UiSession.OpenAsync();
        var card = session.All<GameCardView>().First(view => (view.DataContext as GameCardViewModel)?.Title == "Cinder Accord");
        var centre = card.TranslatePoint(new Point(card.Bounds.Width / 2, card.Bounds.Height / 3), session.Window)!.Value;

        session.Window.MouseDown(centre, MouseButton.Left);
        session.Window.MouseUp(centre, MouseButton.Left);
        await session.SettleAsync(() => session.Shell.Library!.HasDetail);

        Assert.Equal("Cinder Accord", session.Shell.Library!.Detail!.Title);
        Assert.Equal("Cinder Accord", session.Find<TextBlock>("DetailTitle").Text);
    }

    [AvaloniaFact]
    public async Task The_detail_pane_closes_by_button_by_escape_and_by_clicking_empty_space()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;
        var cards = session.All<GameCardView>().OrderBy(card => card.TranslatePoint(default, session.Window)!.Value.Y)
            .ThenBy(card => card.TranslatePoint(default, session.Window)!.Value.X).ToList();
        Point At(Control control, double x, double y) => control.TranslatePoint(new Point(x, y), session.Window)!.Value;
        void Click(Point point)
        {
            session.Window.MouseDown(point, MouseButton.Left);
            session.Window.MouseUp(point, MouseButton.Left);
        }
        async Task OpenFirst()
        {
            Click(At(cards[0], cards[0].Bounds.Width / 2, cards[0].Bounds.Height / 3));
            await session.SettleAsync(() => library.HasDetail);
        }

        await OpenFirst();
        var close = session.Find<Button>("ClosePane");
        Click(At(close, close.Bounds.Width / 2, close.Bounds.Height / 2));
        await session.SettleAsync(() => !library.HasPane);
        Assert.True(session.Find<ScrollViewer>("LibraryOverview").IsEffectivelyVisible);

        await OpenFirst();
        session.Find<Button>("ClosePane").Focus();
        session.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await session.SettleAsync(() => !library.HasPane);

        await OpenFirst();
        var gap = At(cards[0], cards[0].Bounds.Width + 9, cards[0].Bounds.Height / 2);
        Click(gap);
        await session.SettleAsync(() => !library.HasPane);
    }

    [AvaloniaFact]
    public async Task Selecting_and_dismissing_never_moves_the_cards()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;
        Dictionary<string, Point> Positions() => session.All<GameCardView>()
            .ToDictionary(card => ((GameCardViewModel)card.DataContext!).Title + card.GetHashCode(), card => card.TranslatePoint(default, session.Window)!.Value);
        // The cards are dealt in as the page opens, so first they must all have arrived.
        await session.SettleAsync(() => session.All<GameCardView>().All(card => card.RenderTransform!.Value == Matrix.Identity));
        var before = Positions();

        library.Select(library.Items[0], SelectionGesture.Replace);
        await session.SettleAsync(() => library.HasDetail);
        Assert.Equal(before, Positions());

        library.Select(library.Items[1], SelectionGesture.Toggle);
        await session.SettleAsync(() => library.HasBulk);
        Assert.Equal(before, Positions());

        library.ClearSelection();
        await session.SettleAsync(() => !library.HasPane);
        Assert.Equal(before, Positions());
    }

    [AvaloniaFact]
    public async Task Ctrl_click_builds_a_selection_with_bulk_actions()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;
        var first = library.Items.Single(card => card.Title == "Brasslight");
        var second = library.Items.Single(card => card.Title == "Cobalt Wake");

        library.Select(first, SelectionGesture.Replace);
        library.Select(second, SelectionGesture.Toggle);
        await session.SettleAsync(() => library.HasBulk);
        Assert.Equal("2 games selected", library.Bulk!.Heading);

        await library.Bulk.SendToPurgatoryCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.View.Purgatory.Count() == 3);
        Assert.DoesNotContain(library.Items, card => card.Title is "Brasslight" or "Cobalt Wake");
        Assert.False(library.HasPane);
    }

    [AvaloniaFact]
    public async Task Search_and_lifecycle_filters_narrow_the_grid()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;

        library.Search = "vesper";
        await session.SettleAsync();
        Assert.Equal(["Vesper Unbound", "Vesper Unbound: Definitive Edition"], library.Items.Select(card => card.Title));
        Assert.Equal("2 of 30 games", library.Summary);

        library.Search = string.Empty;
        library.FilterBy(library.StateFilters.Single(filter => filter.State == LifecycleState.Playing));
        await session.SettleAsync();
        Assert.All(library.Items, card => Assert.Equal(LifecycleState.Playing, card.State));
        Assert.NotEmpty(library.Items);
    }

    [AvaloniaFact]
    public async Task Purgatory_holds_set_aside_games_until_they_are_restored()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;

        library.ShowScopeCommand.Execute(LibraryScope.Purgatory);
        await session.SettleAsync();
        var card = Assert.Single(library.Items);
        Assert.Equal("Thornwick", card.Title);

        library.Select(card, SelectionGesture.Replace);
        await session.SettleAsync(() => library.HasDetail);
        await library.Detail!.RestoreFromPurgatoryCommand.ExecuteAsync(null);
        await session.SettleAsync(() => library.IsEmpty);
        Assert.Contains(session.Workspace.View.Active, entry => entry.Title == "Thornwick");
    }

    [AvaloniaFact]
    public async Task Choosing_reduced_motion_applies_at_once_and_is_remembered()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        await session.GoAsync(Destination.Settings);
        var settings = session.Shell.Settings!;

        await settings.MotionOptions.Single(option => option.Preference == MotionPreference.Reduced).ChooseCommand.ExecuteAsync(null);
        await session.SettleAsync();

        Assert.False(Motion.IsEnabled);
        Assert.Equal(MotionPreference.Reduced, (await session.Services.Settings.LoadAsync(CancellationToken.None)).Motion);
        Motion.Preference = MotionPreference.System;
    }

    [AvaloniaFact]
    public async Task Escape_closes_a_dialog_without_an_answer()
    {
        await using var session = await UiSession.OpenAsync();
        session.Shell.Library!.Reveal(session.Game("Hollowmere"));
        await session.SettleAsync(() => session.Shell.Library.HasDetail);

        var merging = session.Shell.Library.Detail!.MergeIntoCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.Dialogs.Current is not null);
        Assert.True(session.Find<Border>("Dialog").IsEffectivelyVisible);
        await session.CaptureAsync("08-dialog-merge");

        session.Find<TextBox>("PickSearch").Focus();
        session.Window.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
        await session.SettleAsync(() => session.Workspace.Dialogs.Current is null);
        await merging;
        Assert.True(session.Shell.Library.HasDetail, "Escape in a dialog closes only the dialog.");
        Assert.Equal(31, session.Workspace.View.Entries.Count);
    }
}
