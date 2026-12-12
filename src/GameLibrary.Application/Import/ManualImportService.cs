using System.Text.Json;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Import;

/// <summary>A previewed import: what each record would do. Nothing is written until it is committed.</summary>
public sealed record ImportPreview(IReadOnlyList<ManualCopyEntry> Entries, IReadOnlyList<ImportOutcome> Outcomes)
{
    public bool CanCommit => Entries.Count > 0 && Outcomes.All(outcome => outcome.Action != ImportAction.Reject);

    public int Creates => Outcomes.Count(outcome => outcome.Action == ImportAction.Create);

    public int Updates => Outcomes.Count(outcome => outcome.Action == ImportAction.Update);

    public IEnumerable<ImportOutcome> Problems => Outcomes.Where(outcome => outcome.Action == ImportAction.Reject);

    public static ImportPreview Rejected(string message) => new([], [new(0, string.Empty, ImportAction.Reject, message)]);
}

/// <summary>
/// Imports ownership the platforms cannot report, from schema version 1 JSON or one entry at a time.
/// Validation is strict and complete: every problem in a file is reported, and a file with any problem
/// changes nothing.
/// </summary>
public sealed class ManualImportService(IOwnershipStore store, LibraryState library)
{
    public const int SchemaVersion = 1;

    private static readonly string[] RequiredGameFields = ["title", "platform", "ownership", "state", "excluded"];

    public async Task<ImportPreview> PreviewAsync(string json, CancellationToken cancellationToken = default)
    {
        var (entries, problems) = Parse(json);
        if (problems.Count > 0) return new ImportPreview([], problems);
        return await PreviewAsync(entries, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ImportPreview> PreviewAsync(IReadOnlyList<ManualCopyEntry> entries, CancellationToken cancellationToken = default)
    {
        var problems = Validate(entries);
        if (problems.Count > 0) return new ImportPreview(entries, problems);
        var outcomes = await store.PlanManualImportAsync(entries, cancellationToken).ConfigureAwait(false);
        return new ImportPreview(entries, outcomes);
    }

    public async Task<ImportResult> CommitAsync(ImportPreview preview, CancellationToken cancellationToken = default)
    {
        if (!preview.CanCommit) throw new InvalidOperationException("This import has problems, so nothing was imported.");
        var result = await store.ImportManualAsync(preview.Entries, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return result;
    }

    /// <summary>Parses and checks the document's shape. Ownership conflicts are checked later, against the library.</summary>
    public static (IReadOnlyList<ManualCopyEntry> Entries, IReadOnlyList<ImportOutcome> Problems) Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        }
        catch (JsonException exception)
        {
            return ([], [Problem(0, $"This is not valid JSON: {exception.Message}")]);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return ([], [Problem(0, "The file must contain a JSON object.")]);
            if (!TryGet(root, "version", out var version)) return ([], [Problem(0, "“version” is required.")]);
            if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != SchemaVersion)
                return ([], [Problem(0, $"Only schema version {SchemaVersion} is supported.")]);
            if (!TryGet(root, "games", out var games) || games.ValueKind != JsonValueKind.Array)
                return ([], [Problem(0, "“games” is required and must be a list.")]);
            if (games.GetArrayLength() == 0) return ([], [Problem(0, "The file lists no games.")]);

            var entries = new List<ManualCopyEntry>();
            var problems = new List<ImportOutcome>();
            var record = 0;
            foreach (var game in games.EnumerateArray())
            {
                record++;
                var entry = ParseGame(game, record, problems);
                if (entry is not null) entries.Add(entry);
            }

            return problems.Count > 0 ? ([], problems) : (entries, []);
        }
    }

    /// <summary>Checks the rules that apply within one batch, before the library is consulted.</summary>
    public static IReadOnlyList<ImportOutcome> Validate(IReadOnlyList<ManualCopyEntry> entries)
    {
        if (entries.Count == 0) return [Problem(0, "There is nothing to import.")];
        var problems = new List<ImportOutcome>();
        var seen = new HashSet<CopyKey>();
        for (var index = 0; index < entries.Count; index++)
        {
            var (entry, record) = (entries[index], index + 1);
            void Reject(string message) => problems.Add(new(record, entry.Title, ImportAction.Reject, message));
            if (string.IsNullOrWhiteSpace(entry.Title)) Reject("A title is required.");
            if (string.IsNullOrWhiteSpace(entry.Platform)) Reject("A platform is required.");
            if (!Enum.IsDefined(entry.Ownership)) Reject("The ownership value is not recognised.");
            if (!Enum.IsDefined(entry.State)) Reject("The lifecycle status is not recognised.");
            if (entry.PlaytimeMinutes is < 0) Reject("Playtime cannot be negative.");
            if (entry.PlaytimeMinutes is not null && string.IsNullOrWhiteSpace(entry.PlaytimeSource)) Reject("Say where the playtime figure came from.");
            if (!string.IsNullOrWhiteSpace(entry.ProductId) && !seen.Add(new CopyKey(entry.Platform.Trim(), entry.ProductId.Trim())))
                Reject("This platform and product ID appear more than once in the file.");
        }

        return problems;
    }

    private static ManualCopyEntry? ParseGame(JsonElement game, int record, List<ImportOutcome> problems)
    {
        if (game.ValueKind != JsonValueKind.Object) { problems.Add(Problem(record, "Each game must be a JSON object.")); return null; }
        var missing = RequiredGameFields.Where(field => !TryGet(game, field, out _)).ToArray();
        if (missing.Length > 0) { problems.Add(Problem(record, $"Missing {string.Join(", ", missing.Select(field => $"“{field}”"))}.")); return null; }

        var before = problems.Count;
        var title = Text(game, "title", record, problems, required: true) ?? string.Empty;
        var platform = Text(game, "platform", record, problems, required: true) ?? string.Empty;
        var entry = new ManualCopyEntry(
            title,
            platform,
            Text(game, "productId", record, problems),
            Choice<OwnershipNature>(game, "ownership", record, problems),
            Integer(game, "playtimeMinutes", record, problems),
            Text(game, "playtimeProvenance", record, problems),
            Choice<LifecycleState>(game, "state", record, problems),
            Flag(game, "excluded", record, problems),
            Text(game, "note", record, problems, allowEmpty: true));
        return problems.Count == before ? entry : null;
    }

    private static string? Text(JsonElement game, string name, int record, List<ImportOutcome> problems, bool required = false, bool allowEmpty = false)
    {
        if (!TryGet(game, name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            if (required) problems.Add(Problem(record, $"“{name}” is required."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.String) { problems.Add(Problem(record, $"“{name}” must be text.")); return null; }
        var text = value.GetString()!;
        if (string.IsNullOrWhiteSpace(text) && !allowEmpty)
        {
            if (required) problems.Add(Problem(record, $"“{name}” cannot be empty."));
            return null;
        }

        return allowEmpty ? text : text.Trim();
    }

    private static int? Integer(JsonElement game, string name, int record, List<ImportOutcome> problems)
    {
        if (!TryGet(game, name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        problems.Add(Problem(record, $"“{name}” must be a whole number."));
        return null;
    }

    private static bool Flag(JsonElement game, string name, int record, List<ImportOutcome> problems)
    {
        if (TryGet(game, name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        problems.Add(Problem(record, $"“{name}” must be true or false."));
        return false;
    }

    private static T Choice<T>(JsonElement game, string name, int record, List<ImportOutcome> problems) where T : struct, Enum
    {
        if (TryGet(game, name, out var value) && value.ValueKind == JsonValueKind.String
            && Enum.TryParse<T>(value.GetString(), ignoreCase: true, out var choice) && Enum.IsDefined(choice)
            && !int.TryParse(value.GetString(), out _))
            return choice;
        problems.Add(Problem(record, $"“{name}” must be one of: {string.Join(", ", Enum.GetNames<T>())}."));
        return default;
    }

    private static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { value = property.Value; return true; }
        value = default;
        return false;
    }

    private static ImportOutcome Problem(int record, string message) => new(record, string.Empty, ImportAction.Reject, message);
}
