using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace GameLibrary.Infrastructure.Diagnostics;

/// <summary>
/// Reports of the app closing unexpectedly, written only if the person opted in and never sent anywhere. A report
/// holds exception type names and method names. Messages are left out, because they can quote titles, paths or
/// account numbers. See docs/Crash Reports.md for the whole contract.
/// </summary>
public sealed class CrashReports(string directory)
{
    public const int Kept = 5;
    private const string Unseen = "unseen";

    /// <summary>Whether the person has opted in. Off until the saved settings say otherwise.</summary>
    public bool Enabled { get; set; }

    public void Record(Exception exception, string appVersion, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (!Enabled) return;
        Directory.CreateDirectory(directory);
        var name = $"crash-{now.UtcDateTime.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}.txt";
        File.WriteAllText(Path.Combine(directory, name), Describe(exception, appVersion, now));
        File.WriteAllText(Path.Combine(directory, Unseen), string.Empty);
        foreach (var old in Files().Skip(Kept))
            File.Delete(old);
    }

    public static string Describe(Exception exception, string appVersion, DateTimeOffset now)
    {
        var report = new StringBuilder()
            .Append("Game Library ").AppendLine(appVersion)
            .Append("When: ").AppendLine(now.UtcDateTime.ToString("u", CultureInfo.InvariantCulture))
            .Append("Windows: ").AppendLine(RuntimeInformation.OSDescription)
            .Append(".NET: ").AppendLine(Environment.Version.ToString());
        var depth = 0;
        for (var current = exception; current is not null && depth < 8; current = current.InnerException, depth++)
        {
            report.AppendLine().Append(depth == 0 ? "Exception: " : "Caused by: ").AppendLine(current.GetType().FullName);
            foreach (var frame in new StackTrace(current, fNeedFileInfo: false).GetFrames().Take(40))
                if (frame.GetMethod() is { } method)
                    report.Append("  at ").Append(method.DeclaringType?.FullName).Append('.').AppendLine(method.Name);
        }

        return report.ToString();
    }

    /// <summary>Report files, newest first.</summary>
    public IReadOnlyList<string> Files()
        => Directory.Exists(directory) ? [.. Directory.GetFiles(directory, "crash-*.txt").OrderDescending(StringComparer.Ordinal)] : [];

    /// <summary>Whether a report has been written since this was last asked, so the person hears of it once.</summary>
    public bool TakeUnseen()
    {
        var marker = Path.Combine(directory, Unseen);
        if (!File.Exists(marker)) return false;
        File.Delete(marker);
        return true;
    }

    public void Clear()
    {
        if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
    }
}
