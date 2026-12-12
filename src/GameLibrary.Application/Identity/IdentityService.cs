using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Identity;

/// <summary>
/// Merges duplicates, splits wrongly combined copies, and remembers pairs that are genuinely different.
/// Every decision is recorded and can be reverted.
/// </summary>
public sealed class IdentityService(IIdentityStore store, LibraryState library)
{
    public async Task<Change> MergeAsync(GameId source, GameId target, CancellationToken cancellationToken = default)
    {
        var (from, into) = (Title(source), Title(target));
        var decision = await store.MergeAsync(source, target, $"Merged “{from}” into “{into}”.", cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change($"Merged “{from}” into “{into}”.", token => RevertAsync(decision.Id, token));
    }

    public async Task<Change> SplitAsync(CopyKey copy, string title, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new ArgumentException("A separated game needs a title.", nameof(title));
        var decision = await store.SplitAsync(copy, title.Trim(), cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change($"Separated the {copy.Platform} copy as “{title.Trim()}”.", token => RevertAsync(decision.Id, token));
    }

    public async Task<Change> KeepSeparateAsync(GameId first, GameId second, CancellationToken cancellationToken = default)
    {
        var decision = await store.KeepSeparateAsync(first, second, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return new Change($"“{Title(first)}” and “{Title(second)}” will stay separate.", token => RevertAsync(decision.Id, token));
    }

    public async Task RevertAsync(Guid decisionId, CancellationToken cancellationToken = default)
    {
        await store.RevertAsync(decisionId, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    private string Title(GameId game) => library.Current.Find(game)?.Title ?? "Unknown game";
}
