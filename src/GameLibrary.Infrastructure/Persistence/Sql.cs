using System.Globalization;
using System.Reflection;
using GameLibrary.Domain;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

/// <summary>
/// A small, explicit data-access vocabulary over Microsoft.Data.Sqlite: parameters come from anonymous
/// objects, rows are read by column name, and every value has exactly one storage form.
/// Times are ISO 8601 text, identifiers are text, enums are their names, and booleans are 0 or 1.
/// </summary>
internal static class Sql
{
    public static async Task<int> ExecuteAsync(this SqliteConnection connection, string sql, object? parameters = null, SqliteTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        await using var command = connection.Prepare(sql, parameters, transaction);
        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public static async Task<List<T>> QueryAsync<T>(this SqliteConnection connection, string sql, Func<Row, T> map, object? parameters = null, SqliteTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        await using var command = connection.Prepare(sql, parameters, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var row = new Row(reader);
        var results = new List<T>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false)) results.Add(map(row));
        return results;
    }

    public static async Task<T?> SingleOrDefaultAsync<T>(this SqliteConnection connection, string sql, Func<Row, T> map, object? parameters = null, SqliteTransaction? transaction = null, CancellationToken cancellationToken = default)
        => (await connection.QueryAsync(sql, map, parameters, transaction, cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    public static async Task<long> ScalarAsync(this SqliteConnection connection, string sql, object? parameters = null, SqliteTransaction? transaction = null, CancellationToken cancellationToken = default)
    {
        await using var command = connection.Prepare(sql, parameters, transaction);
        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) ?? 0L, CultureInfo.InvariantCulture);
    }

    public static string Store(DateTimeOffset time) => time.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    public static DateTimeOffset ReadTime(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static SqliteCommand Prepare(this SqliteConnection connection, string sql, object? parameters, SqliteTransaction? transaction)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        if (parameters is null) return command;
        foreach (var property in parameters.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
            command.Parameters.AddWithValue("$" + property.Name, ToStorage(property.GetValue(parameters)));
        return command;
    }

    private static object ToStorage(object? value) => value switch
    {
        null => DBNull.Value,
        GameId id => id.ToString(),
        Guid guid => guid.ToString(),
        DateTimeOffset time => Store(time),
        bool flag => flag ? 1 : 0,
        Enum choice => choice.ToString(),
        uint number => (long)number,
        _ => value,
    };
}

/// <summary>Typed, name-based access to the current row of a reader.</summary>
internal sealed class Row(SqliteDataReader reader)
{
    public string Text(string column) => reader.GetString(reader.GetOrdinal(column));

    public string? TextOrNull(string column) => IsNull(column, out var ordinal) ? null : reader.GetString(ordinal);

    public int Int(string column) => reader.GetInt32(reader.GetOrdinal(column));

    public int? IntOrNull(string column) => IsNull(column, out var ordinal) ? null : reader.GetInt32(ordinal);

    public double Double(string column) => reader.GetDouble(reader.GetOrdinal(column));

    public double? DoubleOrNull(string column) => IsNull(column, out var ordinal) ? null : reader.GetDouble(ordinal);

    public long? LongOrNull(string column) => IsNull(column, out var ordinal) ? null : reader.GetInt64(ordinal);

    public bool Flag(string column) => reader.GetInt64(reader.GetOrdinal(column)) != 0;

    public Guid Guid(string column) => System.Guid.Parse(Text(column));

    public GameId GameId(string column) => Domain.GameId.Parse(Text(column));

    public DateTimeOffset Time(string column) => Sql.ReadTime(Text(column));

    public DateTimeOffset? TimeOrNull(string column) => TextOrNull(column) is { } text ? Sql.ReadTime(text) : null;

    public T Enum<T>(string column) where T : struct, Enum => System.Enum.Parse<T>(Text(column));

    private bool IsNull(string column, out int ordinal)
    {
        ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal);
    }
}
