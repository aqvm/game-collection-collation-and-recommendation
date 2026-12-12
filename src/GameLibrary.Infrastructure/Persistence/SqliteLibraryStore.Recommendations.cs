using System.Text.Json;
using GameLibrary.Domain;
using Microsoft.Data.Sqlite;

namespace GameLibrary.Infrastructure.Persistence;

public sealed partial class SqliteLibraryStore
{
    /// <summary>Play counts as following a recommendation only within this many days of accepting it.</summary>
    private const int PlayedWithinDays = 3;

    /// <summary>Every identity a live game has absorbed, itself included, so a merge never loses what was said about either.</summary>
    private const string AbsorbedBy = "WITH RECURSIVE absorbed (id) AS (SELECT $game UNION SELECT g.id FROM game g JOIN absorbed a ON g.merged_into = a.id)";

    public Task RecordRecommendationAsync(RecommendationEvent answer, TimeSpan correctionWindow, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync("""
            INSERT INTO recommendation (id, game_id, decided_at, decision, after_correction, policy_version, targets, eligible, score, contributions, playtime_minutes, played_at)
            VALUES ($id, $game, $at, $decision,
                EXISTS (SELECT 1 FROM trait_override WHERE game_id = $game AND changed_at >= $since),
                $version, $targets, $eligible, $score, $contributions, $minutes, $played);
            """,
            new
            {
                id = answer.Id,
                game = answer.GameId,
                at = answer.DecidedAt,
                decision = answer.Decision,
                since = answer.DecidedAt - correctionWindow,
                version = answer.Recommendation.PolicyVersion,
                targets = JsonSerializer.Serialize(answer.Request.Targets.ToDictionary(item => item.Key.ToString(), item => item.Value), DetailsJson),
                eligible = answer.EligibleCount,
                score = answer.Recommendation.Total,
                contributions = JsonSerializer.Serialize(answer.Recommendation.Contributions, DetailsJson),
                minutes = answer.PlaytimeMinutes,
                played = answer.PlayedAt,
            },
            transaction, cancellationToken), cancellationToken);

    public Task RemoveRecommendationAsync(Guid id, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => connection.ExecuteAsync("DELETE FROM recommendation WHERE id = $id;", new { id }, transaction, cancellationToken), cancellationToken);

    public Task SetNeverRecommendAsync(GameId game, bool never, DateTimeOffset changedAt, CancellationToken cancellationToken)
        => database.TransactAsync((connection, transaction) => never
            ? connection.ExecuteAsync("INSERT INTO never_recommend (game_id, changed_at) VALUES ($game, $at) ON CONFLICT (game_id) DO NOTHING;", new { game, at = changedAt }, transaction, cancellationToken)
            : connection.ExecuteAsync($"{AbsorbedBy} DELETE FROM never_recommend WHERE game_id IN (SELECT id FROM absorbed);", new { game }, transaction, cancellationToken), cancellationToken);

    /// <summary>
    /// Notes which accepted recommendations were then played, going by a platform's own report. It is cautious:
    /// playtime must have grown and the last session must fall within a few days of the answer.
    /// </summary>
    private static Task<int> AttributePlayAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
        => connection.ExecuteAsync("""
            UPDATE recommendation SET played_at = (SELECT max(last_played_at) FROM copy WHERE copy.game_id = recommendation.game_id)
            WHERE decision = 'Accepted' AND played_at IS NULL
                AND (SELECT sum(playtime_minutes) FROM copy WHERE copy.game_id = recommendation.game_id) > playtime_minutes
                AND (SELECT julianday(max(last_played_at)) FROM copy WHERE copy.game_id = recommendation.game_id)
                    BETWEEN julianday(decided_at) AND julianday(decided_at) + $days;
            """, new { days = PlayedWithinDays }, transaction, cancellationToken);

    private static async Task<(List<RecommendationEvent>, HashSet<GameId>)> LoadRecommendationsAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        var merges = (await connection.QueryAsync("SELECT id, merged_into FROM game WHERE merged_into IS NOT NULL;", row => (From: row.GameId("id"), Into: row.GameId("merged_into")),
            transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false)).ToDictionary(merge => merge.From, merge => merge.Into);
        GameId Live(GameId id)
        {
            for (var hops = 0; hops < 64 && merges.TryGetValue(id, out var into); hops++)
                id = into;
            return id;
        }

        var answers = await connection.QueryAsync("SELECT * FROM recommendation;", row => new RecommendationEvent(
            row.Guid("id"),
            row.Time("decided_at"),
            row.Enum<RecommendationDecision>("decision"),
            new TonightRequest(JsonSerializer.Deserialize<Dictionary<string, double>>(row.Text("targets"), DetailsJson)!.ToDictionary(item => Enum.Parse<Trait>(item.Key), item => item.Value)),
            row.Int("eligible"),
            new Recommendation(Live(row.GameId("game_id")), row.Double("score"), JsonSerializer.Deserialize<FitContribution[]>(row.Text("contributions"), DetailsJson)!, row.Int("policy_version")),
            row.Int("playtime_minutes"),
            row.Flag("after_correction"),
            row.TimeOrNull("played_at")), transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        var never = await connection.QueryAsync("SELECT game_id FROM never_recommend;", row => Live(row.GameId("game_id")), transaction: transaction, cancellationToken: cancellationToken).ConfigureAwait(false);
        return (answers, [.. never]);
    }
}
