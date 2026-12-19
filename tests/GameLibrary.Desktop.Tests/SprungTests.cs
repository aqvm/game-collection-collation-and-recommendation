using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>The last timed fades, now on springs: they rise, can turn back halfway, and arrive at once with motion reduced.</summary>
public sealed class SprungTests : IDisposable
{
    public void Dispose() => Motion.Preference = MotionPreference.System;

    private static async Task<UiSession> OpenAsync(MotionPreference motion)
    {
        var session = await UiSession.OpenAsync();
        Motion.Preference = motion;
        return session;
    }

    private static Point Middle(UiSession session, Control control, double x = 0.5, double y = 0.5)
        => control.TranslatePoint(new Point(control.Bounds.Width * x, control.Bounds.Height * y), session.Window)!.Value;

    [Fact]
    public void A_shadow_between_two_is_partway_in_every_part()
    {
        var half = Sprung.Between(Shadows.Card, Shadows.Lifted, 0.5)[0];
        var (rest, lifted) = (Shadows.Card[0], Shadows.Lifted[0]);
        Assert.Equal((rest.OffsetY + lifted.OffsetY) / 2, half.OffsetY, 3);
        Assert.Equal((rest.Blur + lifted.Blur) / 2, half.Blur, 3);
        Assert.InRange(half.Color.A, Math.Min(rest.Color.A, lifted.Color.A), Math.Max(rest.Color.A, lifted.Color.A));
        Assert.Equal(rest, Sprung.Between(Shadows.Card, Shadows.Lifted, 0)[0]);
        Assert.True(Sprung.Between(Shadows.Card, Shadows.Lifted, 1.3)[0].Blur > 0);
    }

    [AvaloniaFact]
    public async Task A_card_rises_on_a_spring_turns_back_and_its_ring_and_the_page_light_follow()
    {
        await using var session = await OpenAsync(MotionPreference.Full);
        var card = session.All<GameCardView>().First(view => Middle(session, view, y: 0).Y > 180);

        session.Window.MouseMove(Middle(session, card));
        var peak = 0d;
        await session.SettleAsync(() => (peak = Math.Max(peak, card.Lifted)) > 0.95);
        session.Window.MouseMove(new Point(2, 2));
        await session.SettleAsync(() => card.Lifted < 0.01);

        var library = session.Shell.Library!;
        var page = session.All<LibraryPage>().Single();
        library.Reveal(((GameCardViewModel)card.DataContext!).Id);
        await session.SettleAsync(() => library.HasDetail);
        await session.SettleAsync(() => card.Ringed > 0.99);
        Assert.True(page.Glow.Goal > 0);
        await session.SettleAsync(() => Math.Abs(page.Glow.Strength - page.Glow.Goal) < 0.005);
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_the_fades_arrive_at_once()
    {
        await using var session = await OpenAsync(MotionPreference.Reduced);
        var card = session.All<GameCardView>().First(view => Middle(session, view, y: 0).Y > 180);
        session.Window.MouseMove(Middle(session, card));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, card.Lifted);

        var library = session.Shell.Library!;
        library.Reveal(((GameCardViewModel)card.DataContext!).Id);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, card.Ringed);
        var page = session.All<LibraryPage>().Single();
        Assert.Equal(page.Glow.Goal, page.Glow.Strength);
    }
}
