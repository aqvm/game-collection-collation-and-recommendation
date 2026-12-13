using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GameLibrary.Application.Tags;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>What tags mean, as a person changes it: noticed on a game, previewed, saved for every game, and undone.</summary>
public sealed class TagsTests
{
    private static async Task PressAsync(UiSession session, Control control)
    {
        control.BringIntoView();
        await session.SettleAsync();
        Assert.True(control.Focus(), $"{control.Name} could not take the keyboard focus.");
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await session.SettleAsync();
    }

    private static double Thinking(UiSession session, string title) => session.Workspace.View[session.Game(title)].Trait(Trait.Thinking).Effective;

    [AvaloniaFact]
    public async Task A_reason_opens_its_tag_and_saying_what_it_means_moves_every_game_until_undone()
    {
        await using var session = await UiSession.OpenAsync();
        session.Shell.Library!.Reveal(session.Game("Paper Kingdoms"));
        await session.SettleAsync(() => session.Shell.Library.HasDetail);
        var scales = session.Find<ItemsControl>("Scales");
        var pane = scales.FindAncestorOfType<ScrollViewer>()!;
        pane.Offset = new Vector(0, scales.TranslatePoint(default, (Visual)pane.Content!)!.Value.Y - 120);
        await session.CaptureAsync("18-reasons-open-tags");

        await PressAsync(session, session.All<Button>().First(button => AutomationProperties.GetName(button) == "Tagged Strategy"));
        var page = session.Shell.Tags!;
        Assert.Equal("Strategy", session.Find<TextBlock>("TagName").Text);
        Assert.Equal("Back to Library", session.Find<Button>("TagsBack").Content);
        Assert.Equal("Strategy", page.Selected!.Name);
        Assert.False(page.Editor!.SaveCommand.CanExecute(null));
        await session.CaptureAsync("19-tags");

        var (paper, iron) = (Thinking(session, "Paper Kingdoms"), Thinking(session, "Ironbloom Tactics"));
        Assert.True(paper < 0.5);
        await PressAsync(session, session.Find<ToggleButton>("TagThinkingStronglyHigh"));
        Assert.StartsWith("2 games would move", session.Find<TextBlock>("TagPreview").Text, StringComparison.Ordinal);
        Assert.Equal((paper, iron), (Thinking(session, "Paper Kingdoms"), Thinking(session, "Ironbloom Tactics")));
        await session.CaptureAsync("20-tags-preview");

        await PressAsync(session, session.Find<Button>("SaveTag"));
        await session.SettleAsync(() => Thinking(session, "Paper Kingdoms") > paper && Thinking(session, "Ironbloom Tactics") > iron);
        Assert.True(page.Selected!.IsPersonal);
        Assert.True(session.Find<Button>("ResetTag").IsEffectivelyVisible);

        await PressAsync(session, session.Find<Button>("TagsBack"));
        Assert.Equal("Paper Kingdoms", session.Shell.Library.Detail!.Title);
        var reasons = session.Shell.Library.Detail.Scales.Single(scale => scale.Trait == Trait.Thinking).Reasons;
        Assert.Equal("toward vibing, by your meaning", reasons.Single(reason => reason.Description == "Tagged Strategy").Toward);

        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => Thinking(session, "Paper Kingdoms") == paper && Thinking(session, "Ironbloom Tactics") == iron);
    }

    [AvaloniaFact]
    public async Task A_reason_on_tonight_leads_back_to_tonight()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Tonight);
        session.Shell.Tonight!.CommitCommand.Execute(null);
        session.Shell.Tonight.Arrive();
        await session.SettleAsync();
        var shown = session.Shell.Tonight.Pick!.Title;

        await PressAsync(session, session.All<Button>().First(button => AutomationProperties.GetName(button) == "Tagged Survival"));
        Assert.Equal("Survival", session.Find<TextBlock>("TagName").Text);

        await PressAsync(session, session.Find<Button>("TagsBack"));
        Assert.Same(session.Shell.Tonight, session.Shell.CurrentPage);
        Assert.Equal(shown, session.Find<TextBlock>("TonightTitle").Text);

        await session.GoAsync(Destination.Tags);
        Assert.False(session.Shell.Tags!.HasBack);
    }

    [AvaloniaFact]
    public async Task Tags_that_say_nothing_can_be_found_searched_and_given_a_meaning()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Tags);
        var page = session.Shell.Tags!;
        Assert.True(page.HasEditor);
        Assert.DoesNotContain(page.Rows, row => row.Meaning == "Says nothing");

        await PressAsync(session, session.Find<ToggleButton>("TagFilterSilent"));
        Assert.True(session.Find<ToggleButton>("TagFilterSilent").IsChecked);
        Assert.False(session.Find<ToggleButton>("TagFilterInUse").IsChecked);
        Assert.NotEmpty(page.Rows);
        Assert.All(page.Rows, row => Assert.Equal("Says nothing", row.Meaning));

        page.Search = "dark fan";
        await session.SettleAsync();
        page.Selected = Assert.Single(page.Rows);
        await session.SettleAsync();
        Assert.Equal("Dark Fantasy", session.Find<TextBlock>("TagName").Text);

        page.Editor!.Suggest(Trait.Intensity, TagLean.StronglyHigh);
        await page.Editor.SaveCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.Rows is [{ IsPersonal: true, Meaning: "Intense" }]);

        await page.Editor!.ResetCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.Rows is [{ IsPersonal: false, Meaning: "Says nothing" }]);
    }

    [AvaloniaFact]
    public async Task A_choice_not_yet_saved_survives_a_refresh_and_pressing_it_twice_keeps_it()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Tags);
        var page = session.Shell.Tags!;
        page.Open("Strategy", null);
        await session.SettleAsync();
        ToggleButton Chip() => session.Find<ToggleButton>("TagThinkingLeansHigh");

        await PressAsync(session, Chip());
        Assert.True(Chip().IsChecked);
        await PressAsync(session, Chip());
        Assert.True(Chip().IsChecked);
        Assert.False(session.Find<ToggleButton>("TagThinkingStronglyLow").IsChecked);
        Assert.Equal("Strategy: leans toward vibing", AutomationProperties.GetName(Chip()));

        var before = page.Editor;
        await session.Services.Library.RefreshAsync();
        await session.SettleAsync(() => page.Editor != before);
        Assert.True(page.Editor!.IsChanged);
        Assert.True(Chip().IsChecked);

        await PressAsync(session, session.Find<Button>("CancelTag"));
        Assert.False(page.Editor.IsChanged);
        Assert.False(Chip().IsChecked);
        Assert.Equal("Strategy", page.Editor.Name);
    }

    [AvaloniaFact]
    public async Task Corrections_that_keep_contradicting_a_tag_lead_to_an_offer_that_is_never_taken_for_them()
    {
        await using var session = await UiSession.OpenAsync();
        foreach (var title in new[] { "Lanterns of Vael", "The Glass Cartographer", "Quiet Harbour Lights", "Ashen Verses" })
            await session.Services.Research.CorrectAsync(session.Game(title), Trait.Intensity, 0.9);
        await session.GoAsync(Destination.Tags);
        var page = session.Shell.Tags!;

        Assert.StartsWith("You moved 4 games tagged Relaxing", page.Suggestions[0].Text, StringComparison.Ordinal);
        await session.CaptureAsync("21-tags-suggestion");
        page.Suggestions[0].Open.Execute(null);
        await session.SettleAsync();

        Assert.Equal("Relaxing", page.Editor!.Name);
        Assert.True(page.Editor.IsChanged);
        Assert.Null(session.Workspace.View.Meanings.Find("Relaxing", Trait.Intensity));
    }

    [AvaloniaFact]
    public async Task An_empty_library_says_where_tags_come_from()
    {
        await using var session = await UiSession.OpenAsync(seed: false);
        await session.GoAsync(Destination.Tags);

        Assert.False(session.Shell.Tags!.HasEditor);
        Assert.True(session.Shows("No tags yet. They arrive when your games are researched, which starts on its own."));
    }
}
