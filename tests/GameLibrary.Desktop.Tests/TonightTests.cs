using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Features.Tonight;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>The Tonight page as a person uses it: a mood, a commitment, one answer, and what they say to it.</summary>
public sealed class TonightTests : IDisposable
{
    public void Dispose() => Motion.Preference = MotionPreference.System;

    private static async Task<UiSession> OpenAsync(bool seed = true, MotionPreference motion = MotionPreference.Full)
    {
        var session = await UiSession.OpenAsync(seed);
        Motion.Preference = motion;
        await session.GoAsync(Destination.Tonight);
        return session;
    }

    private static MoodViewModel Mood(UiSession session, Trait trait) => session.Shell.Tonight!.Moods.Single(mood => mood.Trait == trait);

    /// <summary>Commits to the mood and skips the build-up.</summary>
    private static async Task<TonightViewModel> RevealAsync(UiSession session)
    {
        var page = session.Shell.Tonight!;
        page.CommitCommand.Execute(null);
        Assert.Equal(TonightStage.Choosing, page.Stage);
        page.Arrive();
        await session.SettleAsync();
        Assert.Equal(TonightStage.Revealed, page.Stage);
        return page;
    }

    private static bool ShowsAnyGame(UiSession session)
    {
        var titles = session.Workspace.View.Entries.Select(entry => entry.Title).ToHashSet();
        var page = session.Window.GetVisualDescendants().OfType<TonightPage>().Single();
        return page.GetVisualDescendants().OfType<Control>().Where(control => control.IsEffectivelyVisible)
            .Any(control => control is CoverView || (control is TextBlock { Text: { } text } && titles.Any(title => text.Contains(title, StringComparison.Ordinal))));
    }

    [AvaloniaFact]
    public async Task Nothing_about_the_answer_is_on_the_page_before_committing()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        var commit = session.Find<Button>("CommitMood");
        Assert.Equal("Surprise me", page.CommitLabel);
        Assert.False(ShowsAnyGame(session));
        await session.CaptureAsync("14-tonight");

        var (summary, slider) = (page.Summary, session.Find<Slider>("MoodIntensity"));
        var place = slider.TranslatePoint(default, session.Window);
        foreach (var value in new[] { 0, 30, 100 })
        {
            slider.Value = value;
            await session.SettleAsync();
            Assert.False(ShowsAnyGame(session));
            Assert.Null(page.Pick);
            Assert.Empty(page.Explanation);
            Assert.Empty(page.Reasons);
            Assert.Equal(summary, page.Summary);
            Assert.Equal(place, slider.TranslatePoint(default, session.Window));
        }
        Assert.Equal("Find my game", page.CommitLabel);
        session.Window.Height = 752; // A 1080p screen at 125% scaling.
        await session.SettleAsync();
        Assert.True(commit.TranslatePoint(new Point(0, commit.Bounds.Height), session.Window)!.Value.Y < 752 - 40, "The button must be reachable without scrolling.");
        await session.CaptureAsync("15-tonight-mood");

        page.ClearMoodCommand.Execute(null);
        Assert.Equal("Surprise me", page.CommitLabel);
    }

    [AvaloniaFact]
    public async Task Committing_builds_up_to_one_game_with_its_reasons()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        // Measure both sides of the flip in window coordinates after the navigation slide has ended.
        var commit = session.Find<Button>("CommitMood");
        await session.SettleAsync(() => commit.GetVisualAncestors()
            .All(parent => parent.RenderTransform is not Avalonia.Media.TranslateTransform));
        page.CommitCommand.Execute(null);
        await session.SettleAsync();
        Assert.Equal(TonightStage.Choosing, page.Stage);
        Assert.False(ShowsAnyGame(session));
        var card = session.Find<HiddenCard>("HiddenCard");
        var lay = card.Card.Translate((Vector)card.TranslatePoint(default, session.Window)!.Value);
        Assert.Equal(TonightStage.Choosing, page.Stage);
        await session.CaptureAsync("26-tonight-building");

        await session.SettleAsync(() => page.Stage == TonightStage.Revealed);
        await session.CaptureAsync("27-tonight-turning");
        await session.SettleAsync(() => session.Window.GetVisualDescendants().OfType<HiddenCard>().All(hidden => !hidden.IsVisible));
        Assert.Equal("Gloamwood", session.Find<TextBlock>("TonightTitle").Text);
        Assert.StartsWith("Picked because ", session.Find<TextBlock>("TonightExplanation").Text, StringComparison.Ordinal);
        Assert.Equal("You asked for a surprise", session.Find<TextBlock>("AskedFor").Text);
        Assert.Equal(6, session.All<ScaleView>().Count());

        var cover = session.Find<AspectBox>("TonightCover");
        var lies = new Rect(cover.TranslatePoint(default, session.Window)!.Value, cover.Bounds.Size);
        Assert.Equal(lay.X, lies.X, 1.0);
        Assert.Equal(lay.Y, lies.Y, 1.0);
        Assert.Equal(lay.Width, lies.Width, 1.0);
        Assert.Equal(lay.Height, lies.Height, 1.0);
        await session.CaptureAsync("28-tonight-revealed");
    }

    [AvaloniaFact]
    public async Task With_reduced_motion_the_card_waits_still_and_the_game_simply_appears()
    {
        await using var session = await OpenAsync(motion: MotionPreference.Reduced);
        var page = session.Shell.Tonight!;
        page.CommitCommand.Execute(null);
        await session.SettleAsync();
        Assert.True(session.Find<HiddenCard>("HiddenCard").IsEffectivelyVisible);
        await session.CaptureAsync("29-tonight-waiting-reduced");

        await session.SettleAsync(() => page.Stage == TonightStage.Revealed);
        Assert.Null(session.Find<AspectBox>("TonightCover").RenderTransform);
        Assert.DoesNotContain(session.Window.GetVisualDescendants().OfType<HiddenCard>(), card => card.IsVisible);
    }

    [AvaloniaFact]
    public async Task A_key_or_a_click_skips_the_build_up_but_the_key_that_committed_does_not()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        var commit = session.Find<Button>("CommitMood");
        commit.Focus();
        // Route the repeat and release in the same dispatcher turn. Headless KeyPress drains
        // render jobs between inputs and can otherwise finish the reveal before the repeat.
        static void Press(Control target, Key key) => target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });
        static void Release(Control target, Key key) => target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = key });
        Press(commit, Key.Enter);
        Assert.Equal(TonightStage.Choosing, page.Stage);
        Press(session.Window, Key.Enter);
        Assert.Equal(TonightStage.Choosing, page.Stage);
        Release(session.Window, Key.Enter);
        Assert.Equal(TonightStage.Choosing, page.Stage);
        Press(session.Window, Key.Space);
        Release(session.Window, Key.Space);
        Assert.Equal(TonightStage.Revealed, page.Stage);
        Assert.False(page.IsAccepted);

        page.ChangeMoodCommand.Execute(null);
        page.CommitCommand.Execute(null);
        await session.SettleAsync();
        var middle = new Point(800, 400);
        session.Window.MouseDown(middle, MouseButton.Left);
        session.Window.MouseUp(middle, MouseButton.Left);
        Assert.Equal(TonightStage.Revealed, page.Stage);
    }

    [AvaloniaFact]
    public async Task The_mood_decides_the_game_and_going_back_puts_it_away()
    {
        await using var session = await OpenAsync();
        var page = await RevealAsync(session);
        var surprise = page.Pick!.Title;

        page.ChangeMoodCommand.Execute(null);
        await session.SettleAsync();
        Assert.False(ShowsAnyGame(session));
        Mood(session, Trait.Intensity).Value = 0;
        await RevealAsync(session);
        Assert.NotEqual(surprise, page.Pick!.Title);
        Assert.Contains("more relaxing than", page.Explanation, StringComparison.Ordinal);
        Assert.Equal("You asked for: relaxing", page.AskedFor);

        page.ChangeMoodCommand.Execute(null);
        await session.SettleAsync();
        Assert.Equal(0, session.Find<Slider>("MoodIntensity").Value);
        Assert.Null(page.Pick);
    }

    [AvaloniaFact]
    public async Task Leaving_the_page_keeps_a_revealed_game_and_finishes_a_reveal_under_way()
    {
        await using var session = await OpenAsync();
        var page = session.Shell.Tonight!;
        page.CommitCommand.Execute(null);
        await session.SettleAsync();
        await session.GoAsync(Destination.Library);
        await session.SettleAsync(() => page.Stage == TonightStage.Revealed);

        await session.GoAsync(Destination.Tonight);
        Assert.Equal(page.Pick!.Title, session.Find<TextBlock>("TonightTitle").Text);
    }

    [AvaloniaFact]
    public async Task Turning_a_game_down_earns_another_reveal_and_undo_brings_it_back()
    {
        await using var session = await OpenAsync();
        var page = await RevealAsync(session);
        var first = page.Pick!.Title;

        await page.RejectCommand.ExecuteAsync(null);
        Assert.Equal(TonightStage.Choosing, page.Stage);
        Assert.Equal(first, page.Pick!.Title);
        Assert.DoesNotContain(session.Window.GetVisualDescendants().OfType<HiddenCard>(), card => card.IsVisible);
        await session.CaptureAsync("30-tonight-sent-away");
        await session.SettleAsync(() => page.Stage == TonightStage.Revealed);
        Assert.NotEqual(first, page.Pick!.Title);
        Assert.Equal(new PastPick(first, "Turned down today"), Assert.Single(page.PastPicks));

        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => page.Pick!.Title == first);
        Assert.Equal(TonightStage.Revealed, page.Stage);
        Assert.False(page.HasPastPicks);
        Assert.False(page.CanPickAgain);
    }

    [AvaloniaFact]
    public async Task Undoing_a_refusal_after_going_back_to_the_mood_reveals_nothing()
    {
        await using var session = await OpenAsync();
        var page = await RevealAsync(session);
        await page.RejectCommand.ExecuteAsync(null);
        page.ChangeMoodCommand.Execute(null);

        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => !page.HasPastPicks);
        Assert.Equal(TonightStage.Mood, page.Stage);
        Assert.False(ShowsAnyGame(session));
    }

    [AvaloniaFact]
    public async Task Turning_everything_down_says_so()
    {
        await using var session = await OpenAsync();
        var page = await RevealAsync(session);
        var last = page.Pick!.Title;
        while (page.Stage != TonightStage.Mood)
        {
            last = page.Pick!.Title;
            await page.RejectCommand.ExecuteAsync(null);
            page.Arrive();
        }
        await session.SettleAsync();
        Assert.True(page.IsEmpty);
        Assert.Contains("turned down everything", session.Find<TextBlock>("TonightEmpty").Text, StringComparison.Ordinal);

        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => page.Stage == TonightStage.Revealed);
        Assert.Equal(last, page.Pick!.Title);
    }

    [AvaloniaFact]
    public async Task Accepting_settles_the_evening()
    {
        await using var session = await OpenAsync();
        var page = await RevealAsync(session);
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
        var page = await RevealAsync(session);
        var first = page.Pick!.Title;
        await page.NeverCommand.ExecuteAsync(null);
        page.Arrive();
        await session.SettleAsync();
        var second = page.Pick!.Title;
        Assert.NotEqual(first, second);

        await session.GoAsync(Destination.Settings);
        var never = Assert.Single(session.Shell.Settings!.NeverRecommended);
        Assert.Equal(first, never.Title);
        await session.CaptureAsync("17-settings-never");

        await never.AllowCommand.ExecuteAsync(null);
        await session.SettleAsync(() => !session.Shell.Settings.HasNeverRecommended);
        Assert.Equal(second, page.Pick!.Title);
        Assert.True(page.CanPickAgain);
    }

    [AvaloniaFact]
    public async Task Correcting_a_scale_updates_the_reasons_but_only_offers_to_pick_again()
    {
        await using var session = await OpenAsync();
        Mood(session, Trait.Intensity).Value = 0;
        var page = await RevealAsync(session);
        var (wrong, explanation) = (page.Pick!.Title, page.Explanation);
        Assert.False(page.CanPickAgain);

        var scale = page.Pick.Scales.Single(item => item.Trait == Trait.Intensity);
        scale.EditCommand.Execute(null);
        scale.Draft = 100;
        await session.Services.Curation.PinAsync([session.Game("Hollowmere")]);
        await session.SettleAsync();
        Assert.Same(scale, page.Pick!.Scales.Single(item => item.Trait == Trait.Intensity));

        await scale.SaveCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.CanPickAgain);
        Assert.Equal(wrong, page.Pick!.Title);
        Assert.NotEqual(explanation, page.Explanation);
        await session.CaptureAsync("31-tonight-pick-again");

        page.PickAgainCommand.Execute(null);
        page.Arrive();
        await session.SettleAsync();
        Assert.NotEqual(wrong, page.Pick!.Title);
        Assert.False(page.CanPickAgain);
        Assert.Empty(page.PastPicks);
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
