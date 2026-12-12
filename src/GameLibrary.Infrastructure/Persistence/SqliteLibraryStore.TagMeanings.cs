using GameLibrary.Domain;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    public Task SetTagMeaningsAsync(string tag, IReadOnlyDictionary<Trait, PersonalMeaning?> changes, DateTimeOffset changedAt, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        if (changes.Values.Any(meaning => meaning?.Pull is < 0 or > 1))
            throw new ArgumentOutOfRangeException(nameof(changes), "A scale value runs from 0 to 1.");
        return database.TransactAsync(async (connection, transaction) =>
        {
            foreach (var (trait, meaning) in changes)
            {
                if (meaning is { } set)
                    await connection.ExecuteAsync("""
                        INSERT INTO tag_meaning (tag, trait, pull, changed_at) VALUES ($tag, $trait, $pull, $at)
                        ON CONFLICT (tag, trait) DO UPDATE SET pull = excluded.pull, changed_at = excluded.changed_at;
                        """, new { tag, trait, pull = set.Pull, at = changedAt }, transaction, cancellationToken).ConfigureAwait(false);
                else
                    await connection.ExecuteAsync("DELETE FROM tag_meaning WHERE tag = $tag AND trait = $trait;", new { tag, trait }, transaction, cancellationToken).ConfigureAwait(false);
            }
        }, cancellationToken);
    }

    private static Task<List<TagMeaning>> LoadTagMeaningsAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
        => connection.QueryAsync(
            "SELECT tag, trait, pull, changed_at FROM tag_meaning;",
            row => new TagMeaning(row.Text("tag"), row.Enum<Trait>("trait"), row.DoubleOrNull("pull"), row.Time("changed_at")),
            transaction: transaction, cancellationToken: cancellationToken);
}
