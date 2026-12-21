using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Infrastructure.Security;

namespace GameLibrary.Desktop.Composition;

/// <summary>Restarting the app, and what must go when it is uninstalled.</summary>
internal static class AppLifetime
{
    private const string WaitFor = "--wait-for";

    /// <summary>Starts a fresh copy that waits for this one to end, then closes this one.</summary>
    public static void Restart(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (Environment.ProcessPath is not { } path) return;
        Process.Start(new ProcessStartInfo(path) { ArgumentList = { WaitFor, Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture) } });
        desktop.Shutdown();
    }

    /// <summary>After a restart, the old copy still holds the library for a moment.</summary>
    public static void WaitForPrevious(string[] args)
    {
        if (args is not [WaitFor, var id, ..] || !int.TryParse(id, System.Globalization.CultureInfo.InvariantCulture, out var process)) return;
        try
        {
            using var previous = Process.GetProcessById(process);
            previous.WaitForExit(TimeSpan.FromSeconds(15));
        }
        catch (ArgumentException)
        {
            // It has already ended.
        }
    }

    public static async Task RemoveSecretsAsync(ISecretVault vault, CancellationToken cancellationToken = default)
    {
        foreach (var reference in new[] { SteamConnection.KeyReference, IgdbCredentials.ClientIdReference, IgdbCredentials.SecretReference })
            await vault.RemoveAsync(reference, cancellationToken);
    }

    /// <summary>Uninstalling keeps the library, so reinstalling finds it, but leaves no keys behind.</summary>
    public static void OnUninstall()
    {
        if (Infrastructure.LibraryProfile.FromEnvironment().IsSandbox || !OperatingSystem.IsWindows()) return;
        RemoveSecretsAsync(new WindowsCredentialVault()).GetAwaiter().GetResult();
    }
}
