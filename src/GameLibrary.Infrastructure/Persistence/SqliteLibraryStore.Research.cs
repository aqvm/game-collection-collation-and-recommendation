using System.Text;
using System.Text.Json;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    public Task SaveResearchAsync(IReadOnlyList<GameEvidence> evidence, IReadOnlyList<ResearchAttempt> attempts, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            foreach (var item in evidence)
            {
                await connection.ExecuteAsync("""
                    INSERT INTO evidence (game_id, source, retrieved_at, tags, main_hours, complete_hours, submissions, reference)
                    SELECT $game, $source, $at, $tags, $main, $complete, $submissions, $reference
                    WHERE EXISTS (SELECT 1 FROM game WHERE id = $game)
                    ON CONFLICT (game_id, source) DO UPDATE SET retrieved_at = excluded.retrieved_at, tags = excluded.tags,
                        main_hours = excluded.main_hours, complete_hours = excluded.complete_hours,
                        submissions = excluded.submissions, reference = excluded.reference;
                    """,
                    new
                    {
                        game = item.GameId,
                        source = item.Source,
                        at = item.RetrievedAt,
                        tags = WriteTags(item.Tags),
                        main = item.TimeToBeat?.MainHours,
                        complete = item.TimeToBeat?.CompleteHours,
                        submissions = item.TimeToBeat?.Submissions,
                        reference = item.Reference,
                    },
                    transaction, cancellationToken).ConfigureAwait(false);
            }

            foreach (var attempt in attempts)
            {
                await connection.ExecuteAsync("""
                    INSERT INTO research_attempt (game_id, source, attempted_at, outcome)
                    SELECT $game, $source, $at, $outcome WHERE EXISTS (SELECT 1 FROM game WHERE id = $game)
                    ON CONFLICT (game_id, source) DO UPDATE SET attempted_at = excluded.attempted_at, outcome = excluded.outcome;
                    """,
                    new { game = attempt.GameId, source = attempt.Source, at = attempt.AttemptedAt, outcome = attempt.Outcome },
                    transaction, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);

    public Task DeleteResearchAsync(EvidenceSource source, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync("DELETE FROM evidence WHERE source = $source;", new { source }, transaction, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync("DELETE FROM research_attempt WHERE source = $source;", new { source }, transaction, cancellationToken).ConfigureAwait(false);
            if (source == EvidenceSource.Igdb)
                await connection.ExecuteAsync("UPDATE dlc SET expansion = 0;", transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        }, cancellationToken);

    public Task SetTraitOverrideAsync(GameId game, Trait trait, double? value, DateTimeOffset changedAt, CancellationToken cancellationToken)
    {
        if (value is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(value), value, "A scale value runs from 0 to 1.");
        return database.TransactAsync(async (connection, transaction) =>
        {
            if (value is { } set)
                await connection.ExecuteAsync("""
                    INSERT INTO trait_override (game_id, trait, value, changed_at) VALUES ($game, $trait, $value, $at)
                    ON CONFLICT (game_id, trait) DO UPDATE SET value = excluded.value, changed_at = excluded.changed_at;
                    """, new { game, trait, value = set, at = changedAt }, transaction, cancellationToken).ConfigureAwait(false);
            else
                await connection.ExecuteAsync("DELETE FROM trait_override WHERE game_id = $game AND trait = $trait;", new { game, trait }, transaction, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync(
                "INSERT INTO trait_override_history (game_id, trait, value, changed_at) VALUES ($game, $trait, $value, $at);",
                new { game, trait, value, at = changedAt }, transaction, cancellationToken).ConfigureAwait(false);
        }, cancellationToken);
    }

    private static async Task<(List<GameEvidence>, List<TraitOverride>, List<ResearchAttempt>)> LoadResearchAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        const string Live = "JOIN game g ON g.id = {0}.game_id WHERE g.merged_into IS NULL";
        var evidence = await connection.QueryAsync(
            $"SELECT e.game_id, e.source, e.retrieved_at, e.tags, e.main_hours, e.complete_hours, e.submissions, e.reference FROM evidence e {string.Format(System.Globalization.CultureInfo.InvariantCulture, Live, "e")};",
            row => new GameEvidence(
                row.GameId("game_id"),
                row.Enum<EvidenceSource>("source"),
                row.Time("retrieved_at"),
                ReadTags(row.Text("tags")),
                row.DoubleOrNull("main_hours") is null && row.DoubleOrNull("complete_hours") is null
                    ? null
                    : new TimeToBeat(row.DoubleOrNull("main_hours"), row.DoubleOrNull("complete_hours"), row.IntOrNull("submissions")),
                row.TextOrNull("reference")),
            transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        var overrides = await connection.QueryAsync(
            $"SELECT o.game_id, o.trait, o.value, o.changed_at FROM trait_override o {string.Format(System.Globalization.CultureInfo.InvariantCulture, Live, "o")};",
            row => new TraitOverride(row.GameId("game_id"), row.Enum<Trait>("trait"), row.Double("value"), row.Time("changed_at")),
            transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        var attempts = await connection.QueryAsync(
            $"SELECT a.game_id, a.source, a.attempted_at, a.outcome FROM research_attempt a {string.Format(System.Globalization.CultureInfo.InvariantCulture, Live, "a")};",
            row => new ResearchAttempt(row.GameId("game_id"), row.Enum<EvidenceSource>("source"), row.Time("attempted_at"), row.Enum<ResearchOutcome>("outcome")),
            transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (evidence, overrides, attempts);
    }

    /// <summary>Tags as a compact JSON array of [name, strength] pairs, written without reflection.</summary>
    internal static string WriteTags(IReadOnlyList<WeightedTag> tags)
    {
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartArray();
            foreach (var tag in tags)
            {
                json.WriteStartArray();
                json.WriteStringValue(tag.Name);
                json.WriteNumberValue(tag.Strength);
                json.WriteEndArray();
            }
            json.WriteEndArray();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    internal static IReadOnlyList<WeightedTag> ReadTags(string text)
    {
        using var document = JsonDocument.Parse(text);
        return [.. document.RootElement.EnumerateArray().Select(pair => new WeightedTag(pair[0].GetString() ?? string.Empty, pair[1].GetDouble()))];
    }
}
