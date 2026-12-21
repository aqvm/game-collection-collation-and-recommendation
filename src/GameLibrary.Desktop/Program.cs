using Avalonia;
using GameLibrary.Desktop.Composition;
using GameLibrary.Infrastructure;
using GameLibrary.Infrastructure.Diagnostics;
using Velopack;

namespace GameLibrary.Desktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // The installer runs the app to finish installing, updating or uninstalling; this must come first.
        var installer = VelopackApp.Build();
        if (OperatingSystem.IsWindows()) installer.OnBeforeUninstallFastCallback(_ => AppLifetime.OnUninstall());
        installer.Run();

        AppLifetime.WaitForPrevious(args);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
                Crashes.Record(exception, AppVersion.Current, DateTimeOffset.UtcNow);
        };
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime([]);
    }

    /// <summary>Records an unexpected exit, once the saved settings say the person wants that.</summary>
    public static CrashReports Crashes => _crashes ??= new CrashReports(LibraryProfile.FromEnvironment().CrashDirectory);

    private static CrashReports? _crashes;

    /// <summary>Also used by the headless UI tests, so the app and its tests share one configuration.</summary>
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
        .UsePlatformDetect()
        .WithInterFont()
        .LogToTrace();
}
