using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>Hovering a row, typing a word and holding a key all get an answer, as a click does.</summary>
public sealed class TypingTests : IDisposable
{
    public void Dispose() => Motion.Configure(AppSettings.Default);

    private static async Task TypeAsync(UiSession session, TextBox box, string text)
    {
        Assert.True(box.Focus());
        foreach (var letter in text)
        {
            session.Window.KeyTextInput(letter.ToString());
            await session.SettleAsync();
        }
    }

    private static async Task BackspaceAsync(UiSession session)
    {
        session.Window.KeyPressQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Backspace, RawInputModifiers.None);
        await session.SettleAsync();
    }

    [AvaloniaFact]
    public async Task Each_key_pushes_the_box_and_erasing_pulls_it_in()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Deranged, false));
        await session.GoAsync(Destination.Library);
        var box = session.Find<TextBox>("LibrarySearch");
        var body = Typing.For(box);

        Assert.True(box.Focus());
        await session.SettleAsync();
        body.TakeReach();
        session.Window.KeyTextInput("c");
        await session.SettleAsync();
        Assert.Equal(1, body.Keys);
        Assert.Equal("c", box.Text);
        Assert.True(body.TakeReach().Out > 1, "A key should push the box outward.");

        await TypeAsync(session, box, "in");
        Assert.Equal(3, body.Keys);
        body.TakeReach();
        await BackspaceAsync(session);
        Assert.Equal("ci", box.Text);
        Assert.True(body.TakeReach().In < 1, "Erasing should pull the box inward.");
    }

    [AvaloniaFact]
    public async Task A_search_that_finds_nothing_shakes_gently_and_finding_again_pops()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Tags);
        var box = session.Find<TextBox>("TagSearch");

        await TypeAsync(session, box, "str");
        Assert.False(session.Shell.Tags!.IsEmpty);
        Assert.False(Refuse.IsShaking(box));

        await TypeAsync(session, box, "z");
        Assert.True(session.Shell.Tags.IsEmpty);
        Assert.True(Refuse.IsShaking(box));
        await session.SettleAsync(() => !Refuse.IsShaking(box));

        await BackspaceAsync(session);
        Assert.False(session.Shell.Tags.IsEmpty);
        Assert.False(Refuse.IsShaking(box));
        Assert.Equal(1, Typing.For(box).Founds);
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_typing_still_sounds_but_nothing_moves()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Reduced, JuiceLevel.Deranged, false));
        await session.GoAsync(Destination.Tags);
        var box = session.Find<TextBox>("TagSearch");

        await TypeAsync(session, box, "strz");
        Assert.Equal(4, Typing.For(box).Keys);
        Assert.Equal(1, Typing.For(box).Size);
        Assert.False(Refuse.IsShaking(box));
    }

    [AvaloniaFact]
    public async Task A_list_row_leans_toward_the_pointer_and_back()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Tags);
        var row = session.All<ListBoxItem>().First();
        var body = Touch.For(row)!;

        var centre = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), session.Window)!.Value;
        session.Window.MouseMove(centre);
        await session.SettleAsync(() => body.Lean > 3);

        session.Window.MouseMove(new Point(5, 5));
        Assert.False(row.IsPointerOver);
        // Each settle also lays the window out, which the spring's frames need here.
        for (var pass = 0; pass < 40 && Math.Abs(body.Lean) >= 0.05; pass++) await session.SettleAsync();
        Assert.True(Math.Abs(body.Lean) < 0.05);
    }

    [AvaloniaFact]
    public async Task Holding_space_presses_a_button_down_until_it_is_let_go()
    {
        await using var session = await UiSession.OpenAsync();
        Motion.Configure(new(MotionPreference.Full, JuiceLevel.Standard, false));
        await session.GoAsync(Destination.Tags);
        var filter = session.Find<Avalonia.Controls.Primitives.ToggleButton>("TagFilterSilent");
        var body = Touch.For(filter)!;
        Assert.True(filter.Focus());

        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await session.SettleAsync(() => body.Size < 0.99);
        Assert.False(session.Shell.Tags!.Filters.Single(item => item.Filter == Features.Tags.TagFilter.Silent).IsChosen);

        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await session.SettleAsync(() => session.Shell.Tags.Filters.Single(item => item.Filter == Features.Tags.TagFilter.Silent).IsChosen);
    }
}
