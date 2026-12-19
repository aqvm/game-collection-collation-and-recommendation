using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>The Charts page: figures that agree with the library, a platform filter and a table behind each picture.</summary>
public sealed class ChartTests
{
    [AvaloniaFact]
    public async Task The_charts_count_what_the_library_shows_and_offer_each_figure_as_a_table()
    {
        await using var session = await UiSession.OpenAsync();
        await session.GoAsync(Destination.Charts);
        var charts = session.Shell.Charts!;
        var active = session.Workspace.View.Active.ToArray();

        Assert.Equal(active.Length, charts.Figures!.Games);
        Assert.Equal(active.Length, charts.Figures.States.Sum(state => state.Games));
        Assert.All(charts.Figures.Scales, scale => Assert.Equal(active.Length, scale.Researched + scale.Guessed + scale.Corrected));
        await session.CaptureAsync("27-charts");

        foreach (var toggle in session.All<ToggleButton>().Where(button => button.Name == "ChartTable").ToArray())
            toggle.IsChecked = true;
        await session.SettleAsync();
        Assert.True(session.Find<ContentControl>("PlatformsTable").IsEffectivelyVisible);
        session.Find<ContentControl>("PlatformsTable").BringIntoView();
        await session.CaptureAsync("28-charts-tables");

        var platform = charts.Platforms.First(choice => choice.Platform is not null);
        session.Find<ComboBox>("ChartPlatform").SelectedItem = platform;
        await session.SettleAsync();
        Assert.Equal(active.Count(entry => entry.Platforms.Contains(platform.Platform!)), charts.Figures.Games);
        Assert.True(session.Find<ContentControl>("PlatformsTable").IsEffectivelyVisible, "Filtering keeps the tables open.");
    }
}
