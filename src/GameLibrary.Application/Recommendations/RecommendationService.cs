using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Application.Recommendations;

/// <summary>Asks the policy for tonight's game and remembers what the person said to it.</summary>
public sealed class RecommendationService(IRecommendationStore store, LibraryState library, TimeProvider time)
{
    /// <summary>A correction this recent belongs to the same sitting as the answer that follows it.</summary>
    private static readonly TimeSpan CorrectionWindow = TimeSpan.FromHours(1);

    public RecommendationResult Recommend(TonightRequest request)
    {
        var view = library.Current;
        return RecommendationPolicy.Recommend(view.Candidates, request, view.Feedback, time.GetUtcNow());
    }

    /// <summary>The up-to-date reasons for a game already shown, whether or not it would still be chosen.</summary>
    public Recommendation? Explain(GameId game, TonightRequest request)
    {
        var view = library.Current;
        return RecommendationPolicy.Explain(game, view.Candidates, request, view.Feedback, time.GetUtcNow());
    }

    public Task<Change> AcceptAsync(RecommendationResult result, TonightRequest request, CancellationToken cancellationToken = default)
        => AnswerAsync(result, request, RecommendationDecision.Accepted, title => $"{title} it is. Enjoy!", cancellationToken);

    public Task<Change> RejectAsync(RecommendationResult result, TonightRequest request, CancellationToken cancellationToken = default)
        => AnswerAsync(result, request, RecommendationDecision.Rejected, title => $"{title} is set aside for tonight.", cancellationToken);

    /// <summary>Stops or resumes recommending a game. It stays in the library and the backlog either way.</summary>
    public async Task<Change> SetNeverAsync(GameId game, bool never, CancellationToken cancellationToken = default)
    {
        var title = TitleOf(game);
        await SaveAsync(never, cancellationToken).ConfigureAwait(false);
        return new Change(never ? $"{title} will not be recommended again." : $"{title} can be recommended again.", token => SaveAsync(!never, token));

        async Task SaveAsync(bool to, CancellationToken token)
        {
            await store.SetNeverRecommendAsync(game, to, time.GetUtcNow(), token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        }
    }

    private async Task<Change> AnswerAsync(RecommendationResult result, TonightRequest request, RecommendationDecision decision, Func<string, string> describe, CancellationToken cancellationToken)
    {
        var chosen = result.Chosen ?? throw new InvalidOperationException("There is no recommendation to answer.");
        var title = TitleOf(chosen.GameId);
        var answer = new RecommendationEvent(Guid.NewGuid(), time.GetUtcNow(), decision, request, result.EligibleCount, chosen, library.Current[chosen.GameId].PlaytimeMinutes);
        await store.RecordRecommendationAsync(answer, CorrectionWindow, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change(describe(title), async token =>
        {
            await store.RemoveRecommendationAsync(answer.Id, token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        });
    }

    private string TitleOf(GameId game) => library.Current.Find(game)?.Title ?? throw new InvalidOperationException("That game is no longer in the library.");
}
