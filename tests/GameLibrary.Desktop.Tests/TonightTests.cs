using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Features.Tonight;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>The Tonight page as a person uses it: one answer, changed by mood, refusal and correction.</summary>
public sealed class TonightTests
{
    private static async Task<UiSession> OpenAsync(bool seed = true)
    {
        var session = await UiSession.OpenAsync(seed);
        await session.GoAsync(Destination.Tonight);
        return session;
    }

    private static MoodViewModel Mood(UiSession session, Trait trait) => session.Shell.Tonight!.Moods.Single(mood => mood.Trait == trait);

    [AvaloniaFact]
    public async Task One_game_is_shown_with_its_reasons_and_no_slider_counts_until_moved()
    {
        await using var session = await OpenAsync();

        Assert.Equal("Gloamwood", session.Find<TextBlock>("TonightTitle").Text);
        Assert.StartsWith("Picked because ", session.Find<TextBlock>("TonightExplanation").Text, StringComparison.Ordinal);
        Assert.False(session.Shell.Tonight!.HasMood);
        Assert.Equal(6, session.All<ScaleView>().Count());
        await session.CaptureAsync("14-tonight");
    }

    [AvaloniaFact]
    public async Task Moving_a_slider_changes_the_game_and_the_stated_reason_and_clearing_it_goes_back()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        var before = page.Pick!.Title;

        var slider = session.Find<Slider>("MoodIntensity");
        var place = slider.TranslatePoint(default, session.Window);
        slider.Value = 0;
        await session.SettleAsync();
        Assert.Equal(place, slider.TranslatePoint(default, session.Window));
        Assert.NotEqual(before, page.Pick!.Title);
        Assert.Contains("more relaxing than", page.Explanation, StringComparison.Ordinal);
        Assert.Equal(page.Pick.Title, session.Find<TextBlock>("TonightTitle").Text);
        session.Window.Height = 752; // A 1080p screen at 125% scaling.
        await session.CaptureAsync("15-tonight-mood");

        Mood(session, Trait.Intensity).ClearCommand.Execute(null);
        await session.SettleAsync();
        Assert.Equal(before, page.Pick!.Title);
        Assert.False(page.HasMood);
    }

    [AvaloniaFact]
    public async Task Turning_a_game_down_shows_another_and_undo_brings_it_back()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        var first = page.Pick!.Title;

        await page.RejectCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.Pick!.Title != first);
        Assert.Equal(new PastPick(first, "Turned down today"), Assert.Single(page.PastPicks));

        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => page.Pick!.Title == first);
        Assert.False(page.HasPastPicks);
    }

    [AvaloniaFact]
    public async Task Accepting_settles_the_evening()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        var first = page.Pick!.Title;

        await page.AcceptCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.IsAccepted);
        Assert.Equal(first, page.Pick!.Title);
        Assert.True(session.Find<StackPanel>("AcceptedPick").IsEffectivelyVisible);
        await session.CaptureAsync("16-tonight-accepted");
    }

    [AvaloniaFact]
    public async Task Never_suggesting_a_game_can_be_reversed_in_settings()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        var first = page.Pick!.Title;
        await page.NeverCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.Pick!.Title != first);

        await session.GoAsync(Destination.Settings);
        var never = Assert.Single(session.Shell.Settings!.NeverRecommended);
        Assert.Equal(first, never.Title);
        await session.CaptureAsync("17-settings-never");

        await never.AllowCommand.ExecuteAsync(null);
        await session.SettleAsync(() => !session.Shell.Settings.HasNeverRecommended);
        Assert.Equal(first, page.Pick!.Title);
    }

    [AvaloniaFact]
    public async Task Correcting_a_scale_on_the_page_changes_the_answer()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        Mood(session, Trait.Intensity).Value = 0;
        await session.SettleAsync();
        var wrong = page.Pick!.Title;

        var scale = page.Pick.Scales.Single(item => item.Trait == Trait.Intensity);
        scale.EditCommand.Execute(null);
        scale.Draft = 100;
        Mood(session, Trait.Intensity).Value = 1;
        Assert.Same(scale, page.Pick!.Scales.Single(item => item.Trait == Trait.Intensity));

        await scale.SaveCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.Pick!.Title != wrong);
    }

    [AvaloniaFact]
    public async Task The_sliders_work_from_the_keyboard()
    {
        await using var session = await OpenAsync();
        session.Find<Slider>("MoodSession").Focus();
        session.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
        await session.SettleAsync();

        Assert.True(Mood(session, Trait.Session).IsSet);
        Assert.True(Mood(session, Trait.Session).Value > 50);
    }

    [AvaloniaFact]
    public async Task An_empty_library_explains_what_to_do()
    {
        await using var session = await OpenAsync(seed: false);

        Assert.True(session.Shell.Tonight!.IsEmpty);
        Assert.Contains("Connect Steam", session.Find<TextBlock>("TonightEmpty").Text, StringComparison.Ordinal);
    }
}
