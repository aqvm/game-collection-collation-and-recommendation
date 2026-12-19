using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>Checks made on every page: names for a screen reader, reach by keyboard, contrast, stillness and silence.</summary>
public sealed class AccessibilityTests : IDisposable
{
    public void Dispose()
    {
        Motion.Preference = MotionPreference.System;
        Sound.Configure(new AppSettings(MotionPreference.System, JuiceLevel.Standard, false));
    }

    private static async Task<UiSession> OpenWithDetailAsync()
    {
        var session = await UiSession.OpenAsync();
        // Without page transitions, so that only the page being checked is on screen.
        Motion.Preference = MotionPreference.Reduced;
        await session.GoAsync(Destination.Library);
        session.Shell.Library!.Reveal(session.Game("Cinder Accord"));
        await session.SettleAsync();
        return session;
    }

    private static async Task VisitAsync(UiSession session, Destination page)
    {
        await session.GoAsync(page);
        if (page == Destination.Home)
        {
            await session.Shell.Home!.Pending;
            await session.SettleAsync();
        }
    }

    private static IEnumerable<Control> Operable(UiSession session) => session.Window.GetVisualDescendants().OfType<Control>()
        .Where(control => control is Button or ComboBox or Slider or TextBox && control.IsEffectivelyVisible && control.IsEffectivelyEnabled && control.Focusable)
        // Parts of a larger control, such as the arrows inside a scroll bar, are reached through their owner.
        .Where(control => control.TemplatedParent is null);

    private static string Where(Control control) => $"{control.GetType().Name} {control.Name} “{ControlAutomationPeer.CreatePeerForElement(control).GetName()}” in {control.GetVisualAncestors().OfType<UserControl>().FirstOrDefault()?.GetType().Name}";

    [AvaloniaFact]
    public async Task Every_control_on_every_page_has_a_name_to_be_read_out()
    {
        await using var session = await OpenWithDetailAsync();
        var nameless = new List<string>();
        foreach (var page in Enum.GetValues<Destination>())
        {
            await VisitAsync(session, page);
            nameless.AddRange(Operable(session)
                .Where(control => string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(control).GetName()))
                .Select(control => $"{page}: {Where(control)}"));
        }

        Assert.True(nameless.Count == 0, "Without a name:\n" + string.Join('\n', nameless.Distinct()));
    }

    [AvaloniaFact]
    public async Task Tab_reaches_every_control_on_every_page()
    {
        await using var session = await OpenWithDetailAsync();
        var unreached = new List<string>();
        foreach (var page in Enum.GetValues<Destination>())
        {
            await VisitAsync(session, page);
            var wanted = Operable(session).ToArray();
            var reached = new HashSet<object>();
            for (var press = 0; press < wanted.Length * 3 + 20; press++)
            {
                session.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                session.Window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                if (session.Window.FocusManager!.GetFocusedElement() is { } focused) reached.Add(focused);
            }

            unreached.AddRange(wanted.Where(control => !reached.Contains(control)
                    // A group of exclusive choices is one stop, moved within by the arrow keys.
                    && control is not RadioButton
                    // A list is one stop too: the arrows choose a row and Tab then works it, which is checked below.
                    && control.FindAncestorOfType<ListBoxItem>() is null)
                .Select(control => $"{page}: {Where(control)}"));
        }

        Assert.True(unreached.Count == 0, "Not reached by Tab:\n" + string.Join('\n', unreached.Distinct()));
    }

    [AvaloniaFact]
    public async Task Every_backlog_row_can_be_worked_from_the_keyboard_and_shows_what_it_offers()
    {
        await using var session = await OpenWithDetailAsync();
        await session.GoAsync(Destination.Backlog);
        var list = session.Find<ListBox>("BacklogList");

        // The pinned row and the first calculated one offer different things.
        foreach (var index in new[] { 0, 1 })
        {
            list.SelectedIndex = index;
            await session.SettleAsync();
            var row = list.ContainerFromIndex(index)!;
            Assert.True(row.Focus(NavigationMethod.Directional));
            var buttons = row.GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible && button.IsEffectivelyEnabled).ToArray();
            var reached = new HashSet<object>();
            for (var press = 0; press < buttons.Length; press++)
            {
                session.Window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                session.Window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
                var focused = (Control)session.Window.FocusManager!.GetFocusedElement()!;
                reached.Add(focused);
                await session.SettleAsync(() => focused.GetVisualAncestors().TakeWhile(part => part != row).All(part => part.Opacity > 0.9));
            }

            Assert.NotEmpty(buttons);
            Assert.All(buttons, button => Assert.Contains(button, reached));
        }
    }

    [AvaloniaFact]
    public async Task Keyboard_focus_can_be_seen_on_every_kind_of_control()
    {
        await using var session = await OpenWithDetailAsync();
        var seen = new HashSet<string>();
        var unmarked = new List<string>();
        foreach (var page in Enum.GetValues<Destination>())
        {
            await VisitAsync(session, page);
            // One of each look is enough. A text box marks focus however it got it, so it has nothing to compare.
            var fresh = Operable(session).Where(control => control is not TextBox)
                .Where(control => seen.Add($"{control.GetType().Name} {string.Join('.', control.Classes.Where(name => !name.StartsWith(':')).Order(StringComparer.Ordinal))}"))
                .ToArray();
            foreach (var control in fresh)
            {
                control.BringIntoView();
                control.Focus(NavigationMethod.Pointer);
                await session.SettleAsync();
                var quiet = Pixels(session);
                Operable(session).First(other => other != control).Focus(NavigationMethod.Pointer);
                control.Focus(NavigationMethod.Tab);
                await session.SettleAsync();
                if (Pixels(session).AsSpan().SequenceEqual(quiet)) unmarked.Add($"{page}: {Where(control)} [{string.Join(' ', control.Classes)}]");
            }
        }

        Assert.True(unmarked.Count == 0, "No visible focus:\n" + string.Join('\n', unmarked));
    }

    [AvaloniaFact]
    public async Task With_motion_reduced_every_page_holds_still()
    {
        await using var session = await OpenWithDetailAsync();
        var moving = new List<Destination>();
        foreach (var page in Enum.GetValues<Destination>())
        {
            await VisitAsync(session, page);
            await Task.Delay(300);
            await session.SettleAsync();
            var first = Pixels(session);
            await Task.Delay(300);
            await session.SettleAsync();
            if (!Pixels(session).AsSpan().SequenceEqual(first)) moving.Add(page);
        }

        Assert.True(moving.Count == 0, "Still moving: " + string.Join(", ", moving));
    }

    private static byte[] Pixels(UiSession session)
    {
        using var frame = session.Window.CaptureRenderedFrame()!;
        using var stream = new MemoryStream();
        frame.Save(stream, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
        return stream.ToArray();
    }

    [Fact]
    public void Every_text_colour_reads_on_every_surface()
    {
        var poor = new List<string>();
        Color[] inks = [Palette.Text, Palette.TextMuted, Palette.TextFaint];
        Color[] surfaces = [Palette.Ink, Palette.Canvas, Palette.Surface, Palette.Raised];
        foreach (var ink in inks)
            foreach (var surface in surfaces)
                if (Contrast(ink, surface) is var ratio && ratio < 4.5)
                    poor.Add($"{ink} on {surface}: {ratio:F2}");
        if (Contrast(Palette.AccentText, Palette.Accent) < 4.5) poor.Add("Text on the accent colour");

        Assert.True(poor.Count == 0, "Below 4.5 to 1:\n" + string.Join('\n', poor));
    }

    /// <summary>The contrast ratio of the web accessibility guidelines.</summary>
    private static double Contrast(Color first, Color second)
    {
        static double Light(Color color)
        {
            static double Channel(byte value) => value / 255d is var part && part <= 0.04045 ? part / 12.92 : Math.Pow((part + 0.055) / 1.055, 2.4);
            return (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));
        }

        var (high, low) = (Math.Max(Light(first), Light(second)), Math.Min(Light(first), Light(second)));
        return (high + 0.05) / (low + 0.05);
    }

    [Theory]
    [InlineData(false, 80)]
    [InlineData(true, 0)]
    public void Muted_nothing_is_queued_to_play(bool sound, int volume)
    {
        Sound.Configure(new AppSettings(MotionPreference.System, JuiceLevel.Standard, sound, volume));

        Sound.Play(Cue.Click);

        Assert.Equal(0, Sound.Queued);
    }
}
