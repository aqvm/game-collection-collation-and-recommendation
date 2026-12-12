using System.Text.Json;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Application.Ports;
using GameLibrary.Domain;

namespace GameLibrary.Application.Research;

/// <summary>How politely research proceeds. Tests set the waits to zero.</summary>
public sealed record ResearchOptions
{
    /// <summary>The pause between two requests to the same source.</summary>
    public TimeSpan PauseBetweenRequests { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>The longest the queue will wait when a source asks it to slow down, before trying once more.</summary>
    public TimeSpan LongestWait { get; init; } = TimeSpan.FromMinutes(5);

    /// <summary>When a game is looked up again, in case its tags have changed.</summary>
    public TimeSpan RefreshAfter { get; init; } = TimeSpan.FromDays(90);

    /// <summary>When a lookup that failed (rather than found nothing) is tried again.</summary>
    public TimeSpan RetryFailedAfter { get; init; } = TimeSpan.FromDays(1);

    /// <summary>Consecutive failed requests after which a source is left alone until the next run.</summary>
    public int FailuresBeforeGivingUp { get; init; } = 3;
}

/// <summary>
/// Gathers evidence about games in the background, one source at a time and one request at a time, so it never
/// competes with the interface or strains a provider. Games that matter soonest go first: the backlog in its
/// order, then the rest of the active library. Everything is checkpointed after each request, so cancelling or
/// closing the app loses nothing, and the next run continues where this one stopped.
/// </summary>
public sealed class ResearchService(
    IEnumerable<IMetadataSource> sources,
    IResearchStore store,
    LibraryState library,
    ActivityCenter activity,
    TimeProvider time,
    ResearchOptions? options = null)
{
    public const string Kind = "research";
    private readonly IMetadataSource[] _sources = [.. sources];
    private readonly ResearchOptions _options = options ?? new ResearchOptions();

    public Task<ActivityStatus> RunAsync() => activity.Start(Kind, "Researching games", RunAsync);

    /// <summary>
    /// Saves a person's correction of a scale, or with null returns the scale to what research says. The change
    /// can be undone, which restores whatever correction (or none) was there before.
    /// </summary>
    public async Task<Change> CorrectAsync(GameId game, Trait trait, double? value, CancellationToken cancellationToken = default)
    {
        var entry = library.Current.Find(game) ?? throw new InvalidOperationException("That game is no longer in the library.");
        var previous = entry.Trait(trait).Override;
        await SetAsync(value, cancellationToken).ConfigureAwait(false);
        var description = value is null
            ? $"{entry.Title} now uses the researched value."
            : $"Correction saved for {entry.Title}.";
        return new Change(description, token => SetAsync(previous, token));

        async Task SetAsync(double? to, CancellationToken token)
        {
            await store.SetTraitOverrideAsync(game, trait, to, time.GetUtcNow(), token).ConfigureAwait(false);
            await library.RefreshAsync(token).ConfigureAwait(false);
        }
    }

    /// <summary>The games a source should be asked about now, most important first.</summary>
    public IReadOnlyList<ResearchSubject> Due(IMetadataSource source, LibraryView view)
    {
        var now = time.GetUtcNow();
        var rank = view.Backlog.ToDictionary(placement => placement.GameId, placement => placement.Rank);
        return
        [
            .. view.Active
                .Select(entry => new ResearchSubject(entry.Id, entry.Title, entry.Copies))
                .Where(subject => source.CanDescribe(subject) && IsDue(view[subject.GameId], source.Source, now))
                .OrderBy(subject => rank.GetValueOrDefault(subject.GameId, int.MaxValue))
                .ThenBy(subject => subject.Title, StringComparer.CurrentCultureIgnoreCase),
        ];
    }

    private bool IsDue(LibraryEntry entry, EvidenceSource source, DateTimeOffset now)
        => entry.Research.FirstOrDefault(attempt => attempt.Source == source) switch
        {
            null => true,
            { Outcome: ResearchOutcome.Failed } failed => now - failed.AttemptedAt >= _options.RetryFailedAfter,
            var done => now - done.AttemptedAt >= _options.RefreshAfter,
        };

    private async Task<string> RunAsync(IActivityProgress progress)
    {
        var view = library.Current;
        var ready = new List<IMetadataSource>();
        foreach (var source in _sources)
        {
            if (await source.IsReadyAsync(progress.Cancellation).ConfigureAwait(false))
                ready.Add(source);
        }

        var plan = ready.Select(source => (source, due: Due(source, view))).Where(item => item.due.Count > 0).ToArray();
        var total = plan.Sum(item => item.due.Count);
        if (total == 0)
            return "Every game is up to date.";

        progress.Phase("Looking games up", total);
        var described = new HashSet<GameId>();
        var unreachable = new List<EvidenceSource>();
        var refusals = new List<string>();
        foreach (var (source, due) in plan)
        {
            progress.Phase($"Asking {Name(source.Source)}", total);
            try
            {
                if (!await ResearchAsync(source, due, described, progress).ConfigureAwait(false))
                    unreachable.Add(source.Source);
            }
            catch (SourceRefusedException refused)
            {
                refusals.Add(refused.Message);
            }

            await library.RefreshAsync(progress.Cancellation).ConfigureAwait(false);
        }

        var games = plan.SelectMany(item => item.due).Select(subject => subject.GameId).Distinct().Count();
        var outcome = described.Count == games
            ? $"Found evidence for {Presentation(games)}."
            : $"Found evidence for {described.Count:N0} of {Presentation(games)}; the rest are not described by these sources yet.";
        if (unreachable.Count > 0)
            outcome += $" {string.Join(" and ", unreachable.Select(Name))} could not be reached and will be tried again later.";
        return refusals.Count == 0 ? outcome : $"{outcome} {string.Join(" ", refusals)}";
    }

    /// <summary>Asks one source about its due games, batch by batch. Returns false if the source had to be given up.</summary>
    private async Task<bool> ResearchAsync(IMetadataSource source, IReadOnlyList<ResearchSubject> due, HashSet<GameId> described, IActivityProgress progress)
    {
        var failures = 0;
        foreach (var batch in due.Chunk(Math.Max(1, source.BatchSize)))
        {
            var evidence = await AskAsync(source, batch, progress.Cancellation).ConfigureAwait(false);
            var now = time.GetUtcNow();
            if (evidence is null)
            {
                await store.SaveResearchAsync([], [.. batch.Select(subject => new ResearchAttempt(subject.GameId, source.Source, now, ResearchOutcome.Failed))], progress.Cancellation).ConfigureAwait(false);
                progress.Advance(count: batch.Length);
                if (++failures >= _options.FailuresBeforeGivingUp)
                    return false;
                continue;
            }

            failures = 0;
            var found = evidence.Select(item => item.GameId).ToHashSet();
            described.UnionWith(found);
            var attempts = batch.Select(subject => new ResearchAttempt(subject.GameId, source.Source, now, found.Contains(subject.GameId) ? ResearchOutcome.Found : ResearchOutcome.NotFound)).ToArray();
            await store.SaveResearchAsync(evidence, attempts, progress.Cancellation).ConfigureAwait(false);
            progress.Advance(count: batch.Length);
            await PauseAsync(_options.PauseBetweenRequests, progress.Cancellation).ConfigureAwait(false);
        }
        return true;
    }

    /// <summary>One request, waiting once if the source asks to slow down. Null means the request failed.</summary>
    private async Task<IReadOnlyList<GameEvidence>?> AskAsync(IMetadataSource source, IReadOnlyList<ResearchSubject> batch, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await source.DescribeAsync(batch, cancellationToken).ConfigureAwait(false);
            }
            catch (SourceBusyException busy) when (attempt == 0)
            {
                await PauseAsync(busy.RetryAfter < _options.LongestWait ? busy.RetryAfter : _options.LongestWait, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is SourceBusyException or HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException
                || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return null;
            }
        }
    }

    private Task PauseAsync(TimeSpan duration, CancellationToken cancellationToken)
        => duration <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(duration, time, cancellationToken);

    private static string Presentation(int games) => games == 1 ? "1 game" : $"{games:N0} games";

    public static string Name(EvidenceSource source) => source switch
    {
        EvidenceSource.SteamTags or EvidenceSource.SteamStore => "Steam",
        EvidenceSource.Wikidata => "Wikidata",
        EvidenceSource.Igdb => "IGDB",
        _ => "your library",
    };
}
