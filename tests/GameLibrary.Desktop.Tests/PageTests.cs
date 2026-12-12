using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Features.Backlog;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>Each page's decisions, made through its view models and checked against the library.</summary>
public sealed class PageTests
{
    [AvaloniaFact]
    public async Task The_backlog_puts_pins_first_and_explains_the_rest()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Backlog);
        var backlog = session.Shell.Backlog!;

        Assert.Equal("Gloamwood", backlog.Top!.Title);
        Assert.True(backlog.Rows[0].IsPinned);
        Assert.Equal("Pinned · 1", backlog.Rows[0].Header);
        var calculated = backlog.Rows.Where(row => row.IsCalculated).ToList();
        Assert.All(calculated, row => Assert.NotEmpty(row.Reasons));
        Assert.Equal(calculated.Select(row => int.Parse(row.Rank, System.Globalization.CultureInfo.CurrentCulture)).Order(), calculated.Select(row => int.Parse(row.Rank, System.Globalization.CultureInfo.CurrentCulture)));
        Assert.True(session.Find<Border>("BacklogHero").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Pinned_games_can_be_reordered_and_removed_games_restored()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Backlog);
        var backlog = session.Shell.Backlog!;

        await backlog.Rows.Single(row => row.Title == "Cinder Accord").PinCommand.ExecuteAsync(null);
        await session.SettleAsync(() => backlog.Rows.Count(row => row.IsPinned) == 2);
        await backlog.Rows.Single(row => row.Title == "Cinder Accord").MoveUpCommand.ExecuteAsync(null);
        await session.SettleAsync(() => backlog.Rows[0].Title == "Cinder Accord");
        Assert.Equal("Gloamwood", backlog.Rows[1].Title);

        await backlog.Rows.Single(row => row.Title == "Saltmarsh Requiem").RemoveCommand.ExecuteAsync(null);
        await session.SettleAsync(() => backlog.HasRemoved);
        Assert.DoesNotContain(backlog.Rows, row => row.Title == "Saltmarsh Requiem");

        backlog.ShowRemoved = true;
        await session.SettleAsync();
        var removed = backlog.Rows.Single(row => row.Title == "Saltmarsh Requiem");
        Assert.Equal(BacklogSection.Removed, removed.Section);
        await removed.RestoreCommand.ExecuteAsync(null);
        await session.SettleAsync(() => backlog.Rows.Single(row => row.Title == "Saltmarsh Requiem").IsCalculated);
    }

    [AvaloniaFact]
    public async Task Merging_duplicates_combines_copies_and_can_be_undone_from_history()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Duplicates);
        var duplicates = session.Shell.Duplicates!;
        Assert.Equal(2, duplicates.Candidates.Count);

        var kestrel = duplicates.Candidates.Single(candidate => candidate.First.Title == "Kestrel Run");
        Assert.True(kestrel.SameTitle);
        await kestrel.MergeIntoFirstCommand.ExecuteAsync(null);
        await session.SettleAsync(() => duplicates.Candidates.Count == 1);

        var merged = session.Workspace.View.Entries.Single(entry => entry.Title == "Kestrel Run");
        Assert.Equal(2, merged.Copies.Count);
        Assert.Equal(1, session.Shell.Navigation.Single(item => item.Page == Destination.Duplicates).Badge);
        var decision = Assert.Single(duplicates.History);
        Assert.True(decision.CanUndo);

        await decision.UndoCommand.ExecuteAsync(null);
        await session.SettleAsync(() => duplicates.Candidates.Count == 2);
        Assert.Equal(2, session.Workspace.View.Entries.Count(entry => entry.Title == "Kestrel Run"));
        Assert.True(duplicates.History[0].IsReverted);
    }

    [AvaloniaFact]
    public async Task Keeping_a_pair_separate_stops_suggesting_it()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Duplicates);
        var duplicates = session.Shell.Duplicates!;

        await duplicates.Candidates.Single(candidate => candidate.First.Title.StartsWith("Vesper", StringComparison.Ordinal)).KeepSeparateCommand.ExecuteAsync(null);
        await session.SettleAsync(() => duplicates.Candidates.Count == 1);
        Assert.Equal("Kept separate", duplicates.History[0].Kind);
    }

    [AvaloniaFact]
    public async Task Merging_from_the_detail_pane_goes_through_the_picker()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;
        library.Reveal(session.Game("Vesper Unbound"));
        await session.SettleAsync(() => library.HasDetail);

        var merging = library.Detail!.MergeIntoCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.Dialogs.Current is PickGameDialogViewModel);
        var picker = (PickGameDialogViewModel)session.Workspace.Dialogs.Current!;
        picker.Query = "definitive";
        await session.SettleAsync();
        picker.Selected = Assert.Single(picker.Matches);
        picker.ConfirmCommand.Execute(null);
        await merging;
        await session.SettleAsync(() => session.Workspace.View.Entries.Count == 30);

        var survivor = session.Workspace.View.Entries.Single(entry => entry.Title == "Vesper Unbound: Definitive Edition");
        Assert.Equal(2, survivor.Copies.Count);
    }

    [AvaloniaFact]
    public async Task Relating_games_records_the_relationship_from_either_side()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;
        library.Reveal(session.Game("Pale Meridian II"));
        await session.SettleAsync(() => library.HasDetail);

        var relating = library.Detail!.RelateCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.Dialogs.Current is PickGameDialogViewModel);
        var picker = (PickGameDialogViewModel)session.Workspace.Dialogs.Current!;
        picker.Relationship = picker.Relationships.Single(choice => choice.Kind == RelationshipKind.Supersedes && choice.CurrentIsFrom);
        picker.Query = "pale meridian";
        await session.SettleAsync();
        picker.Selected = picker.Matches.Single(choice => choice.Title == "Pale Meridian");
        picker.ConfirmCommand.Execute(null);
        await relating;

        await session.SettleAsync(() => library.Detail?.HasRelated == true);
        Assert.Equal("Supersedes Pale Meridian", library.Detail!.Related.Single().Description);
        var original = session.Workspace.View.Entries.Single(entry => entry.Title == "Pale Meridian");
        Assert.Contains(original.Placement!.Score.Contributions, line => line.Points < 0 && line.Reason.Contains("superseding", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Adding_a_game_by_hand_puts_it_in_the_library()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;

        connections.ManualTitle = "Lighthouse Keeper";
        connections.ManualPlatform = "itch.io";
        connections.ManualHours = "3.5";
        Assert.True(connections.AddGameCommand.CanExecute(null));
        await connections.AddGameCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.View.Entries.Any(entry => entry.Title == "Lighthouse Keeper"));

        var added = session.Workspace.View.Entries.Single(entry => entry.Title == "Lighthouse Keeper");
        Assert.Equal(210, added.PlaytimeMinutes);
        Assert.Equal(string.Empty, connections.ManualTitle);
        Assert.True(connections.HasLastAdded);
    }

    [AvaloniaFact]
    public async Task Hours_that_are_not_a_number_are_explained_rather_than_saved()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        var connections = session.Shell.Connections!;
        connections.ManualTitle = "Lighthouse Keeper";
        connections.ManualPlatform = "itch.io";
        connections.ManualHours = "lots";

        await connections.AddGameCommand.ExecuteAsync(null);

        Assert.Equal("Hours played should be a number, such as 12 or 3.5.", connections.ManualError);
        Assert.Empty(session.Workspace.View.Entries);
    }

    [AvaloniaFact]
    public async Task An_import_is_previewed_and_only_written_when_it_is_valid()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;

        connections.ImportText = """{ "version": 1, "games": [ { "title": "", "platform": "GOG", "ownership": "Owned", "state": "Unplayed", "excluded": false } ] }""";
        await connections.PreviewImportCommand.ExecuteAsync(null);
        Assert.False(connections.CanCommitImport);
        Assert.Contains(connections.PreviewLines, line => line.IsProblem);
        Assert.Empty(session.Workspace.View.Entries);

        connections.ImportText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "ui-library.json"));
        await connections.PreviewImportCommand.ExecuteAsync(null);
        Assert.True(connections.CanCommitImport);
        await session.SettleAsync();
        session.Find<Control>("ImportPreview").BringIntoView();
        await session.CaptureAsync("09-import-preview");
        await connections.CommitImportCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.View.Entries.Count > 0);
        Assert.Contains(session.Workspace.View.Entries, entry => entry.Title == "Boreal Echo");
        Assert.Equal(string.Empty, connections.ImportText);
    }

    [AvaloniaFact]
    public async Task A_rejected_steam_key_is_explained_and_never_saved()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;
        session.Steam.RejectKey = "WRONG-KEY";

        connections.Profile = "https://steamcommunity.com/id/synthetic";
        connections.ApiKey = "WRONG-KEY";
        Assert.False(connections.ConnectSteamCommand.CanExecute(null));
        connections.AcceptedTerms = true;
        await connections.ConnectSteamCommand.ExecuteAsync(null);

        Assert.Equal("Steam rejected that API key. Check that you copied the whole key.", connections.SetupError);
        Assert.Null(await session.Services.Vault.GetAsync(Application.Ports.SteamConnection.KeyReference, CancellationToken.None));
        Assert.False(connections.IsSteamConnected);
    }

    [AvaloniaFact]
    public async Task Connecting_steam_syncs_the_library()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;

        connections.Profile = "https://steamcommunity.com/id/synthetic";
        connections.ApiKey = "SYNTHETIC-KEY";
        connections.AcceptedTerms = true;
        await connections.ConnectSteamCommand.ExecuteAsync(null);
        await session.SettleAsync(() => session.Workspace.View.Entries.Count == SyntheticLibrary.Steam.Count && !connections.IsSyncing);

        Assert.True(connections.IsSteamConnected);
        Assert.Equal("Synced just now", connections.SteamHeadline);
        Assert.Equal(string.Empty, connections.ApiKey);
        Assert.Contains(session.Workspace.View.Entries, entry => entry.Title == "Gloamwood" && entry.BestAchievements is { Unlocked: 70 });
    }

    [AvaloniaFact]
    public async Task Fetching_covers_shows_progress_then_its_outcome()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Settings);
        var settings = session.Shell.Settings!;

        await settings.FetchCoversCommand.ExecuteAsync(null);
        await session.SettleAsync(() => !settings.IsFetchingCovers && settings.CoverStatus is { Length: > 0 });

        Assert.True(session.Find<TextBlock>("CoverStatus").IsEffectivelyVisible);
        Assert.Contains(session.Workspace.Notifications.Items, toast => toast.Message == settings.CoverStatus);
        Assert.True(settings.FetchCoversCommand.CanExecute(null));
        await session.CaptureAsync("10-settings-covers");
    }

    [AvaloniaFact]
    public async Task The_detail_pane_places_a_game_on_six_scales_and_explains_why()
    {
        await using var session = await UiSession.OpenAsync();
        var game = session.Game("Cinder Accord");
        session.Shell.Library!.Reveal(game);
        await session.SettleAsync(() => session.Shell.Library.HasDetail);
        var detail = session.Shell.Library.Detail!;

        Assert.Equal(6, session.All<ScaleView>().Count());
        var intensity = detail.Scales.Single(scale => scale.Trait == Trait.Intensity);
        Assert.False(intensity.IsGuess);
        Assert.True(intensity.Position > 0.6, $"Intensity was {intensity.Position:0.00}");
        Assert.Contains(intensity.Reasons, reason => reason.Description == "Tagged Souls-like");
        var source = Assert.Single(detail.Sources);
        Assert.Equal("Steam", source.Name);
        Assert.Equal(new Uri("https://store.steampowered.com/app/9009/"), source.Reference);

        var undescribed = session.Workspace.View[session.Game("Rook & Ruin")];
        Assert.Empty(undescribed.Evidence);
        Assert.Contains(undescribed.Traits, trait => trait.IsLowConfidence);

        var scales = session.Find<ItemsControl>("Scales");
        var pane = scales.FindAncestorOfType<ScrollViewer>()!;
        pane.Offset = new Avalonia.Vector(0, scales.TranslatePoint(default, (Avalonia.Visual)pane.Content!)!.Value.Y - 120);
        await session.SettleAsync();
        await session.CaptureAsync("11-library-detail-scales");
    }

    [AvaloniaFact]
    public async Task A_correction_outranks_research_survives_it_and_can_be_undone_or_reset()
    {
        await using var session = await UiSession.OpenAsync();
        var game = session.Game("Cinder Accord");
        session.Shell.Library!.Reveal(game);
        await session.SettleAsync(() => session.Shell.Library.HasDetail);
        ScaleViewModel Thinking() => session.Shell.Library.Detail!.Scales.Single(scale => scale.Trait == Trait.Thinking);
        var researched = Thinking().Position;

        Thinking().EditCommand.Execute(null);
        await session.SettleAsync(() => session.Find<Slider>("ScaleSlider").IsEffectivelyVisible);
        Thinking().Draft = 90;
        var slider = session.Find<Slider>("ScaleSlider");
        var pane = slider.FindAncestorOfType<ScrollViewer>()!;
        pane.Offset = new Vector(0, slider.TranslatePoint(default, (Visual)pane.Content!)!.Value.Y - 300);
        await session.SettleAsync();
        await session.CaptureAsync("12-library-detail-correcting");
        await Thinking().SaveCommand.ExecuteAsync(null);
        await session.SettleAsync(() => Thinking().IsCorrected);
        Assert.Equal(0.9, Thinking().Position, 3);
        Assert.Equal("Your correction", Thinking().Certainty);
        Assert.Equal(0.9, session.Workspace.View[game].Trait(Trait.Thinking).Override);

        // Research again: the correction stays, and the researched value underneath is kept apart from it.
        await session.Services.Research.RunAsync();
        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => !Thinking().IsCorrected);
        Assert.Equal(researched, Thinking().Position, 3);

        Thinking().EditCommand.Execute(null);
        Thinking().Draft = 20;
        await Thinking().SaveCommand.ExecuteAsync(null);
        await session.SettleAsync(() => Thinking().IsCorrected);
        Thinking().EditCommand.Execute(null);
        await session.SettleAsync(() => session.Find<Button>("ResetScale").IsEffectivelyVisible);
        await Thinking().ResetCommand.ExecuteAsync(null);
        await session.SettleAsync(() => !Thinking().IsCorrected);
        Assert.Null(session.Workspace.View[game].Trait(Trait.Thinking).Override);
    }

    [AvaloniaFact]
    public async Task The_library_overview_reports_research_readiness_and_researches_on_request()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;

        Assert.StartsWith($"{SyntheticLibrary.Tags.Count} of ", library.Readiness, StringComparison.Ordinal);
        Assert.True(session.Find<TextBlock>("Readiness").IsEffectivelyVisible);

        var requests = session.Network.Requests;
        await library.ResearchNowCommand.ExecuteAsync(null);
        await session.SettleAsync(() => !library.IsResearching && library.ResearchStatus is { Length: > 0 });
        Assert.Equal("Every game is up to date.", library.ResearchStatus);
        Assert.True(library.ResearchNowCommand.CanExecute(null));
        Assert.Equal(requests, session.Network.Requests);
    }

    [AvaloniaFact]
    public async Task Igdb_is_connected_with_checked_credentials_and_disconnecting_forgets_them()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Connections);
        var connections = session.Shell.Connections!;
        await connections.LoadAsync();
        await session.SettleAsync(() => connections.IgdbHeadline == "Not connected");
        Assert.True(session.Find<Border>("IgdbCard").IsEffectivelyVisible);
        Assert.False(connections.ConnectIgdbCommand.CanExecute(null));

        connections.IgdbClientId = "synthetic-client-7f3a";
        connections.IgdbSecret = "wrong";
        connections.AcceptedIgdbTerms = true;
        await connections.ConnectIgdbCommand.ExecuteAsync(null);
        await session.SettleAsync(() => connections.IgdbError is not null);
        Assert.StartsWith("Twitch rejected", connections.IgdbError, StringComparison.Ordinal);
        Assert.False(connections.IsIgdbConnected);

        connections.IgdbSecret = "synthetic-secret";
        await connections.ConnectIgdbCommand.ExecuteAsync(null);
        await session.SettleAsync(() => connections.IsIgdbConnected);
        Assert.Equal("Connected with client ID …7f3a", connections.IgdbHeadline);
        Assert.Equal(string.Empty, connections.IgdbSecret);
        Assert.Equal("synthetic-secret", await session.Services.Vault.GetAsync(Application.Research.IgdbCredentials.SecretReference, default));
        var card = session.Find<Border>("IgdbCard");
        card.BringIntoView();
        await session.SettleAsync();
        await session.CaptureAsync("13-connections-igdb");

        await connections.DisconnectIgdbCommand.ExecuteAsync(null);
        await session.SettleAsync(() => !connections.IsIgdbConnected);
        Assert.Null(await session.Services.Vault.GetAsync(Application.Research.IgdbCredentials.SecretReference, default));
    }
}
