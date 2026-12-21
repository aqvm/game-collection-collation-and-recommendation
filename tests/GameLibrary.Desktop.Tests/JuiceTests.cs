using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Media;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Features.Tonight;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

public sealed class JuiceTests : IDisposable
{
    public void Dispose() => Motion.Configure(AppSettings.Default);

    [AvaloniaFact]
    public async Task Settings_round_trip_and_reduced_motion_overrides_deranged()
    {
        await using var session = await UiSession.OpenAsync(false, useDefaults: true);
        await session.GoAsync(Destination.Settings);
        var settings = session.Shell.Settings!;
        var levels = session.Find<ComboBox>("Juice");
        Assert.Equal(4, levels.ItemCount);
        Assert.Equal(28, session.Find<Slider>("Volume").Value);
        Assert.Equal(JuiceLevel.Standard, levels.SelectedItem);
        Assert.True(session.Find<CheckBox>("SoundEnabled").IsChecked);
        session.Find<CheckBox>("SoundEnabled").IsChecked = false;
        await settings.Pending;
        Assert.False((await session.Services.Settings.LoadAsync(default)).Sound);
        foreach (var level in Enum.GetValues<JuiceLevel>())
        {
            levels.SelectedItem = level;
            await settings.Pending;
            Assert.Equal(level, Motion.Level);
            Assert.Equal(level, (await session.Services.Settings.LoadAsync(default)).Juice);
        }
        session.Find<Slider>("Volume").Value = 0;
        session.Find<CheckBox>("SoundEnabled").IsChecked = true;
        await settings.MotionOptions.Single(o => o.Preference == MotionPreference.Reduced).ChooseCommand.ExecuteAsync(null);
        await settings.Pending;
        Assert.False(Motion.IsEnabled);
        Assert.Equal(new AppSettings(MotionPreference.Reduced, JuiceLevel.Deranged, true, 0), await session.Services.Settings.LoadAsync(default));
        await session.CaptureAsync("juice-settings");
    }

    [AvaloniaFact]
    public async Task Notifications_wait_for_the_bell_and_keep_undo_available()
    {
        await using var session = await UiSession.OpenAsync();
        var queue = session.Workspace.Notifications;
        var bell = session.Find<Button>("Notifications");
        var flyout = Assert.IsType<Flyout>(bell.Flyout);
        var panel = Assert.IsAssignableFrom<Panel>(flyout.Content);
        var list = Assert.IsType<ItemsControl>(panel.Children.OfType<ScrollViewer>().Single().Content);
        var undone = false;
        var toast = queue.Show("Saved a pin", ToastKind.Success, () => { undone = true; return Task.CompletedTask; });
        queue.Show("Waiting for Steam", ToastKind.Error);
        Assert.Equal(2, queue.Unread);
        Assert.Null(list.ItemsSource);
        Assert.False(session.Shows("Saved a pin"));
        flyout.ShowAt(bell);
        await session.SettleAsync(() => queue.IsOpen && list.ItemCount == 2);
        Assert.Equal(0, queue.Unread);
        Assert.Equal("Waiting for Steam", queue.Items[0].Message);
        var undo = list.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Command == toast.UndoCommand);
        undo.Command!.Execute(null);
        Assert.True(undone);
        queue.Show("Another update");
        Assert.Equal(0, queue.Unread);
        panel.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ClearNotifications")
            .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(queue.Items);
        flyout.Hide();
        await session.SettleAsync(() => !queue.IsOpen);
        Assert.Null(list.ItemsSource);
        for (var i = 0; i < Notifications.Capacity + 4; i++) queue.Show($"Update {i}");
        Assert.Equal(Notifications.Capacity, queue.Unread);
        Assert.Equal(Notifications.Capacity, queue.Items.Count);
        queue.Dismiss(queue.Items[0]);
        Assert.Equal(Notifications.Capacity - 1, queue.Unread);
        flyout.ShowAt(bell);
        await session.SettleAsync(() => queue.IsOpen && list.ItemCount == Notifications.Capacity - 1);
        Assert.Equal(0, queue.Unread);
        flyout.Hide();
    }

    [AvaloniaFact]
    public async Task Page_actions_have_a_sound_including_each_copy_of_correct()
    {
        await using var session = await UiSession.OpenAsync();
        var missing = new HashSet<string>();
        var correct = 0;
        void Check()
        {
            foreach (var button in session.All<Button>())
            {
                if (button is RepeatButton || button.DataContext is NavItemViewModel) continue;
                var action = ButtonSounds.ActionOf(button);
                if (action == "Correct") correct++;
                if (ActionScore.Find(action) < 0)
                    missing.Add($"{button.Name} {button.GetType().Name} {button.DataContext?.GetType().Name} [{action}]");
            }
        }
        Check();
        session.Shell.Library!.Reveal(session.Game("Cinder Accord"));
        await session.SettleAsync(() => session.Shell.Library.HasDetail);
        Check();
        foreach (var page in Enum.GetValues<Destination>().Where(p => p != Destination.Library))
        {
            await session.GoAsync(page);
            Check();
        }
        Assert.Empty(missing);
        Assert.True(correct > 1);
    }

    [Fact]
    public void Each_destination_and_action_has_its_own_score()
    {
        var pages = Enum.GetValues<Destination>();
        Assert.Equal(pages.Length, pages.Select(ShellViewModel.PageSound).Distinct().Count());
        var notes = ActionScore.Notes;
        Assert.Equal(notes.Length, notes.Select(n => (n.Root, n.Answer, n.Delay)).Distinct().Count());
        for (var i = 0; i < notes.Length; i++)
        {
            Assert.Equal(i, ActionScore.Find(notes[i].Action));
            Assert.Contains(Instruments.Get(Cue.Action, i), sample => sample > 0.05f);
        }
    }

    [AvaloniaFact]
    public async Task Canon_follows_controls_instead_of_speed_or_child_visuals()
    {
        await using var session = await UiSession.OpenAsync();
        var cards = session.All<GameCardView>().OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X).Take(3).ToArray();
        var song = new HoverSong();
        var heard = new List<int>();
        session.Window.AddHandler(Avalonia.Input.InputElement.PointerMovedEvent, (_, e) =>
        {
            if (song.Enter(e.Source as Visual) is { } beat) heard.Add(beat);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        void Hover(Control control, double fraction)
        {
            var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height * fraction), session.Window);
            session.Window.MouseMove(at!.Value);
        }
        Hover(cards[0], 0.3);
        Hover(cards[0], 0.88);
        await Task.Delay(235);
        Hover(cards[1], 0.3);
        Hover(cards[2], 0.3);
        Hover(cards[0], 0.3);
        Hover(session.Find<Button>("Shuffle"), 0.5);
        Assert.Equal([0, 1, 2, 3, 4], heard);
        Assert.Null(song.Enter(session.Window));
        Assert.Null(song.Enter(new Button { IsEnabled = false }));
        var menu = new MenuItem();
        Assert.Equal(5, song.Enter(menu));
        Assert.Null(song.Enter(menu));
        for (var i = 6; i <= Canon.Length; i++)
            Assert.Equal(i % Canon.Length, song.Enter(cards[i % 3]));
        Assert.Equal([16, 14, 12, 11, 9, 7, 9, 11], Enumerable.Range(0, 8).Select(Canon.Lead));
        Assert.Equal(Canon.Lead(0), Canon.Echo(8));
        Assert.NotEqual(Instruments.Get(Cue.Ensemble, 8), Instruments.Get(Cue.Melody, 8));
    }

    [Fact]
    public void Startup_draws_from_every_playable_tune_and_preserves_off_and_fixed_choices()
    {
        var random = new Random(357);
        var saved = AppSettings.Default with { Tune = HoverTune.Jupiter };
        var draws = Enumerable.Range(0, 2000).Select(_ => Songbook.AtStartup(saved, random)).ToHashSet();
        Assert.Equal(36, draws.Count);
        Assert.DoesNotContain(HoverTune.Off, draws);
        Assert.Equal(Enum.GetValues<HoverTune>().Length, Songbook.Menu.Select(s => s.Id).Distinct().Count());
        Assert.Equal(HoverTune.Off, Songbook.AtStartup(saved with { Tune = HoverTune.Off }, random));
        Assert.Equal(HoverTune.Jupiter, Songbook.AtStartup(saved with { RandomizeTune = false }, random));
        var greensleeves = Songbook.Find(HoverTune.Greensleeves).Notes;
        Assert.Equal([-5, -2, 0, 2, 4, 2], greensleeves[..6]);
        Assert.Equal(greensleeves[..6], greensleeves[19..25]);
        Assert.Equal([7, 4, 0, 4, 7], Songbook.Find(HoverTune.MountainKing).Notes[^5..]);
        Assert.Equal([5, 8, 10, 13, 12, 8], Songbook.Find(HoverTune.Jupiter).Notes[..6]);
    }

    [AvaloniaFact]
    public async Task Random_music_survives_volume_changes_without_overwriting_the_manual_choice()
    {
        await using var session = await UiSession.OpenAsync(false);
        var settings = session.Shell.Settings!;
        var opening = settings.Song.Id;
        Assert.NotEqual(HoverTune.Off, opening);
        Assert.Equal(opening, Sound.Tune);
        settings.Volume = 18;
        await settings.Pending;
        Assert.Equal(opening, Sound.Tune);
        var saved = await session.Services.Settings.LoadAsync(default);
        Assert.Equal(HoverTune.Canon, saved.Tune);
        Assert.True(saved.RandomizeTune);
        settings.RandomizeTune = false;
        Assert.Equal(HoverTune.Canon, Sound.Tune);
        settings.Song = Songbook.Find(HoverTune.OdeToJoy);
        await settings.Pending;
        saved = await session.Services.Settings.LoadAsync(default);
        Assert.False(saved.RandomizeTune);
        Assert.Equal(HoverTune.OdeToJoy, saved.Tune);
        settings.RandomizeTune = true;
        settings.Song = Songbook.Find(HoverTune.Off);
        await settings.Pending;
        saved = await session.Services.Settings.LoadAsync(default);
        Assert.True(saved.RandomizeTune);
        Assert.Equal(HoverTune.Off, Songbook.AtStartup(saved, Random.Shared));
    }

    [AvaloniaFact]
    public async Task Hover_tracks_are_independent_and_ignore_small_edge_crossings()
    {
        await using var session = await UiSession.OpenAsync();
        Assert.NotNull(session.Window.Icon);
        await session.GoAsync(Destination.Settings);
        Assert.Empty(session.All<Rift>());
        var music = session.Find<ComboBox>("HoverMusic");
        Assert.Equal(37, music.ItemCount);
        var randomize = session.Find<CheckBox>("RandomizeTune");
        Assert.True(randomize.IsChecked);
        randomize.IsChecked = false;
        Assert.Equal(HoverTune.Canon, Sound.Tune);
        var settings = session.Shell.Settings!;
        var hover = new HoverSong();
        var button = new Button();
        Assert.Equal(0, hover.Enter(button, new Point(30, 8)));
        Assert.Null(hover.Enter(null, new Point(31, 8)));
        Assert.Null(hover.Enter(button, new Point(29, 8)));
        Assert.Null(hover.Enter(null, new Point(45, 8)));
        Assert.Equal(1, hover.Enter(button, new Point(29, 8)));
        foreach (var song in Songbook.Songs.Skip(1))
        {
            music.SelectedItem = song;
            await settings.Pending;
            Assert.Equal(song.Id, (await session.Services.Settings.LoadAsync(default)).Tune);
            Assert.Equal(JuiceLevel.Standard, Motion.Level);
            if (song.Id == HoverTune.Off)
            {
                Assert.Null(hover.Enter(new Button(), tune: song.Id));
                continue;
            }
            for (var i = 0; i < song.Length; i++)
            {
                Assert.Equal(i, hover.Enter(new Button(), tune: song.Id));
                Assert.Contains(Instruments.Get(song.Voice, song.Sample(i)), sample => sample > 0.05f);
            }
        }
        music.SelectedItem = Songbook.Find(HoverTune.Toccata);
        settings.Level = JuiceLevel.Deranged;
        await settings.Pending;
        Assert.Equal(HoverTune.Toccata, Sound.Tune);
        Assert.Equal(Songbook.Find(HoverTune.Toccata), music.SelectedItem);
        await session.CaptureAsync("orchestra-settings");
    }

    [AvaloniaFact]
    public async Task Thumb_stretches_compresses_and_recovers_without_moving_its_bounds()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Tonight);
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var slider = session.Find<Slider>("MoodIntensity");
        var thumb = slider.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.Thumb>().Single();
        var face = thumb.GetVisualChildren().OfType<Control>().First();
        var size = thumb.Bounds.Size;
        var touch = SliderTouch.For(slider);
        touch.Hold(true);
        touch.Moved(50, 51);
        var slow = touch.Stretch;
        touch.Moved(51, 90);
        Assert.True(touch.Stretch > slow);
        var scale = Assert.IsType<ScaleTransform>(face.RenderTransform);
        Assert.True(scale.ScaleX > scale.ScaleY);
        slider.Value = 100;
        Assert.True(scale.ScaleX < scale.ScaleY);
        Assert.True(session.All<SparkLayer>().Single().Playing > 0);
        touch.Hold(false);
        await session.SettleAsync(() => touch.Stretch == 0 && touch.Size == 1);
        Assert.Equal(size, thumb.Bounds.Size);
        Assert.Equal(1, scale.ScaleX);
        Motion.Configure(new(MotionPreference.Reduced, JuiceLevel.Deranged, false));
        touch.Hold(true);
        slider.Value = 0;
        Assert.Equal(0, touch.Stretch);
    }

    [AvaloniaFact]
    public async Task Purgatory_opens_a_rift_and_undo_returns_the_cover()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var layer = session.All<DecisionLayer>().Single();
        var id = ((GameCardViewModel)session.All<GameCardView>().First().DataContext!).Id;
        await session.Workspace.RunAsync(token => session.Services.Curation.SendToPurgatoryAsync([id], token));
        await session.SettleAsync(() => layer.Playing == Cue.Banish);
        Assert.True(session.Workspace.View[id].Game.IsExcluded);
        Assert.False(layer.IsHitTestVisible);
        Assert.Single(layer.Children.OfType<Rift>());
        await session.CaptureAsync("orchestra-purgatory");
        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => layer.Playing == Cue.Return);
        Assert.False(session.Workspace.View[id].Game.IsExcluded);
        await session.SettleAsync(() => layer.Playing == null);
        Assert.Empty(layer.Children);
        await session.Workspace.RunAsync(token => session.Services.Curation.SendToPurgatoryAsync([id], token));
        await session.SettleAsync(() => layer.Playing == Cue.Banish);
        await session.GoAsync(Destination.Settings);
        Assert.Empty(layer.Children);
    }

    [AvaloniaFact]
    public async Task Low_intensity_weaves_auroras_with_the_other_moods()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        await session.GoAsync(Destination.Tonight);
        var sky = session.All<NightSky>().Single();
        void Set(Trait trait, double value) => session.Shell.Tonight!.Moods.Single(m => m.Trait == trait).Value = value;
        Set(Trait.Intensity, 0);
        Set(Trait.Thinking, 0);
        Set(Trait.Novelty, 95);
        Set(Trait.Commitment, 90);
        var calm = sky.Read();
        Assert.Equal(1, calm.Calm);
        Assert.Equal(0, calm.Shells);
        await session.CaptureAsync("aurora-thinking");
        Set(Trait.Thinking, 100);
        Set(Trait.Session, 95);
        Set(Trait.Novelty, 42);
        Set(Trait.Neglect, 100);
        Assert.True(sky.Read().Period > calm.Period);
        Assert.NotEqual(calm.Tint(75), sky.Read().Tint(75));
        await session.CaptureAsync("aurora-vibing");
        Set(Trait.Intensity, 100);
        Assert.Equal(0, sky.Read().Calm);
    }

    [Fact]
    public void Slider_caps_resolve_down_and_up()
    {
        static int Crossings(float[] samples)
        {
            var count = 0;
            for (var i = 2; i < Sound.Rate / 3; i += 2)
                if (samples[i - 2] < 0 && samples[i] >= 0) count++;
            return count;
        }
        Assert.True(Crossings(Instruments.Get(Cue.HighEdge)) > 3 * Crossings(Instruments.Get(Cue.LowEdge)));
        Assert.True(Crossings(Instruments.Get(Cue.Tick, 9)) > Crossings(Instruments.Get(Cue.Tick, 1)));
    }

    [AvaloniaFact]
    public async Task Wind_turns_on_the_horizontal_axis_and_returns_to_rest()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var card = session.All<GameCardView>().First();
        var original = card.Bounds;
        var face = Assert.IsType<Border>(card.Child);
        var peak = 0d;
        var pitched = false;
        void Check(TimeSpan time)
        {
            peak = Math.Max(peak, card.Pitch);
            if (face.RenderTransform is MatrixTransform matrix)
            {
                pitched |= Math.Abs(matrix.Matrix.M23) > 0 && matrix.Matrix.M13 == 0;
                session.Window.RequestAnimationFrame(Check);
            }
        }
        card.Gust(0.55);
        session.Window.RequestAnimationFrame(Check);
        await session.SettleAsync(() => peak > 15 && card.Pitch == 0);
        Assert.InRange(peak, 15, 50);
        peak = 0;
        card.Gust(7);
        session.Window.RequestAnimationFrame(Check);
        await session.SettleAsync(() => peak > 180 && card.Pitch == 0);
        Assert.True(pitched);
        Assert.Equal(original, card.Bounds);
        Assert.Null(face.RenderTransform);
    }

    [AvaloniaFact]
    public async Task Empty_space_leaves_ink_and_menus_keep_their_commands()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        var ink = session.All<PointerInk>().Single();
        var sparks = session.All<SparkLayer>().Single();
        var baseline = sparks.Playing;
        ink.Move(new Point(8, 480), session.Window);
        ink.Move(new Point(22, 490), session.Window);
        Assert.Equal(2, ink.Samples);
        Assert.Equal(baseline, sparks.Playing);
        ink.Press(new Point(22, 490), false, session.Window);
        Assert.Equal(1, ink.Drops);
        Assert.False(ink.IsHitTestVisible);
        ink.Move(new Point(50, 20), session.Find<Button>("Shuffle"));
        Assert.Equal(baseline + 1, sparks.Playing);
        var library = session.Shell.Library!;
        library.Reveal(session.Game("Cinder Accord"));
        var menu = LibraryPage.Actions(library);
        var mark = menu.Items.OfType<MenuItem>().First();
        Assert.Equal("Mark as", Assert.IsType<TextBlock>(mark.Header).Text);
        Assert.All(mark.Items.OfType<MenuItem>(), choice => Assert.NotNull(choice.Command));
        menu.Open(session.All<GameCardView>().First());
        await session.SettleAsync(() => menu.IsOpen);
        Assert.NotNull(Assert.IsType<TextBlock>(mark.Header).RenderTransform);
        menu.Close();
    }

    [AvaloniaFact]
    public async Task The_pin_tracks_the_new_row_as_it_glides()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        await session.GoAsync(Destination.Backlog);
        var list = session.Find<ListBox>("BacklogList");
        var layer = session.All<DecisionLayer>().Single();
        var id = session.Game("Cinder Accord");
        var aligned = false;
        var frames = 0;
        void Observe(TimeSpan time)
        {
            if (layer.Playing != Cue.Pin || ++frames > 150) return;
            var cover = list.GetVisualDescendants().OfType<CoverView>().FirstOrDefault(c => c.Game == id);
            var pin = layer.Children.FirstOrDefault();
            if (pin is { Opacity: > 0 } && cover != null &&
                pin.TranslatePoint(new Point(19, 19), layer) is { } p &&
                cover.TranslatePoint(new Point(cover.Bounds.Width / 2, cover.Bounds.Height / 2), layer) is { } c)
                aligned |= ((Vector)(p - c)).Length < 3;
            session.Window.RequestAnimationFrame(Observe);
        }
        session.Workspace.Changing += (_, _) => session.Window.RequestAnimationFrame(Observe);
        await session.Services.Curation.PinAsync([id]);
        await session.SettleAsync(() => aligned);
        Assert.True(session.Workspace.View[id].Backlog.IsPinned);
    }

    [Fact]
    public void Every_cue_produces_finite_distinct_audio_and_stops()
    {
        var signatures = new HashSet<double>();
        foreach (var kind in Enum.GetValues<Cue>())
        {
            var step = Instruments.Pitched(kind) ? Songbook.Songs.First(s => s.Voice == kind).Notes[0] : 4;
            var samples = Instruments.Get(kind, step);
            var voice = new Sound.Voice(kind, samples);
            var rendered = new float[samples.Length];
            for (var i = 0; i < samples.Length; i += 960)
                voice.Add(rendered.AsSpan(i, Math.Min(960, samples.Length - i)));
            Assert.True(voice.Done);
            Assert.True(rendered.AsSpan().SequenceEqual(samples));
            Assert.Equal(0f, samples[^1]);
            var energy = samples.Sum(sample => (double)sample * sample);
            Assert.InRange(energy, 0.1, samples.Length);
            Assert.True(signatures.Add(energy));
        }
    }

    [AvaloniaFact]
    public async Task A_deranged_deck_can_be_reshuffled_then_settles_and_the_pick_can_be_accepted()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        await session.SettleAsync(() => session.All<GameCardView>().All(c => c.RenderTransform!.Value == Matrix.Identity));
        var button = session.Find<Button>("Shuffle");
        var at = button.TranslatePoint(new Point(12, 12), session.Window)!.Value;
        var original = session.Shell.Library!.Items.Select(c => c.Title).Order().ToArray();
        session.Window.MouseMove(at);
        session.Window.MouseDown(at, MouseButton.Left);
        session.Window.MouseUp(at, MouseButton.Left);
        Assert.Equal(SortOption.Shuffled, session.Shell.Library.Sort);
        // Invoke immediately so even a slow renderer interrupts an active deal.
        for (var i = 0; i < 2; i++)
        {
            session.Shell.Library.ShuffleCommand.Execute(null);
            Assert.Contains(session.All<GameCardView>(), c => c.Tilt.Away != default);
        }
        Assert.True(session.All<LibraryPage>().Single().Streak > 0);
        var spun = false;
        void DuringSpin(TimeSpan now)
        {
            if (session.All<GameCardView>().Any(c => Math.Abs(c.RenderTransform!.Value.M12) > 0.72))
            {
                spun = true;
                using var frame = session.Window.GetLastRenderedFrame();
                Directory.CreateDirectory(UiSession.ScreenshotDirectory);
                frame?.Save(Path.Combine(UiSession.ScreenshotDirectory, "juice-spin.png"), Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
            }
            else if (session.All<GameCardView>().Any(c => c.Tilt.Away != default))
                session.Window.RequestAnimationFrame(DuringSpin);
        }
        session.Window.RequestAnimationFrame(DuringSpin);
        await session.CaptureAsync("juice-deck");
        Assert.True(spun);
        await session.SettleAsync(() => session.All<GameCardView>().All(c => c.Tilt.Away == default), 8000);
        Assert.Equal(original, session.Shell.Library.Items.Select(c => c.Title).Order());
        await session.GoAsync(Destination.Tonight);
        var page = session.Shell.Tonight!;
        page.Moods.Single(m => m.Trait == Trait.Intensity).Value = 100;
        var sky = session.All<NightSky>().Single();
        var thinking = page.Moods.Single(m => m.Trait == Trait.Thinking);
        thinking.Value = 0;
        Assert.Equal(1, sky.Read().Geometry);
        Assert.True(sky.Read().Shells >= 8);
        await session.CaptureAsync("juice-geometry");
        var quick = sky.Read().Period;
        thinking.Value = 100;
        Assert.Equal(1, sky.Read().Vibe);
        Assert.True(sky.Read().Period > quick);
        await session.CaptureAsync("juice-vibe");
        thinking.ClearCommand.Execute(null);
        await session.CaptureAsync("juice-mood");
        page.CommitCommand.Execute(null);
        page.Arrive();
        await session.SettleAsync();
        await page.AcceptCommand.ExecuteAsync(null);
        await session.SettleAsync(() => page.IsAccepted && session.All<Border>().Any(b => b.Name == "TonightSeal"));
        await session.CaptureAsync("juice-accepted");
        page.ChangeMoodCommand.Execute(null);
        Assert.Equal(TonightStage.Mood, page.Stage);
    }

    [AvaloniaFact]
    public async Task Proximity_bulk_checks_artwork_and_a_shake_respond_without_moving_the_grid()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Unrestrained, false));
        await session.SettleAsync(() => session.All<GameCardView>().All(c => c.RenderTransform!.Value == Matrix.Identity));
        var row = session.All<GameCardView>().OrderBy(c => c.Bounds.Y).ThenBy(c => c.Bounds.X).Take(2).ToArray();
        var bounds = row[1].Bounds;
        var pointer = row[0].TranslatePoint(new Point(row[0].Bounds.Width - 8, 50), session.Window)!.Value;
        session.Window.MouseMove(pointer);
        await session.SettleAsync(() => row[1].RenderTransform!.Value != Matrix.Identity);
        Assert.Equal(bounds, row[1].Bounds);
        session.Window.MouseMove(new Point(2, 2));
        session.Shell.Library!.SelectAll();
        await session.CaptureAsync("juice-bulk");
        Assert.All(row, card => Assert.True(card.Check.IsVisible));
        var sparks = session.All<SparkLayer>().Single();
        await session.SettleAsync(() => sparks.Playing == 0);
        var shake = new Shake();
        shake.Track(row[0], new Point(24, 24));
        shake.Track(row[0], new Point(65, 24));
        shake.Track(row[0], new Point(24, 24));
        Assert.True(sparks.Playing > 0);

        var picture = new CoverView { Width = 250, Height = 120, Game = session.Game("Hollowmere"), Title = "Hollowmere" };
        ((Panel)session.Window.Content!).Children.Add(picture);
        await session.SettleAsync();
        picture.Source = session.Services.Artwork.PathFor(session.Workspace.View[session.Game("Hollowmere")]);
        Assert.True(picture.IsFlipping);
        await session.SettleAsync(() => !picture.IsFlipping);
        Assert.NotNull(picture.Picture.Image);
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Reduced, false));
        session.Shell.Library.ShuffleCommand.Execute(null);
        Assert.All(session.All<GameCardView>(), c => Assert.Equal(default, c.Tilt.Away));
    }

    [AvaloniaFact]
    public async Task Saved_decisions_animate_in_both_directions()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Unrestrained, false));
        var layer = session.All<DecisionLayer>().Single();
        var id = session.Game("Hollowmere");
        await session.Services.Curation.PinAsync([id]);
        await session.SettleAsync(() => layer.Playing == Cue.Pin);
        await session.Services.Curation.RemoveFromBacklogAsync([id]);
        await session.SettleAsync(() => layer.Playing == Cue.Paper);
        await session.GoAsync(Destination.Duplicates);
        var pair = session.Shell.Duplicates!.Candidates[0];
        var other = session.Shell.Duplicates.Candidates[1];
        var merging = pair.MergeIntoFirstCommand.ExecuteAsync(null);
        // The press is answered at once, before the merge is saved.
        Assert.Equal(Cue.Fuse, layer.Playing);
        Assert.Same(other, Assert.Single(session.Shell.Duplicates.Candidates));
        var actor = layer.Children[0];
        await merging;
        await session.SettleAsync(() => session.Workspace.View.Find(pair.Second.Id) is null);
        // The saved library neither starts the effect over nor rebuilds the cards that did not change.
        Assert.Same(actor, layer.Children[0]);
        Assert.Same(other, Assert.Single(session.Shell.Duplicates.Candidates));
        await session.CaptureAsync("juice-merge");
        await session.Workspace.UndoLatestAsync();
        await session.SettleAsync(() => layer.Playing == Cue.Split);
        Assert.NotNull(session.Workspace.View.Find(pair.Second.Id));
    }
}
