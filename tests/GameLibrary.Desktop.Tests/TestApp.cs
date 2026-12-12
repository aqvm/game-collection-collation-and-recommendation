using Avalonia;
using Avalonia.Headless;
using GameLibrary.Desktop;
using GameLibrary.Desktop.Tests;

[assembly: AvaloniaTestApplication(typeof(TestApp))]

// Every test drives the one interface thread and shares process-wide state such as the motion preference.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace GameLibrary.Desktop.Tests;

/// <summary>The real application, its theme and fonts, rendered by Skia without a screen.</summary>
public static class TestApp
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UseSkia()
        .WithInterFont()
        .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}
