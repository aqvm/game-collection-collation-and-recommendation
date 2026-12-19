using System.Text.Json;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Domain;

namespace GameLibrary.Application.Dlc;

/// <summary>How politely DLC is refreshed in the background. Tests set the waits to zero.</summary>
public sealed record DlcRefreshOptions
{
    /// <summary>The pause between two games. Steam's store allows about one request every second and a half.</summary>
    public TimeSpan PauseBetweenGames { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>The wait after the store asks us to slow down, before trying that game once more.</summary>
    public TimeSpan BusyWait { get; init; } = TimeSpan.FromMinutes(5);

    public TimeSpan RefreshAfter { get; init; } = TimeSpan.FromDays(30);

    /// <summary>Consecutive failures after which the store is left alone until the next run.</summary>
    public int FailuresBeforeGivingUp { get; init; } = 3;

    /// <summary>How many games are saved between two redraws of the library.</summary>
    public int GamesPerRefresh { get; init; } = 10;
}

/// <summary>
/// Looks DLC up, for one game when asked or for the whole library in the background, and records what the person says
/// about it. Each game is saved as soon as it is read, so stopping loses nothing.
/// </summary>
public sealed class DlcService(IDlcSource source, IDlcStore store, LibraryState library, TimeProvider time, IDlcExpansions? expansions = null,
    ActivityCenter? activity = null, DlcRefreshOptions? options = null)
{
    public const string Kind = "dlc";
    private readonly DlcRefreshOptions _options = options ?? new DlcRefreshOptions();
    private readonly HashSet<string> _unlisted = new(StringComparer.Ordinal);

    public async Task CheckAsync(string appId, CancellationToken cancellationToken = default)
    {
        await ReadAsync(appId, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Checks every game that has not been checked lately, the backlog first.</summary>
    public Task<ActivityStatus> RefreshAllAsync()
        => (activity ?? throw new InvalidOperationException("Background work is not available.")).Start(Kind, "Checking DLC", RefreshAsync);

    /// <summary>The games to ask about now, most important first.</summary>
    public IReadOnlyList<string> Due(LibraryView view)
    {
        var now = time.GetUtcNow();
        var rank = view.Backlog.ToDictionary(placement => placement.GameId, placement => placement.Rank);
        return
        [
            .. view.Active
                .Where(entry => entry.DlcAppId is { } appId && !_unlisted.Contains(appId) && (entry.Dlc is null || now - entry.Dlc.CheckedAt >= _options.RefreshAfter))
                .OrderBy(entry => rank.GetValueOrDefault(entry.Id, int.MaxValue))
                .ThenBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(entry => entry.DlcAppId!)
                .Distinct(StringComparer.Ordinal),
        ];
    }

    private async Task<string> RefreshAsync(IActivityProgress progress)
    {
        var due = Due(library.Current);
        if (due.Count == 0)
            return "Every game's DLC was checked recently.";

        progress.Phase("Checking DLC", due.Count);
        var (read, unsaved, failures) = (0, 0, 0);
        try
        {
            foreach (var appId in due)
            {
                switch (await TryReadAsync(appId, progress.Cancellation).ConfigureAwait(false))
                {
                    case true:
                        (read, unsaved, failures) = (read + 1, unsaved + 1, 0);
                        break;
                    case false when ++failures >= _options.FailuresBeforeGivingUp:
                        return $"Checked {read:N0} of {due.Count:N0}. Steam's store could not be read, so the rest will be tried another time.";
                }

                progress.Advance();
                if (unsaved >= _options.GamesPerRefresh)
                {
                    await library.RefreshAsync(progress.Cancellation).ConfigureAwait(false);
                    unsaved = 0;
                }

                await PauseAsync(_options.PauseBetweenGames, progress.Cancellation).ConfigureAwait(false);
            }
        }
        finally
        {
            // Whatever was saved is shown, even when the person stopped the round.
            if (unsaved > 0)
                await library.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
        }

        return read == due.Count
            ? $"Checked {read:N0} {(read == 1 ? "game" : "games")} for DLC."
            : $"Checked {read:N0} of {due.Count:N0} games for DLC; the store does not list the rest.";
    }

    /// <summary>True if the game was read, false if the store failed, null if the store does not list it.</summary>
    private async Task<bool?> TryReadAsync(string appId, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await ReadAsync(appId, cancellationToken).ConfigureAwait(false);
                return true;
            }
            catch (DlcUnlistedException)
            {
                // Asked again next time the app runs; until then there is no reason to.
                _unlisted.Add(appId);
                return null;
            }
            catch (SourceBusyException) when (attempt == 0)
            {
                await PauseAsync(_options.BusyWait, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is SourceBusyException or HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
                || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return false;
            }
        }
    }

    private async Task ReadAsync(string appId, CancellationToken cancellationToken)
    {
        var items = await source.FetchAsync(appId, cancellationToken).ConfigureAwait(false);
        items = await MarkExpansionsAsync(appId, items, cancellationToken).ConfigureAwait(false);
        var listing = new DlcListing(appId, time.GetUtcNow(), items);
        await store.SaveDlcAsync(listing, cancellationToken).ConfigureAwait(false);

        // Disconnecting removes the credentials, then deletes. A check still under way can save after that delete, so
        // it looks again once it has saved, and takes back what it may no longer keep.
        if (items.Any(item => item.IsListedExpansion) && !await expansions!.IsReadyAsync(cancellationToken).ConfigureAwait(false))
            await store.SaveDlcAsync(listing with { Items = [.. items.Select(item => item with { IsListedExpansion = false })] }, cancellationToken).ConfigureAwait(false);
    }

    private Task PauseAsync(TimeSpan duration, CancellationToken cancellationToken)
        => duration <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(duration, time, cancellationToken);

    /// <summary>
    /// Adds what the second source knows. It is only ever a help: when it cannot be asked, the check still succeeds
    /// and what it said last time is kept. Once it is disconnected, nothing it said is kept.
    /// </summary>
    private async Task<IReadOnlyList<DlcItem>> MarkExpansionsAsync(string appId, IReadOnlyList<DlcItem> items, CancellationToken cancellationToken)
    {
        if (expansions is null || items.Count == 0)
            return items;
        if (!await expansions.IsReadyAsync(cancellationToken).ConfigureAwait(false))
            return items;
        IReadOnlySet<string>? found = null;
        try
        {
            found = await expansions.FindExpansionsAsync([.. items.Select(item => item.Id)], cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is SourceRefusedException or SourceBusyException or HttpRequestException or JsonException or InvalidOperationException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
        }

        found ??= library.Current.Entries
            .FirstOrDefault(entry => entry.DlcAppId == appId)?.Dlc?.Lines
            .Where(line => line.Item.IsListedExpansion)
            .Select(line => line.Item.Id)
            .ToHashSet() ?? [];
        return [.. items.Select(item => item with { IsListedExpansion = found.Contains(item.Id) })];
    }

    /// <summary>Records that these are, or are not, owned.</summary>
    public Task<Change> SetOwnedAsync(IReadOnlyCollection<string> dlcIds, bool owned, string description, CancellationToken cancellationToken = default)
        => ChangeAsync(dlcIds, choice => choice with { Owned = owned }, (now, was) => now with { Owned = was.Owned }, description, cancellationToken);

    /// <summary>Records the person's own judgement of what an item is.</summary>
    public Task<Change> SetKindAsync(string dlcId, DlcKind kind, string description, CancellationToken cancellationToken = default)
        => ChangeAsync([dlcId], choice => choice with { Kind = kind }, (now, was) => now with { Kind = was.Kind }, description, cancellationToken);

    /// <param name="restore">
    /// Puts back the one thing this change altered. Undo can be used out of order, so what was said since about the
    /// same item must stay.
    /// </param>
    private async Task<Change> ChangeAsync(IReadOnlyCollection<string> dlcIds, Func<DlcChoice, DlcChoice> change, Func<DlcChoice, DlcChoice, DlcChoice> restore,
        string description, CancellationToken cancellationToken)
    {
        DlcChoice[] before = [.. dlcIds.Select(Choice)];
        await ApplyAsync([.. before.Select(change)], cancellationToken).ConfigureAwait(false);
        return new Change(description, token => ApplyAsync([.. before.Select(was => restore(Choice(was.Id), was))], token));
    }

    private DlcChoice Choice(string dlcId) => library.Current.DlcChoices.GetValueOrDefault(dlcId) ?? new DlcChoice(dlcId, null, null);

    private async Task ApplyAsync(IReadOnlyCollection<DlcChoice> choices, CancellationToken cancellationToken)
    {
        await store.SetDlcChoicesAsync(choices, cancellationToken).ConfigureAwait(false);
        await library.RefreshAsync(cancellationToken).ConfigureAwait(false);
    }
}
