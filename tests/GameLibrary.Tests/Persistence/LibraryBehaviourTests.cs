using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Tests.Support;
using static GameLibrary.Tests.Support.TestLibrary;

namespace GameLibrary.Tests.Persistence;

public sealed class ReconciliationTests
{
    [Fact]
    public async Task Reconciling_twice_is_idempotent_and_new_games_join_the_backlog()
    {
        await using var library = await CreateAsync();
        var copies = new[] { new ObservedCopy("10", "Counter-Strike", 30, null), new ObservedCopy("20", "Team Fortress Classic", 0, null) };
        await library.ObserveSteamAsync(copies);
        var second = await library.Store.ReconcileAsync(new OwnershipObservation(Platforms.Steam, "1", copies, library.Clock.GetUtcNow(), "{}"), default);

        Assert.Equal(new ReconcileResult(0, 0, 2, 0), second);
        var view = await library.State.RefreshAsync();
        Assert.Equal(2, view.Entries.Count);
        Assert.Equal(2, view.Backlog.Count);
    }

    [Fact]
    public async Task Copies_the_platform_stops_reporting_are_marked_missing_not_deleted()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Free Weekend", 60, null), new ObservedCopy("20", "Kept", 0, null));
        var result = await library.Store.ReconcileAsync(new OwnershipObservation(Platforms.Steam, "1", [new ObservedCopy("20", "Kept", 0, null)], library.Clock.GetUtcNow(), "{}"), default);
        Assert.Equal(1, result.NoLongerReported);

        await library.State.RefreshAsync();
        Assert.True(library.Entry("Free Weekend").Copies.Single().IsMissing);

        await library.ObserveSteamAsync(new ObservedCopy("10", "Free Weekend", 60, null));
        Assert.False(library.Entry("Free Weekend").Copies.Single().IsMissing);
    }

    [Fact]
    public async Task A_title_the_platform_corrects_reaches_the_game_but_a_missing_name_does_not()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Steam app 10", 0, null));
        await library.ObserveSteamAsync(new ObservedCopy("10", "Old Name", 0, null));
        Assert.Equal("Old Name", Assert.Single(library.View.Entries).Title);

        await library.ObserveSteamAsync(new ObservedCopy("10", "New Name", 0, null));
        Assert.Equal("New Name", Assert.Single(library.View.Entries).Title);

        await library.ObserveSteamAsync(new ObservedCopy("10", "Steam app 10", 0, null));
        Assert.Equal("New Name", Assert.Single(library.View.Entries).Title);
    }

    [Fact]
    public async Task A_corrected_title_never_replaces_a_merged_or_chosen_one()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Shelf Title"));
        await library.ObserveSteamAsync(new ObservedCopy("10", "Steam Title", 0, null));
        await library.Identity.MergeAsync(library.Entry("Steam Title").Id, library.Entry("Shelf Title").Id);

        await library.ObserveSteamAsync(new ObservedCopy("10", "Renamed", 0, null));
        Assert.Equal("Shelf Title", Assert.Single(library.View.Entries).Title);

        await library.Identity.SplitAsync(new CopyKey(Platforms.Steam, "10"), "My Title");
        await library.ObserveSteamAsync(new ObservedCopy("10", "Renamed Again", 0, null));
        Assert.Equal(["My Title", "Shelf Title"], library.View.Entries.Select(entry => entry.Title).Order());
    }

    [Fact]
    public async Task Playtest_titles_arrive_as_playtests()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("30", "Arc Raiders Playtest", 0, null));
        Assert.Equal(LifecycleState.Playtest, library.Entry("Arc Raiders Playtest").Game.State);
    }

    [Fact]
    public async Task Deleting_platform_data_removes_only_that_platforms_games()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Steam Game", 0, null));
        await library.AddManualAsync(Manual("Shelf Game"));
        await library.Store.DeletePlatformDataAsync(Platforms.Steam, default);
        var view = await library.State.RefreshAsync();
        Assert.Equal("Shelf Game", Assert.Single(view.Entries).Title);
    }
}

public sealed class CurationTests
{
    [Fact]
    public async Task Purgatory_hides_a_game_from_everything_ordinary_and_can_be_undone()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Hades"), Manual("Hades II", productId: "hades-2"));
        var hades = library.Entry("Hades").Id;

        var change = await library.Curation.SendToPurgatoryAsync([hades]);
        Assert.DoesNotContain(library.View.Active, entry => entry.Id == hades);
        Assert.DoesNotContain(library.View.Backlog, placement => placement.GameId == hades);
        Assert.Contains(library.View.Purgatory, entry => entry.Id == hades);

        await change.Undo!(default);
        Assert.Contains(library.View.Backlog, placement => placement.GameId == hades);
    }

    [Fact]
    public async Task Excluded_games_are_never_identity_candidates()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Celeste", "A", "a"), Manual("Celeste", "B", "b"));
        Assert.Single(library.View.IdentityCandidates);
        await library.Curation.SendToPurgatoryAsync([library.View.Entries[0].Id]);
        Assert.Empty(library.View.IdentityCandidates);
    }

    [Fact]
    public async Task Inference_updates_inferred_states_but_never_the_persons_choices()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("1", "Inferred", 0, null), new ObservedCopy("2", "Chosen", 0, null));
        await library.Curation.SetLifecycleAsync([library.Entry("Chosen").Id], LifecycleState.Abandoned);

        await library.Curation.ApplyInferredLifecyclesAsync();
        Assert.Equal(LifecycleState.Unplayed, library.Entry("Inferred").Game.State);
        Assert.Equal(Provenance.Inferred, library.Entry("Inferred").Game.Lifecycle.Source);
        Assert.Equal(LifecycleState.Abandoned, library.Entry("Chosen").Game.State);
    }

    [Fact]
    public async Task Lifecycle_changes_undo_to_the_exact_previous_state_and_provenance()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("1", "Game", 0, null));
        var before = library.Entry("Game").Game.Lifecycle;
        var change = await library.Curation.SetLifecycleAsync([library.Entry("Game").Id], LifecycleState.Done);
        await change.Undo!(default);
        Assert.Equal(before, library.Entry("Game").Game.Lifecycle);
    }

    [Fact]
    public async Task Pinning_reordering_unpinning_and_removal_preserve_the_calculated_order()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(
            Manual("Playing", state: LifecycleState.Playing),
            Manual("Paused", state: LifecycleState.Paused),
            Manual("Unplayed", state: LifecycleState.Unplayed),
            Manual("Done", state: LifecycleState.Done));
        string[] Order() => [.. library.View.Backlog.Select(placement => library.View[placement.GameId].Title)];
        Assert.Equal(["Playing", "Paused", "Unplayed", "Done"], Order());

        await library.Curation.PinAsync([library.Entry("Done").Id, library.Entry("Unplayed").Id]);
        Assert.Equal(["Done", "Unplayed", "Playing", "Paused"], Order());

        await library.Curation.MovePinnedAsync(library.Entry("Unplayed").Id, 1);
        Assert.Equal(["Unplayed", "Done", "Playing", "Paused"], Order());

        await library.Curation.MovePinnedAsync(library.Entry("Unplayed").Id, 2);
        Assert.Equal(["Done", "Unplayed", "Playing", "Paused"], Order());
        await library.Curation.MovePinnedAsync(library.Entry("Unplayed").Id, 1);

        var removal = await library.Curation.RemoveFromBacklogAsync([library.Entry("Done").Id]);
        Assert.Equal(["Unplayed", "Playing", "Paused"], Order());
        Assert.Equal("Done", Assert.Single(library.View.RemovedFromBacklog).Title);

        await removal.Undo!(default);
        Assert.Equal(["Unplayed", "Done", "Playing", "Paused"], Order());

        await library.Curation.UnpinAsync([library.Entry("Unplayed").Id, library.Entry("Done").Id]);
        Assert.Equal(["Playing", "Paused", "Unplayed", "Done"], Order());
    }

    [Fact]
    public async Task A_superseded_game_sinks_while_its_successor_is_active()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Original", state: LifecycleState.Unplayed), Manual("Remaster", state: LifecycleState.Unplayed), Manual("Other", state: LifecycleState.Unplayed));
        await library.Curation.RelateAsync(library.Entry("Remaster").Id, library.Entry("Original").Id, RelationshipKind.Supersedes);

        Assert.Equal("Original", library.View[library.View.Backlog[^1].GameId].Title);
        Assert.Equal("Superseded by Remaster", Assert.Single(library.Entry("Original").Relationships).Description);
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.Curation.RelateAsync(library.Entry("Original").Id, library.Entry("Remaster").Id, RelationshipKind.Supersedes));
    }
}

public sealed class IdentityTests
{
    [Fact]
    public async Task Merge_combines_copies_keeps_the_stronger_decision_and_undoes_exactly()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Amber Atlas", "Store A", "amber-a", LifecycleState.Abandoned, note: "Keep me"), Manual("Amber Atlas", "Store B", "amber-b"));
        // Both share a title, so pick each by its copy rather than by list position.
        var source = library.View.Entries.Single(entry => entry.Copies.Any(copy => copy.Note == "Keep me"));
        var target = library.View.Entries.Single(entry => entry.Id != source.Id);
        Assert.Equal(MatchConfidence.High, Assert.Single(library.View.IdentityCandidates).Match.Confidence);

        var change = await library.Identity.MergeAsync(source.Id, target.Id);
        var merged = Assert.Single(library.View.Entries);
        Assert.Equal(target.Id, merged.Id);
        Assert.Equal(2, merged.Copies.Count);
        Assert.Equal(source.Game.State, merged.Game.State);
        Assert.Contains(merged.Copies, copy => copy.Note == "Keep me");
        Assert.Empty(library.View.IdentityCandidates);

        await change.Undo!(default);
        Assert.Equal(2, library.View.Entries.Count);
        Assert.Equal(target.Game.Lifecycle, library.View[target.Id].Game.Lifecycle);
        Assert.Equal(source.Copies.Single().Key, library.View[source.Id].Copies.Single().Key);
    }

    [Fact]
    public async Task Merge_carries_relationships_to_the_surviving_game_and_back()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Saga", "A", "a"), Manual("Saga", "B", "b"), Manual("Saga Remastered", "A", "r"));
        var (first, second, remaster) = (library.View.Entries[0].Id, library.View.Entries[1].Id, library.Entry("Saga Remastered").Id);
        await library.Curation.RelateAsync(remaster, first, RelationshipKind.RemasterOf);

        var change = await library.Identity.MergeAsync(first, second);
        Assert.Equal(second, Assert.Single(library.View[remaster].Relationships).Other);

        await change.Undo!(default);
        Assert.Equal(first, Assert.Single(library.View[remaster].Relationships).Other);
    }

    [Fact]
    public async Task Undoing_a_merge_restores_relationships_it_had_to_drop()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Saga", "A", "a"), Manual("Saga", "B", "b"), Manual("Saga Remastered", "A", "r"));
        var (first, second, remaster) = (library.View.Entries[0].Id, library.View.Entries[1].Id, library.Entry("Saga Remastered").Id);
        await library.Curation.RelateAsync(remaster, first, RelationshipKind.RemasterOf);
        await library.Curation.RelateAsync(remaster, second, RelationshipKind.RemasterOf);
        await library.Curation.RelateAsync(first, second, RelationshipKind.EditionOf);
        async Task<GameRelationship[]> Relationships() => [.. (await library.Store.LoadAsync(default)).Relationships.OrderBy(relationship => relationship.Id)];
        var before = await Relationships();

        var change = await library.Identity.MergeAsync(first, second);
        Assert.Single(await Relationships());

        await change.Undo!(default);
        Assert.Equal(before, await Relationships());
    }

    [Fact]
    public async Task Split_separates_one_copy_and_undo_rejoins_it()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Combined", "A", "a"), Manual("Combined", "B", "b", excluded: false));
        await library.Identity.MergeAsync(library.View.Entries[0].Id, library.View.Entries[1].Id);
        var combined = Assert.Single(library.View.Entries);
        var copy = combined.Copies[0].Key;

        var change = await library.Identity.SplitAsync(copy, "Combined (B)");
        Assert.Equal(2, library.View.Entries.Count);
        Assert.Equal(copy, library.Entry("Combined (B)").Copies.Single().Key);

        await change.Undo!(default);
        Assert.Equal(2, Assert.Single(library.View.Entries).Copies.Count);
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.Identity.SplitAsync(new CopyKey("Nowhere", "x"), "x"));
    }

    [Fact]
    public async Task Keep_separate_silences_a_candidate_until_undone()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Twin", "A", "a"), Manual("Twin", "B", "b"));
        var candidate = Assert.Single(library.View.IdentityCandidates);
        var change = await library.Identity.KeepSeparateAsync(candidate.First, candidate.Second);
        Assert.Empty(library.View.IdentityCandidates);
        await change.Undo!(default);
        Assert.Single(library.View.IdentityCandidates);
    }

    [Fact]
    public async Task Merging_a_game_that_was_already_merged_is_refused()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("X", "A", "a"), Manual("X", "B", "b"));
        var (first, second) = (library.View.Entries[0].Id, library.View.Entries[1].Id);
        await library.Identity.MergeAsync(first, second);
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.Identity.MergeAsync(first, second));
    }
}

public sealed class ManualImportTests
{
    [Fact]
    public async Task Every_problem_in_a_file_is_reported_and_nothing_is_written()
    {
        await using var library = await CreateAsync();
        var preview = await library.Import.PreviewAsync("""
            { "version": 1, "games": [
              { "title": "Good", "platform": "Shelf", "ownership": "Owned", "state": "Playing", "excluded": false },
              { "title": "", "platform": "Shelf", "ownership": "Owned", "state": "Playing", "excluded": false },
              { "title": "Bad enum", "platform": "Shelf", "ownership": "Stolen", "state": "1", "excluded": false },
              { "title": "Missing" },
              3
            ]}
            """);
        Assert.False(preview.CanCommit);
        Assert.Equal([2, 3, 3, 4, 5], preview.Problems.Select(problem => problem.Record));
        await Assert.ThrowsAsync<InvalidOperationException>(() => library.Import.CommitAsync(preview));
        Assert.Empty((await library.State.RefreshAsync()).Entries);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "version": 2, "games": [] }""")]
    [InlineData("""{ "version": 1, "games": [] }""")]
    [InlineData("""{ "version": 1 }""")]
    public async Task Malformed_documents_are_rejected_with_a_reason(string json)
    {
        await using var library = await CreateAsync();
        var preview = await library.Import.PreviewAsync(json);
        Assert.False(preview.CanCommit);
        Assert.NotEmpty(Assert.Single(preview.Problems).Message);
    }

    [Fact]
    public async Task Platform_facts_cannot_be_overwritten_by_an_import()
    {
        await using var library = await CreateAsync();
        await library.ObserveSteamAsync(new ObservedCopy("10", "Counter-Strike", 30, null));
        var preview = await library.Import.PreviewAsync([Manual("Counter-Strike", "Steam", "10", minutes: 9999)]);
        Assert.Equal(ImportAction.Reject, Assert.Single(preview.Outcomes).Action);
    }

    [Fact]
    public async Task Reimporting_updates_manual_copies_and_follows_note_semantics()
    {
        await using var library = await CreateAsync();
        await library.AddManualAsync(Manual("Shelf", note: "First"));
        var update = await library.Import.PreviewAsync([Manual("Shelf", state: LifecycleState.Done, minutes: 120)]);
        Assert.Equal(ImportAction.Update, Assert.Single(update.Outcomes).Action);
        await library.Import.CommitAsync(update);
        Assert.Equal("First", library.Entry("Shelf").Copies.Single().Note);
        Assert.Equal(LifecycleState.Done, library.Entry("Shelf").Game.State);
        Assert.Equal(120, library.Entry("Shelf").PlaytimeMinutes);

        await library.AddManualAsync(Manual("Shelf", note: ""));
        Assert.Null(library.Entry("Shelf").Copies.Single().Note);
    }

    [Fact]
    public async Task Duplicate_products_within_one_file_are_rejected()
    {
        await using var library = await CreateAsync();
        var preview = await library.Import.PreviewAsync([Manual("A", productId: "same"), Manual("B", productId: "same")]);
        Assert.Equal(2, Assert.Single(preview.Problems).Record);
    }

    [Fact]
    public async Task The_shipped_fixture_imports_cleanly()
    {
        await using var library = await CreateAsync();
        var preview = await library.Import.PreviewAsync(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "ui-library.json")));
        Assert.True(preview.CanCommit);
        await library.Import.CommitAsync(preview);
        Assert.NotEmpty(library.View.IdentityCandidates);
        Assert.NotEmpty(library.View.Purgatory);
    }
}
