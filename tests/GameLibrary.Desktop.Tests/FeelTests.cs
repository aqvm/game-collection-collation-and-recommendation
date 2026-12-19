using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Backlog;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>How the app answers the hand, and that nothing but movement is lost when motion is reduced.</summary>
public sealed class FeelTests : IDisposable
{
    public void Dispose() => Motion.Preference = MotionPreference.System;

    private static async Task<UiSession> OpenAsync(MotionPreference motion = MotionPreference.Full)
    {
        var session = await UiSession.OpenAsync();
        Motion.Preference = motion;
        return session;
    }

    private static Point Middle(UiSession session, Control control, double x = 0.5, double y = 0.5)
        => control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), session.Window)!.Value;

    [Fact]
    public void A_spring_arrives_rests_and_keeps_its_speed_when_redirected()
    {
        foreach (var feel in new[] { Feel.Responsive, Feel.Settling, Feel.Playful })
        {
            var spring = new Spring(feel) { Target = 1 };
            for (var frame = 0; frame < 6; frame++)
                spring.Advance(TimeSpan.FromMilliseconds(16));
            Assert.InRange(spring.Value, 0.05, 1.5);

            var speed = spring.Velocity;
            spring.Target = -1;
            Assert.Equal(speed, spring.Velocity);

            for (var frame = 0; frame < 120; frame++)
                spring.Advance(TimeSpan.FromMilliseconds(16));
            Assert.True(spring.IsSettled);
            Assert.Equal((-1, 0), (spring.Value, spring.Velocity));
        }
    }

    [Fact]
    public void A_long_stall_never_throws_a_spring_off()
    {
        var spring = new Spring(Feel.Playful) { Target = 1 };
        for (var frame = 0; frame < 200; frame++)
        {
            spring.Advance(TimeSpan.FromSeconds(3));
            Assert.InRange(spring.Value, -1, 2);
        }
        Assert.Equal(1, spring.Value);
    }

    [AvaloniaFact]
    public async Task A_cover_leans_toward_the_pointer_and_rests_when_it_leaves()
    {
        await using var session = await OpenAsync();
        var card = session.All<GameCardView>().First(view => Middle(session, view, y: 0).Y > 180);
        Matrix Leaning() => card.RenderTransform!.Value;

        session.Window.MouseMove(Middle(session, card, 0.9, 0.15));
        await session.SettleAsync(() => Leaning() != Matrix.Identity);
        await session.CaptureAsync("22-cover-leaning");
        var right = Leaning();

        session.Window.MouseMove(Middle(session, card, 0.1, 0.15));
        await session.SettleAsync(() => Math.Sign(Leaning().M13) == -Math.Sign(right.M13) && Leaning().M13 != 0);

        session.Window.MouseMove(new Point(2, 2));
        await session.SettleAsync(() => Leaning() == Matrix.Identity);
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_a_cover_keeps_still()
    {
        await using var session = await OpenAsync(MotionPreference.Reduced);
        var card = session.All<GameCardView>().First(view => Middle(session, view, y: 0).Y > 180);

        session.Window.MouseMove(Middle(session, card, 0.9, 0.3));
        await session.SettleAsync();

        Assert.True(card.IsPointerOver);
        Assert.Equal(Matrix.Identity, card.RenderTransform!.Value);
    }

    [AvaloniaTheory]
    [InlineData(MotionPreference.Full)]
    [InlineData(MotionPreference.Reduced)]
    public async Task Dragging_a_pinned_row_opens_a_gap_and_dropping_it_saves_the_order(MotionPreference motion)
    {
        await using var session = await OpenAsync(motion);
        var backlog = await PinThreeAsync(session);
        string[] before = [.. backlog.Rows.Where(row => row.IsPinned).Select(row => row.Title)];

        var surface = Surface(session, before[0]);
        var below = Surface(session, before[1]);
        var grip = Middle(session, surface.GetVisualDescendants().OfType<Border>().First(border => border is { Width: 22, Cursor: not null }));
        var height = surface.Bounds.Height;
        session.Window.MouseDown(grip, MouseButton.Left);
        session.Window.MouseMove(grip + new Vector(0, 10));
        session.Window.MouseMove(grip + new Vector(0, height * 1.1));
        await session.SettleAsync(() => Shift(below) < -height * 0.95);
        Assert.Equal(height * 1.1, Shift(surface), 1.0);
        AssertSeen(session, surface);
        AssertSeen(session, below);
        await Task.Delay(700);
        await session.SettleAsync();
        Assert.DoesNotContain(session.Window.GetVisualDescendants().OfType<Control>(), ToolTip.GetIsOpen);
        Assert.Equal(0, Shift(Surface(session, before[2])));
        if (motion == MotionPreference.Full)
            await session.CaptureAsync("23-backlog-dragging");

        session.Window.MouseUp(grip + new Vector(0, height * 1.1), MouseButton.Left);
        await session.SettleAsync(() => backlog.Rows[0].Title == before[1]);
        Assert.Equal([before[1], before[0], before[2]], backlog.Rows.Where(row => row.IsPinned).Select(row => row.Title));
        await session.SettleAsync(() => before.All(title => Shift(Surface(session, title)) == 0));
    }

    [AvaloniaFact]
    public async Task A_row_put_back_where_it_was_changes_nothing()
    {
        await using var session = await OpenAsync();
        var backlog = await PinThreeAsync(session);
        var rows = backlog.Rows;
        var surface = Surface(session, rows[1].Title);
        var grip = Middle(session, surface.GetVisualDescendants().OfType<Border>().First(border => border is { Width: 22, Cursor: not null }));

        session.Window.MouseDown(grip, MouseButton.Left);
        session.Window.MouseMove(grip + new Vector(0, 60));
        await session.SettleAsync();
        session.Window.MouseMove(grip + new Vector(0, 8));
        session.Window.MouseUp(grip + new Vector(0, 8), MouseButton.Left);

        await session.SettleAsync(() => rows.Where(row => row.IsPinned).All(row => Shift(Surface(session, row.Title)) == 0));
        Assert.Same(rows, backlog.Rows);
        await session.SettleAsync(() => surface.ZIndex == 0);
    }

    [AvaloniaTheory]
    [InlineData(MotionPreference.Full)]
    [InlineData(MotionPreference.Reduced)]
    public async Task Finishing_a_game_is_marked_once_and_gets_out_of_the_way(MotionPreference motion)
    {
        await using var session = await OpenAsync(motion);
        var library = session.Shell.Library!;
        library.Reveal(session.Game("Ironbloom Tactics"));
        await session.SettleAsync(() => library.HasDetail);
        var celebration = session.Find<CelebrationLayer>("Celebration");
        Task Mark(LifecycleState state) => ((CommunityToolkit.Mvvm.Input.IAsyncRelayCommand)library.Detail!.Lifecycle.Single(option => option.State == state).Choose).ExecuteAsync(null);

        await Mark(LifecycleState.Paused);
        Assert.True(celebration.IsPlaying);
        Assert.Equal(MomentKind.Pause, celebration.Kind);

        await Mark(LifecycleState.Done);
        Assert.True(celebration.IsPlaying);
        Assert.Equal(motion == MotionPreference.Full, celebration.PiecesInTheAir > 0);
        Assert.False(celebration.IsHitTestVisible);
        Assert.Equal(motion == MotionPreference.Full, celebration.Spin(celebration.Centre));
        Assert.False(celebration.Spin(new Point(0, 0)));
        for (var frame = 0; frame < 12; frame++)
            await session.SettleAsync();
        await session.CaptureAsync(motion == MotionPreference.Full ? "24-finished" : "25-finished-reduced");
        await session.SettleAsync(() => !celebration.IsPlaying);

        await session.SettleAsync(() => library.Detail!.State == LifecycleState.Done);
        await Mark(LifecycleState.Done);
        Assert.False(celebration.IsPlaying);
    }

    private static async Task<BacklogViewModel> PinThreeAsync(UiSession session)
    {
        await session.GoAsync(Destination.Backlog);
        var backlog = session.Shell.Backlog!;
        await session.Services.Curation.PinAsync([session.Game("Cinder Accord"), session.Game("Hollowmere")]);
        await session.SettleAsync(() => backlog.Rows.Count(row => row.IsPinned) == 3);
        await session.SettleAsync(() => backlog.Rows.Where(row => row.IsPinned).All(row => Shift(Surface(session, row.Title)) == 0));
        return backlog;
    }

    private static Border Surface(UiSession session, string title)
        => session.Find<ListBox>("BacklogList").GetVisualDescendants().OfType<TextBlock>().First(text => text.Text == title)
            .GetVisualAncestors().OfType<Border>().First(border => border.RenderTransform is TransformGroup);

    /// <summary>The row is drawn where it appears to be, not clipped away or behind another row. Empty containers on top hide nothing.</summary>
    private static void AssertSeen(UiSession session, Border surface)
    {
        var drawn = session.Window.GetVisualsAt(Middle(session, surface)).FirstOrDefault(visual => visual is not (ListBoxItem or ContentPresenter));
        Assert.NotNull(drawn);
        Assert.Contains(surface, drawn.GetSelfAndVisualAncestors());
    }

    private static double Shift(Border surface) => ((TransformGroup)surface.RenderTransform!).Children.OfType<TranslateTransform>().Single().Y;
}
