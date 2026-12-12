using System.Text.Json;
using GameLibrary.Application.Ports;

namespace GameLibrary.Infrastructure.Logging;

/// <summary>
/// Appends structured events to a local newline-delimited JSON log. Only fields on an allow-list are kept,
/// so a careless caller cannot leak titles, account identifiers, or secrets into the log.
/// </summary>
public sealed class RedactedFileLogger(string directory) : IStructuredLogger
{
    private static readonly HashSet<string> SafeFields = new(StringComparer.Ordinal) { "phase", "count", "durationMs", "outcome", "retryCategory", "correlationId", "fromVersion", "toVersion" };
    private readonly string _path = Path.Combine(directory, "game-library.ndjson");
    private readonly Lock _gate = new();

    public void Write(string eventName, IReadOnlyDictionary<string, object?> fields)
    {
        var safe = fields.Where(field => SafeFields.Contains(field.Key)).ToDictionary(field => field.Key, field => field.Value);
        var line = JsonSerializer.Serialize(new { timestamp = DateTimeOffset.UtcNow, eventName, fields = safe });
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            File.AppendAllText(_path, line + Environment.NewLine);
        }
    }
}
