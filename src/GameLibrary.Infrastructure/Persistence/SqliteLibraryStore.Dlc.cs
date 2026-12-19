using GameLibrary.Domain;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    public Task SaveDlcAsync(DlcListing listing, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            await connection.ExecuteAsync("DELETE FROM dlc_check WHERE app_id = $app;", new { app = listing.AppId }, transaction, cancellationToken).ConfigureAwait(false);
            await connection.ExecuteAsync("INSERT INTO dlc_check (app_id, checked_at) VALUES ($app, $at);", new { app = listing.AppId, at = listing.CheckedAt }, transaction, cancellationToken).ConfigureAwait(false);
            foreach (var item in listing.Items)
            {
                await connection.ExecuteAsync("""
                    INSERT OR REPLACE INTO dlc (app_id, dlc_id, name, blurb, soundtrack, price_cents, released_at, free, installed, expansion)
                    VALUES ($app, $id, $name, $blurb, $soundtrack, $price, $released, $free, $installed, $expansion);
                    """, new { app = listing.AppId, id = item.Id, name = item.Name, blurb = item.Blurb, soundtrack = item.IsSoundtrack, price = item.PriceCents, released = item.ReleasedAt, free = item.IsFree, installed = item.SeenInstalled, expansion = item.IsListedExpansion },
                    transaction, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);

    public Task SetDlcChoicesAsync(IReadOnlyCollection<DlcChoice> choices, CancellationToken cancellationToken)
        => database.TransactAsync(async (connection, transaction) =>
        {
            foreach (var choice in choices)
            {
                if (choice is { Owned: null, Kind: null })
                    await connection.ExecuteAsync("DELETE FROM dlc_choice WHERE dlc_id = $id;", new { id = choice.Id }, transaction, cancellationToken).ConfigureAwait(false);
                else
                    await connection.ExecuteAsync("""
                        INSERT INTO dlc_choice (dlc_id, owned, kind) VALUES ($id, $owned, $kind)
                        ON CONFLICT (dlc_id) DO UPDATE SET owned = excluded.owned, kind = excluded.kind;
                        """, new { id = choice.Id, owned = choice.Owned, kind = choice.Kind }, transaction, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);

    private static async Task<(IReadOnlyList<DlcListing> Listings, IReadOnlyList<DlcChoice> Choices)> LoadDlcAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        var checks = await connection.QueryAsync("SELECT app_id, checked_at FROM dlc_check;",
            row => (App: row.Text("app_id"), At: row.Time("checked_at")), transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        var items = await connection.QueryAsync("SELECT app_id, dlc_id, name, blurb, soundtrack, price_cents, released_at, free, installed, expansion FROM dlc;",
            row => (App: row.Text("app_id"), Item: new DlcItem(row.Text("dlc_id"), row.Text("name"), row.Text("blurb"), row.Flag("soundtrack"), row.IntOrNull("price_cents"),
                row.TimeOrNull("released_at"), row.Flag("free"), row.Flag("installed"), row.Flag("expansion"))), transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        var choices = await connection.QueryAsync("SELECT dlc_id, owned, kind FROM dlc_choice;",
            row => new DlcChoice(row.Text("dlc_id"), row.IntOrNull("owned") is { } owned ? owned != 0 : null, row.TextOrNull("kind") is { } kind ? Enum.Parse<DlcKind>(kind) : null),
            transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        var byApp = items.ToLookup(item => item.App, item => item.Item);
        return ([.. checks.Select(check => new DlcListing(check.App, check.At, [.. byApp[check.App]]))], choices);
    }
}
