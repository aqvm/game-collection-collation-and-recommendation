using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Features;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Tests;

/// <summary>A change rebuilds view models, never the controls under the person's hand: rebuilding them is a hitch on every press.</summary>
public sealed class SteadinessTests
{
    [AvaloniaFact]
    public async Task Pressing_a_status_keeps_the_chips_the_scales_and_the_cards_and_answers_at_once()
    {
        await using var session = await UiSession.OpenAsync();
        var library = session.Shell.Library!;
        library.Reveal(session.Game("Ironbloom Tactics"));
        await session.SettleAsync(() => library.HasDetail);
        await session.SettleAsync(() => session.Window.GetVisualDescendants().OfType<CelebrationLayer>().All(layer => !layer.IsPlaying));

        var row = session.All<LifecycleChipRow>().First();
        var chips = row.Chips.ToList();
        var scales = session.Find<Control>("Scales").GetVisualChildren().ToList();
        var cards = library.Items;
        var celebration = session.Find<CelebrationLayer>("Celebration");
        Assert.NotEmpty(scales);

        var paused = chips.Single(chip => chip.State == LifecycleState.Paused);
        paused.BringIntoView();
        await session.SettleAsync();
        Assert.True(paused.Focus());
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);

        // Before anything is saved: the chip lights alone, and the moment has begun.
        Assert.True(paused.IsChecked);
        Assert.All(chips.Where(chip => chip != paused), chip => Assert.False(chip.IsChecked));
        Assert.True(celebration.IsPlaying);

        await session.SettleAsync(() => library.Detail!.State == LifecycleState.Paused);
        Assert.Equal(chips, row.Chips);
        Assert.Equal(scales, session.Find<Control>("Scales").GetVisualChildren());
        Assert.Same(cards, library.Items);
        Assert.True(paused.IsChecked);

        // Pressing the chosen chip again keeps it chosen, and is no new moment.
        await session.SettleAsync(() => !celebration.IsPlaying, 10000);
        paused.Focus();
        session.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
        session.Window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
        await session.SettleAsync();
        Assert.True(paused.IsChecked);
        Assert.False(celebration.IsPlaying);
    }
}
