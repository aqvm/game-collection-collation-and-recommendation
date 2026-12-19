using GameLibrary.Domain;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    public async Task<IReadOnlyList<InsightSighting>> LoadInsightSightingsAsync(CancellationToken cancellationToken)
    {
        var sightings = new List<InsightSighting>();
        await database.TransactAsync(async (connection, transaction) =>
            sightings.AddRange(await connection.QueryAsync("SELECT key, template, seen_at FROM insight_seen;",
                row => new InsightSighting(row.Text("key"), row.Text("template"), row.Time("seen_at")),
                transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false)), cancellationToken).ConfigureAwait(false);
        return sightings;
    }

    public Task SaveInsightSightingAsync(InsightSighting sighting, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
            await connection.ExecuteAsync("""
                INSERT INTO insight_seen (key, template, seen_at) VALUES ($key, $template, $at)
                ON CONFLICT (key) DO UPDATE SET seen_at = excluded.seen_at;
                """, new { key = sighting.Key, template = sighting.Template, at = sighting.SeenAt }, transaction, cancellationToken).ConfigureAwait(false),
            cancellationToken);
}
