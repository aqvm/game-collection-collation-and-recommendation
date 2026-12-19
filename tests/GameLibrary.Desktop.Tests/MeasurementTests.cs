using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>
/// Times and sizes on a large library, to be read by a person rather than to pass or fail. Does nothing unless
/// GAMELIBRARY_MEASURE is set; its value is the number of games to measure with. Run it alone, in Release.
/// The times are the app's own work (bindings and layout). Drawing is left out: headless drawing is done in
/// software and swamps everything else, so only a real screen can say how smooth it is.
/// </summary>
public sealed class MeasurementTests(ITestOutputHelper output)
{
    [AvaloniaFact]
    public async Task Measure_a_large_library()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("GAMELIBRARY_MEASURE"), out var count))
            return;

        await using var session = await UiSession.OpenAsync(seed: false);
        session.Network.AnyCover = SyntheticLibrary.DrawCovers().Values.First();
        session.Steam.Bought.AddRange(Enumerable.Range(0, count).Select(index =>
            new ObservedCopy($"{900000 + index}", $"Measured Game {index:D5}", index % 7 * 45, SyntheticLibrary.Now.AddDays(-index % 900))));

        var services = session.Services;
        var clock = Stopwatch.StartNew();
        await services.Steam.ConnectAsync("https://steamcommunity.com/id/synthetic", "SYNTHETIC-KEY");
        await services.Steam.SyncAsync();
        Report("First sync", $"{clock.Elapsed.TotalSeconds:F1} s for {services.Library.Current.Entries.Count:N0} games");
        clock.Restart();
        await services.Artwork.FetchMissingAsync();
        Report("Caching covers", $"{clock.Elapsed.TotalSeconds:F1} s, {services.Artwork.CacheSizeInBytes / 1e6:F1} MB on disk");
        await session.SettleAsync();

        foreach (var page in Enum.GetValues<Destination>())
        {
            clock.Restart();
            session.Shell.NavigateCommand.Execute(page);
            Frame(session);
            Report($"Open {page}", $"{clock.Elapsed.TotalMilliseconds:F0} ms to lay out");
            await session.SettleAsync();
        }

        await session.GoAsync(Destination.Library);
        var scroller = session.Find<ScrollViewer>("LibraryGrid");
        Report("Memory before scrolling", Memory());
        var frames = new List<double>();
        while (scroller.Offset.Y + scroller.Viewport.Height < scroller.Extent.Height - 1)
        {
            clock.Restart();
            scroller.Offset = scroller.Offset.WithY(scroller.Offset.Y + 240);
            Frame(session);
            frames.Add(clock.Elapsed.TotalMilliseconds);
            // Lets covers decoded off the interface thread arrive, as they would between real frames.
            await Task.Delay(8);
        }

        frames.Sort();
        Report("Scrolling the whole grid", $"{frames.Count} steps: median {frames[frames.Count / 2]:F1} ms, 95th {frames[frames.Count * 95 / 100]:F1} ms, worst {frames[^1]:F1} ms");
        await session.SettleAsync();
        Report("Memory after scrolling", Memory());
    }

    /// <summary>One turn of the interface: pending work and layout.</summary>
    private static void Frame(UiSession session)
    {
        Dispatcher.UIThread.RunJobs();
        session.Window.UpdateLayout();
    }

    private static string Memory()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        return $"{process.WorkingSet64 / 1e6:F0} MB working set, {GC.GetTotalMemory(false) / 1e6:F0} MB managed";
    }

    private void Report(string what, string value) => output.WriteLine($"{what}: {value}");
}
