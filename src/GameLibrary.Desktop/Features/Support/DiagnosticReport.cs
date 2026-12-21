using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using GameLibrary.Desktop.Composition;

namespace GameLibrary.Desktop.Features.Support;

/// <summary>
/// One plain-text picture of the app for a bug report. It is built from counts, states and the already redacted
/// log, so there is nothing in it to scrub: no titles, account numbers, keys, file paths or messages. What the
/// preview shows is exactly what gets saved.
/// </summary>
internal static class DiagnosticReport
{
    private const int LogLines = 200;

    public static async Task<string> BuildAsync(AppServices services, string appVersion, CancellationToken cancellationToken = default)
    {
        var view = services.Library.Current;
        var settings = await services.Settings.LoadAsync(cancellationToken);
        var steam = await services.Store.GetSteamAsync(cancellationToken);
        var lastSync = await services.Store.LastSyncAsync(Domain.Platforms.Steam, cancellationToken);
        var igdb = await services.Igdb.GetStatusAsync(cancellationToken);
        var copies = view.Entries.SelectMany(entry => entry.Copies).ToList();
        var report = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;

        void Section(string title) => report.AppendLine().AppendLine(title);
        void Line(string name, object? value) => report.Append("  ").Append(name).Append(": ").AppendLine(Convert.ToString(value, culture));

        report.AppendLine("Game Library diagnostic report");
        report.AppendLine("Contains counts, states and the app's redacted log. No game titles, account numbers, keys or file paths.");

        Section("App");
        Line("Version", appVersion);
        Line("Windows", RuntimeInformation.OSDescription);
        Line(".NET", Environment.Version);
        Line("Library format", services.Migration.ToVersion);
        Line("Sandbox", services.Profile.IsSandbox);

        Section("Library");
        Line("Games", view.Entries.Count);
        Line("Excluded", view.Entries.Count - view.Active.Count());
        Line("Possible duplicates", view.IdentityCandidates.Count);
        // Platform names can be typed by hand, so only counts are told.
        Line("Platforms", copies.Select(copy => copy.Platform).Distinct().Count());
        Line("Steam copies", copies.Count(copy => copy.Platform == Domain.Platforms.Steam));
        Line("Other copies", copies.Count(copy => copy.Platform != Domain.Platforms.Steam));
        Line("Cover cache bytes", services.Artwork.CacheSizeInBytes);

        Section("Connections");
        Line("Steam connected", steam is not null);
        Line("Last Steam sync", lastSync is null ? "never" : $"{lastSync.Health}, {lastSync.CompletedAt.UtcDateTime.ToString("u", culture)}");
        Line("IGDB connected", igdb.IsConnected);

        Section("Settings");
        Line("Motion", settings.Motion);
        Line("Juice", settings.Juice);
        Line("Sound", settings.Sound);
        Line("Crash reports", settings.CrashReports);

        Section("Recent activity (newest first)");
        foreach (var activity in services.Activity.History.Take(20))
            report.Append("  ").Append(activity.Kind).Append(' ').Append(activity.State).Append(' ')
                .AppendLine(string.Create(culture, $"{activity.Completed} of {activity.Total?.ToString(culture) ?? "?"}, {activity.StartedAt.UtcDateTime:u}"));

        Section($"Log (last {LogLines} lines)");
        var log = Path.Combine(services.Profile.LogDirectory, "game-library.ndjson");
        if (File.Exists(log))
            foreach (var line in File.ReadLines(log).TakeLast(LogLines))
                report.Append("  ").AppendLine(line);

        Section("Crash reports");
        var crashes = services.Crashes.Files();
        if (crashes.Count == 0) report.AppendLine("  none");
        foreach (var file in crashes)
            report.AppendLine(await File.ReadAllTextAsync(file, cancellationToken));

        return report.ToString();
    }
}
