using Avalonia.Headless.XUnit;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tests.Support;

namespace GameLibrary.Desktop.Tests;

/// <summary>
/// Renders every page of a realistic library to PNG files for design review. The assertions are light;
/// the pictures are the point. Set GAMELIBRARY_SCREENSHOTS to choose where they are written.
/// </summary>
public sealed class ScreenshotTests
{
    [AvaloniaFact]
    public async Task Every_page_renders()
    {
        await using var session = await UiSession.OpenAsync();

        await session.CaptureAsync("01-library");

        session.Shell.Library!.Reveal(session.Game("Echoes of Amaranth"));
        await session.SettleAsync(() => session.Shell.Library.HasDetail);
        await session.CaptureAsync("02-library-detail");

        session.Shell.Library.Reveal(session.Workspace.View.Entries.First(entry => entry.Title == "Moth & Meridian").Id);
        await session.SettleAsync();
        await session.CaptureAsync("03-library-detail-copies");

        await session.GoAsync(Destination.Backlog);
        await session.CaptureAsync("04-backlog");

        await session.GoAsync(Destination.Duplicates);
        await session.CaptureAsync("05-duplicates");

        await session.GoAsync(Destination.Connections);
        await session.CaptureAsync("06-connections");

        await session.GoAsync(Destination.Settings);
        await session.CaptureAsync("07-settings");

        Assert.True(File.Exists(Path.Combine(UiSession.ScreenshotDirectory, "07-settings.png")));
    }
}
