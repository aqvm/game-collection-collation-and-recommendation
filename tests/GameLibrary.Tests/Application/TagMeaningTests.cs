using GameLibrary.Application.Ports;
using GameLibrary.Application.Tags;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;
using GameLibrary.Infrastructure.Persistence;
using GameLibrary.Tests.Support;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Tests.Application;

/// <summary>What tags mean to a person: changing one moves every game that carries it, and nothing they said is ever lost.</summary>
public sealed class TagMeaningTests
{
    private static async Task<TestLibrary> LibraryAsync(params (string Title, string[] Tags)[] games)
    {
        var library = await TestLibrary.CreateAsync();
        await library.ObserveSteamAsync([.. games.Select((game, index) => new ObservedCopy($"{index + 10}", game.Title, 0, null))]);
        await library.Store.SaveResearchAsync(
            [.. games.Select(game => new GameEvidence(library.Entry(game.Title).Id, EvidenceSource.SteamTags, library.Clock.GetUtcNow(), [.. game.Tags.Select(tag => new WeightedTag(tag, 1))]))],
            [], default);
        await library.State.RefreshAsync();
        return library;
    }

    private static Dictionary<Trait, PersonalMeaning?> Says(Trait trait, double? pull) => new() { [trait] = new PersonalMeaning(pull) };

    private static TraitAssessment Thinking(TestLibrary library, string title) => library.Entry(title).Trait(Trait.Thinking);

    [Fact]
    public async Task A_personal_meaning_moves_every_game_with_the_tag_says_so_and_can_be_undone()
    {
        await using var library = await LibraryAsync(("Orrery", ["Strategy"]), ("Tarn", ["Strategy", "Puzzle"]), ("Skiff", ["Arcade"]));
        var before = library.View.Entries.ToDictionary(entry => entry.Title, entry => entry.Trait(Trait.Thinking).Value);

        var change = await library.Tags.SetAsync("strategy", Says(Trait.Thinking, 0.9));

        Assert.Equal(0.9, Thinking(library, "Orrery").Value, 3);
        Assert.True(Thinking(library, "Tarn").Value > before["Tarn"]);
        Assert.Equal(before["Skiff"], Thinking(library, "Skiff").Value);
        var reason = Assert.Single(Thinking(library, "Orrery").Reasons);
        Assert.Equal(("Strategy", true), (reason.Tag, reason.IsPersonal));
        Assert.False(Thinking(library, "Tarn").Reasons.Single(item => item.Tag == "Puzzle").IsPersonal);
        Assert.Contains("2 games moved", change.Description, StringComparison.Ordinal);

        await change.Undo!(default);

        Assert.Equal(before, library.View.Entries.ToDictionary(entry => entry.Title, entry => entry.Trait(Trait.Thinking).Value));
        Assert.False(Assert.Single(Thinking(library, "Orrery").Reasons).IsPersonal);
    }

    [Fact]
    public async Task A_correction_to_one_game_beats_a_personal_meaning_which_beats_the_default()
    {
        await using var library = await LibraryAsync(("Orrery", ["Strategy"]), ("Tarn", ["Strategy"]));
        await library.Store.SetTraitOverrideAsync(library.Entry("Orrery").Id, Trait.Thinking, 0.4, library.Clock.GetUtcNow(), default);
        await library.State.RefreshAsync();

        var preview = TagMeaningService.Preview(library.View, "Strategy", Says(Trait.Thinking, 0.9));
        Assert.Equal((1, 1, 1), (preview.Games, preview.ChangingSides, preview.HeldByCorrection));
        Assert.Equal("Tarn", Assert.Single(preview.Moves).Title);

        await library.Tags.SetAsync("Strategy", Says(Trait.Thinking, 0.9));

        Assert.Equal(0.4, Thinking(library, "Orrery").Effective);
        Assert.Equal(0.9, Thinking(library, "Tarn").Effective, 3);
    }

    [Fact]
    public async Task A_preview_matches_what_saving_then_does_and_saves_nothing_itself()
    {
        await using var library = await LibraryAsync(("Orrery", ["Strategy", "Arcade"]), ("Tarn", ["Strategy"]), ("Skiff", ["Arcade"]));
        var changes = new Dictionary<Trait, PersonalMeaning?> { [Trait.Thinking] = new PersonalMeaning(0.9), [Trait.Session] = new PersonalMeaning(0.9) };

        var preview = TagMeaningService.Preview(library.View, "Strategy", changes);
        Assert.Null(library.View.Meanings.Find("Strategy", Trait.Thinking));
        await library.Tags.SetAsync("Strategy", changes);

        Assert.Equal(4, preview.Moves.Count);
        Assert.All(preview.Moves, move => Assert.Equal(library.View[move.Game].Trait(move.Trait).Value, move.To, 6));
    }

    [Fact]
    public async Task A_tag_can_be_told_to_say_nothing_and_then_returned_to_the_default()
    {
        await using var library = await LibraryAsync(("Orrery", ["Strategy"]));

        await library.Tags.SetAsync("Strategy", Says(Trait.Thinking, null));
        Assert.Empty(Thinking(library, "Orrery").Reasons);
        Assert.Equal(0, Thinking(library, "Orrery").Confidence);

        var reset = await library.Tags.SetAsync("Strategy", new Dictionary<Trait, PersonalMeaning?> { [Trait.Thinking] = null });
        Assert.Equal(TraitPolicy.DefaultMeaning("Strategy", Trait.Thinking), Thinking(library, "Orrery").Value);

        await reset.Undo!(default);
        Assert.Equal(new PersonalMeaning(null), library.View.Meanings.Find("Strategy", Trait.Thinking));
    }

    [Fact]
    public async Task A_tag_the_app_knows_nothing_about_can_be_given_a_meaning()
    {
        await using var library = await LibraryAsync(("Orrery", ["Clockwork"]), ("Tarn", ["Clockwork", "Strategy"]), ("Skiff", ["Strategy"]));
        Assert.True(TagMeaningService.Overview(library.View).Single(tag => tag.Name == "Clockwork").SaysNothing);
        Assert.Equal("Strategy", TagMeaningService.Overview(library.View)[0].Name);

        await library.Tags.SetAsync("Clockwork", Says(Trait.Intensity, 0.1));

        var tag = TagMeaningService.Overview(library.View).Single(tag => tag.Name == "Clockwork");
        Assert.Equal((false, true, 2), (tag.SaysNothing, tag.IsPersonal, tag.Games));
        Assert.True(tag.Influence > 0);
        Assert.Equal(0.1, library.Entry("Orrery").Trait(Trait.Intensity).Value, 3);
    }

    [Fact]
    public void Choosing_what_the_app_already_thinks_is_not_a_personal_meaning()
    {
        Assert.Null(TagMeaningService.Choose("Bullet Hell", Trait.Thinking, TagLean.StronglyHigh));
        Assert.Null(TagMeaningService.Choose("Clockwork", Trait.Thinking, TagLean.Nothing));
        Assert.Equal(new PersonalMeaning(null), TagMeaningService.Choose("Bullet Hell", Trait.Thinking, TagLean.Nothing));
        Assert.Equal(new PersonalMeaning(0.3), TagMeaningService.Choose("Bullet Hell", Trait.Thinking, TagLean.LeansLow));
        Assert.All(Enum.GetValues<TagLean>(), lean => Assert.Equal(lean, TagLeans.Of(lean.Pull())));
    }

    [Fact]
    public async Task Several_corrections_against_one_tag_suggest_changing_it_but_never_do()
    {
        await using var library = await LibraryAsync(("Orrery", ["Strategy"]), ("Tarn", ["Strategy"]), ("Skiff", ["Strategy"]), ("Moor", ["Arcade"]));
        async Task Correct(string title, double value)
        {
            await library.Store.SetTraitOverrideAsync(library.Entry(title).Id, Trait.Thinking, value, library.Clock.GetUtcNow(), default);
            await library.State.RefreshAsync();
        }

        await Correct("Orrery", 0.9);
        await Correct("Tarn", 0.8);
        await Correct("Moor", 0.9);
        Assert.Empty(TagMeaningService.Suggestions(library.View));

        await Correct("Skiff", 0.9);
        Assert.Equal(new TagSuggestion("Strategy", Trait.Thinking, TagLean.StronglyHigh, 3), Assert.Single(TagMeaningService.Suggestions(library.View)));
        Assert.Null(library.View.Meanings.Find("Strategy", Trait.Thinking));

        await library.Tags.SetAsync("Strategy", Says(Trait.Thinking, 0.9));
        Assert.Empty(TagMeaningService.Suggestions(library.View));
    }

    [Fact]
    public void A_reason_resting_on_a_personal_meaning_is_always_among_those_shown()
    {
        var game = new Game(GameId.New(), "Orrery", new Lifecycle(LifecycleState.Unplayed, Provenance.Inferred, DateTimeOffset.UnixEpoch), false, DateTimeOffset.UnixEpoch);
        string[] loud = ["Strategy", "Puzzle", "Logic", "Chess", "Programming"];
        IReadOnlyList<GameEvidence> evidence = [new(game.Id, EvidenceSource.SteamTags, DateTimeOffset.UnixEpoch, [.. loud.Select(tag => new WeightedTag(tag, 1)), new WeightedTag("Arcade", 0.1)])];
        var meanings = new TagMeanings([new TagMeaning("Arcade", Trait.Thinking, 0.1, DateTimeOffset.UnixEpoch)]);

        Assert.DoesNotContain(TraitPolicy.FromTags(Trait.Thinking, evidence, TagMeanings.None).Reasons, reason => reason.Tag == "Arcade");
        var shown = TraitPolicy.FromTags(Trait.Thinking, evidence, meanings).Reasons;
        Assert.Equal(4, shown.Count);
        Assert.True(shown[^1] is { Tag: "Arcade", IsPersonal: true });
    }

    [Fact]
    public async Task A_version_10_library_gains_personal_meanings_after_a_backup()
    {
        await using var library = await TestLibrary.CreateAsync();
        var path = Path.Combine(library.Directory, "upgrade.db");
        await Database.OpenAsync(path);
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await connection.ExecuteAsync("DROP TABLE tag_meaning; DROP TABLE dlc; DROP TABLE dlc_check; DROP TABLE dlc_choice; DROP TABLE insight_seen; PRAGMA user_version = 10;");
        }

        var (database, report) = await Database.OpenAsync(path);

        Assert.Equal((10, Schema.Version), (report.FromVersion, report.ToVersion));
        Assert.True(File.Exists(report.BackupPath));
        var store = new SqliteLibraryStore(database, library.Clock);
        await store.SetTagMeaningsAsync("Strategy", Says(Trait.Thinking, null), library.Clock.GetUtcNow(), default);
        await store.SetTagMeaningsAsync("STRATEGY", Says(Trait.Thinking, 0.7), library.Clock.GetUtcNow(), default);
        Assert.Equal(0.7, Assert.Single((await store.LoadAsync(default)).TagMeanings).Pull);
    }
}
