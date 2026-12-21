using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Styling;
using GameLibrary.Desktop.Composition;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Desktop.Tactile;
using GameLibrary.Infrastructure;

namespace GameLibrary.Desktop;

internal sealed class App : Avalonia.Application
{
    public override void Initialize()
    {
        Name = "Game Library";
        RequestedThemeVariant = ThemeVariant.Dark;
        Styles.Add(Theme.Fluent());
        Styles.Add(Theme.Styles());
        Touch.Install();
        Refuse.Install();
        Typing.Install();
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var shell = new ShellViewModel(LibraryProfile.FromEnvironment(), new AppOptions
            {
                Restart = () => AppLifetime.Restart(desktop),
                Crashes = Program.Crashes,
            });
            desktop.MainWindow = new MainWindow(shell);
            desktop.ShutdownRequested += (_, _) => shell.Dispose();
            _ = shell.OpenAsync();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
