using GameLibrary.Application.Ports;
using GameLibrary.Infrastructure.Security;

namespace GameLibrary.Infrastructure;

/// <summary>
/// Where a library lives on disk. The personal profile uses the user's local application data; a sandbox
/// profile (for exploratory testing) lives elsewhere, never touches the real credential vault, and never
/// contacts online services.
/// </summary>
public sealed record LibraryProfile(string Directory, bool IsSandbox)
{
    public const string SandboxVariable = "GAMELIBRARY_SANDBOX";

    public string DatabasePath => Path.Combine(Directory, "library.db");

    public string ArtworkDirectory => Path.Combine(Directory, "covers");

    public string LogDirectory => Path.Combine(Directory, "logs");

    public string CrashDirectory => Path.Combine(Directory, "crashes");

    public static LibraryProfile Personal { get; } = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameLibrary"), false);

    /// <summary>Uses the sandbox named by the environment, if any; otherwise the personal profile.</summary>
    public static LibraryProfile FromEnvironment() => Environment.GetEnvironmentVariable(SandboxVariable) is { Length: > 0 } sandbox ? Sandbox(sandbox) : Personal;

    public static LibraryProfile Sandbox(string directory)
    {
        if (!Path.IsPathFullyQualified(directory)) throw new ArgumentException("A sandbox profile needs an absolute path.", nameof(directory));
        var sandbox = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        var personal = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Personal.Directory));
        if (Overlaps(sandbox, personal)) throw new ArgumentException("A sandbox profile must be separate from your personal library.", nameof(directory));
        return new LibraryProfile(sandbox, true);
    }

    public ISecretVault CreateVault() => IsSandbox ? new InMemoryVault() : new WindowsCredentialVault();

    private static bool Overlaps(string first, string second)
        => first.Equals(second, StringComparison.OrdinalIgnoreCase)
            || first.StartsWith(second + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || second.StartsWith(first + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
