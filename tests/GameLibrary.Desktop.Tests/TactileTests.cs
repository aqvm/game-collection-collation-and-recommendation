using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>That everything pressed answers the press, and that the answer never gets in the way of what was asked.</summary>
public sealed class TactileTests : IDisposable
{
    public void Dispose() => Motion.Preference = MotionPreference.System;

    private static async Task<UiSession> OpenAsync(MotionPreference motion = MotionPreference.Full, Destination page = Destination.Library)
    {
        var session = await UiSession.OpenAsync();
        Motion.Preference = motion;
        await session.GoAsync(page);
        await session.SettleAsync(() => session.All<GameCardView>().All(card => card.RenderTransform!.Value == Matrix.Identity));
        return session;
    }

    private static Point At(UiSession session, Control control, double x = 0.5, double y = 0.5)
        => control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), session.Window)!.Value;

    private static void Click(UiSession session, Point at)
    {
        session.Window.MouseMove(at);
        session.Window.MouseDown(at, MouseButton.Left);
        session.Window.MouseUp(at, MouseButton.Left);
    }

    /// <summary>Saves the last frame drawn, for a moment too short to settle first.</summary>
    private static void Snap(UiSession session, string name)
    {
        Directory.CreateDirectory(UiSession.ScreenshotDirectory);
        using var frame = session.Window.GetLastRenderedFrame();
        frame?.Save(Path.Combine(UiSession.ScreenshotDirectory, $"{name}.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
    }

    private static SparkLayer Sparks(UiSession session) => session.Window.GetVisualDescendants().OfType<SparkLayer>().Single();

    private static FlightLayer Flights(UiSession session) => session.Window.GetVisualDescendants().OfType<FlightLayer>().Single();

    private static GameCardView Card(UiSession session, string title)
        => session.All<GameCardView>().Single(card => ((GameCardViewModel)card.DataContext!).Title == title);

    [AvaloniaFact]
    public async Task A_button_dips_under_the_press_and_still_counts_at_its_very_edge()
    {
        await using var session = await OpenAsync(page: Destination.Tonight);
        var button = session.Find<Button>("CommitMood");
        var drawn = button.GetVisualDescendants().OfType<ContentPresenter>().First(part => part.Name == "PART_ContentPresenter");
        var body = Touch.For(button)!;
        var edge = At(session, button, 0.004);

        session.Window.MouseMove(edge);
        session.Window.MouseDown(edge, MouseButton.Left);
        await session.SettleAsync(() => body.Size < 0.97);
        Assert.NotEqual(Matrix.Identity, drawn.RenderTransform!.Value);
        Assert.True(button.RenderTransform is null, "Only what is drawn moves.");
        for (var frame = 0; frame < 6; frame++)
            await session.SettleAsync();
        await session.CaptureAsync("32-button-pressed");
        Assert.Equal(0, Sparks(session).Playing);

        var burstsAtClick = 0;
        button.Click += (_, _) => burstsAtClick = Sparks(session).Playing;
        var choosing = false;
        var tonight = session.Shell.Tonight!;
        tonight.PropertyChanged += (_, _) => choosing |= tonight.Stage == Features.Tonight.TonightStage.Choosing;
        session.Window.MouseUp(edge, MouseButton.Left);
        Assert.True(choosing);
        Assert.Equal(1, burstsAtClick);
        Assert.False(Sparks(session).IsHitTestVisible);
        await session.SettleAsync(() => Sparks(session).Playing == 0);
    }

    [AvaloniaFact]
    public async Task With_reduced_motion_everything_works_and_nothing_moves()
    {
        await using var session = await OpenAsync(MotionPreference.Reduced);
        var chip = session.All<ToggleButton>().First(toggle => toggle.Classes.Contains("chip") && toggle.DataContext is StateFilterViewModel { State: LifecycleState.Paused });
        var at = At(session, chip);
        session.Window.MouseMove(at);
        session.Window.MouseDown(at, MouseButton.Left);
        await session.SettleAsync();
        Assert.Equal(1, Touch.For(chip)!.Size);
        session.Window.MouseUp(at, MouseButton.Left);
        Assert.Equal(LifecycleState.Paused, session.Shell.Library!.StateFilter);
        Assert.Equal(0, Sparks(session).Playing);

        session.Shell.Library.ShuffleCommand.Execute(null);
        Assert.All(session.All<GameCardView>(), card => Assert.Equal(Matrix.Identity, card.RenderTransform!.Value));

        Click(session, At(session, session.All<GameCardView>().First()));
        await session.SettleAsync(() => session.Shell.Library.HasDetail);
        Assert.False(Flights(session).IsFlying);
        Assert.Equal(1, session.All<GameDetailView>().Single().CoverSurface.Opacity);

        await session.GoAsync(Destination.Backlog);
        Assert.Same(session.Shell.Backlog, session.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task A_clicked_cover_flies_to_the_pane_and_is_there_at_the_end()
    {
        await using var session = await OpenAsync();
        Click(session, At(session, Card(session, "Cinder Accord"), y: 0.3));
        // Drawing here is slow enough for the whole flight to pass within the click, so it is counted rather than caught.
        Assert.Equal(1, Flights(session).Flown);
        Assert.Equal("Cinder Accord", session.Shell.Library!.Detail!.Title);
        await session.SettleAsync(() => !Flights(session).IsFlying);
        var detail = session.All<GameDetailView>().Single();
        Assert.Equal(1, detail.CoverSurface.Opacity);
        await session.CaptureAsync("34-cover-landed");

        // The game already in the pane has nowhere to fly.
        Click(session, At(session, Card(session, "Cinder Accord"), y: 0.3));
        Assert.Equal(1, Flights(session).Flown);

        // While it is on its way the pane keeps its place empty, so there are never two of it.
        Assert.True(FlightLayer.Fly(Card(session, "Cinder Accord").Cover, detail.Cover, detail.CoverSurface, detail.Land));
        Assert.True(Flights(session).IsFlying);
        Assert.Equal(0, detail.CoverSurface.Opacity);
        Snap(session, "33-cover-flying");
        await session.SettleAsync(() => !Flights(session).IsFlying);
        Assert.Equal(1, detail.CoverSurface.Opacity);

        // Another click on the way cuts the first flight short, and the pane shows the later game.
        Click(session, At(session, Card(session, "Brasslight"), y: 0.3));
        await session.SettleAsync();
        Click(session, At(session, Card(session, "Ashen Verses"), y: 0.3));
        await session.SettleAsync(() => !Flights(session).IsFlying);
        Assert.Equal("Ashen Verses", session.Find<TextBlock>("DetailTitle").Text);
        Assert.Equal(1, session.All<GameDetailView>().Single().CoverSurface.Opacity);
    }

    [AvaloniaFact]
    public async Task Leafing_with_the_arrow_keys_never_hides_the_pane()
    {
        await using var session = await OpenAsync();
        session.Find<ScrollViewer>("LibraryGrid").Focus();
        var library = session.Shell.Library!;
        foreach (var expected in new[] { 0, 1, 2 })
        {
            session.Window.KeyPress(Key.Right, RawInputModifiers.None, PhysicalKey.ArrowRight, null);
            Assert.Equal(expected, library.FocusIndex);
        }
        session.Window.KeyPress(Key.Home, RawInputModifiers.None, PhysicalKey.Home, null);
        Assert.Equal(0, library.FocusIndex);

        // Held down, a key moves on faster than these tests can draw, so the moves are made directly.
        for (var press = 0; press < 8; press++)
        {
            library.Move(1, extend: false);
            session.Window.UpdateLayout();
            if (press == 0)
                continue;
            var title = session.Find<TextBlock>("DetailTitle");
            Assert.Equal(1, title.GetVisualAncestors().TakeWhile(visual => visual is not GameDetailView).Aggregate(1d, (seen, visual) => seen * visual.Opacity));
            Assert.Equal(1, session.All<GameDetailView>().Single().CoverSurface.Opacity);
        }
    }

    [AvaloniaFact]
    public async Task Shuffling_moves_every_card_and_loses_none()
    {
        await using var session = await OpenAsync();
        var library = session.Shell.Library!;
        var before = library.Items.Select(card => card.Title).ToList();

        // A software renderer can drain an entire animation inside MouseUp. Observe actual
        // animation frames instead of assuming the click returns within the first frame.
        var moving = false;
        var watching = true;
        void Observe(TimeSpan time)
        {
            if (!watching) return;
            if (session.All<GameCardView>().Any(card => card.Tilt.Away != default || card.Opacity < 1))
            {
                moving = true;
                Snap(session, "35-shuffling");
                return;
            }
            session.Window.RequestAnimationFrame(Observe);
        }
        var button = session.Find<Button>("Shuffle");
        button.Click += (_, _) => session.Window.RequestAnimationFrame(Observe);
        Click(session, At(session, button));
        var shuffled = library.Items.Select(card => card.Title).ToList();
        Assert.NotEqual(before, shuffled);
        Assert.Equal(before.Order(), shuffled.Order());
        Assert.Equal(SortOption.Shuffled, library.Sort);
        await session.SettleAsync(() => moving);
        watching = false;
        await session.SettleAsync(() => session.All<GameCardView>().All(card => card.Tilt.Away == default && card.Opacity == 1));

        // A change to the library leaves the shuffled order alone.
        await session.Services.Curation.PinAsync([session.Game("Hollowmere")]);
        await session.SettleAsync(() => library.Items.Single(card => card.Title == "Hollowmere").IsPinned);
        Assert.Equal(shuffled, library.Items.Select(card => card.Title));

        Click(session, At(session, session.Find<Button>("Shuffle")));
        Assert.NotEqual(shuffled, library.Items.Select(card => card.Title));
        library.Sort = SortOption.All[0];
        Assert.Equal(before, library.Items.Select(card => card.Title));
    }

    [AvaloniaFact]
    public async Task A_chip_stays_put_through_its_own_click_and_carries_on_moving()
    {
        await using var session = await OpenAsync();
        var library = session.Shell.Library!;
        library.Reveal(session.Game("Cinder Accord"));
        await session.SettleAsync(() => library.HasDetail);
        for (var frame = 0; frame < 12; frame++)
            await session.SettleAsync();
        ToggleButton Playing() => session.All<ToggleButton>().Single(chip => AutomationProperties.GetName(chip) == "Mark as Playing");

        var chip = Playing();
        var burstsAtClick = 0;
        chip.Click += (_, _) => burstsAtClick = Sparks(session).Playing;
        Click(session, At(session, chip));
        Assert.Equal(1, burstsAtClick);
        Assert.True(chip.IsChecked);
        await session.SettleAsync(() => library.Detail!.State == LifecycleState.Playing);
        // The game's view model was rebuilt by the change; the chip under the pointer was not.
        Assert.Same(chip, Playing());
        Assert.True(chip.IsChecked);
        await session.CaptureAsync("36-chip-chosen");
    }

    [AvaloniaFact]
    public async Task Slider_trails_the_drag_in_both_directions_and_catches_up_while_held()
    {
        await using var session = await OpenAsync(page: Destination.Tonight);
        var slider = session.Find<Slider>("MoodIntensity");
        var drop = slider.GetVisualDescendants().OfType<SliderDrop>().Single();
        var start = At(session, slider);
        session.Window.MouseMove(start);
        session.Window.MouseDown(start, MouseButton.Left);
        await session.SettleAsync(() => SliderTouch.For(slider).Size > 1.3);
        // MouseMove can pump enough frames to reach the rebound before it returns.
        double trail = 0, stretch = 0;
        slider.PropertyChanged += (_, change) =>
        {
            if (change.Property == RangeBase.ValueProperty)
                (trail, stretch) = (drop.Trail, SliderTouch.For(slider).Stretch);
        };
        session.Window.MouseMove(At(session, slider, 0.7));
        Assert.True(trail > 0);
        session.Window.MouseMove(At(session, slider, 0.3));
        Assert.True(trail < 0);
        var value = slider.Value;
        await session.SettleAsync(() => drop.Trail == 0);
        Assert.Equal(value, slider.Value);
        session.Window.MouseMove(At(session, slider, -0.2));
        Assert.Equal(0, slider.Value);
        Assert.True(stretch < 0);
        session.Window.MouseUp(At(session, slider, -0.2), MouseButton.Left);
    }

    [AvaloniaFact]
    public async Task A_slider_swells_while_held_and_rests_when_let_go()
    {
        await using var session = await OpenAsync(page: Destination.Tonight);
        var slider = session.Find<Slider>("MoodIntensity");
        var touch = SliderTouch.For(slider);
        var thumb = At(session, slider);
        session.Window.MouseMove(thumb);
        session.Window.MouseDown(thumb, MouseButton.Left);
        await session.SettleAsync(() => touch.Size > 1.3);

        session.Window.MouseMove(At(session, slider, 1.2));
        Assert.Equal(100, slider.Value);
        Assert.Equal(1, Sparks(session).Playing);
        session.Window.MouseUp(At(session, slider, 1.2), MouseButton.Left);
        session.Window.MouseMove(new Point(700, 20));
        await session.SettleAsync(() => touch.Size == 1);
    }

    [AvaloniaFact]
    public async Task The_sidebar_light_follows_the_page()
    {
        await using var session = await OpenAsync();
        var marker = session.Window.GetVisualDescendants().OfType<NavigationMarker>().Single();
        foreach (var page in new[] { Destination.Settings, Destination.Tonight, Destination.Tags })
        {
            await session.GoAsync(page);
            var button = session.Find<ToggleButton>($"Nav{page}");
            var middle = button.TranslatePoint(new Point(0, button.Bounds.Height / 2), (Visual)marker.Parent!)!.Value.Y;
            await session.SettleAsync(() => marker.IsSettled && Math.Abs(marker.Top + marker.Bounds.Height / 2 - middle) < 0.01);
            await session.SettleAsync(() => session.All<ContentPresenter>().All(part => part.Opacity > 0));
        }
    }

    [AvaloniaFact]
    public async Task A_scale_starts_where_it_last_stood_and_slides_to_its_value()
    {
        await using var session = await OpenAsync();
        var window = session.Window;
        var host = new Panel { Width = 200, Height = 20 };
        ((Panel)window.Content!).Children.Add(host);
        var first = new ScaleBar { Key = "a game's scale", Value = 0.9 };
        host.Children.Add(first);
        Assert.Equal(0.5, first.Shown);
        await session.SettleAsync(() => first.Shown == 0.9);

        host.Children.Clear();
        var corrected = new ScaleBar { Key = "a game's scale", Value = 0.1 };
        host.Children.Add(corrected);
        Assert.Equal(0.9, corrected.Shown);
        await session.SettleAsync(() => corrected.Shown == 0.1);
    }
}
