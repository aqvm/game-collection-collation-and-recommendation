using GameLibrary.Application.Ports;

namespace GameLibrary.Application.Activity;

public enum ActivityState { Running, Completed, Failed, Cancelled }

/// <summary>An immutable picture of one background activity at one moment.</summary>
public sealed record ActivityStatus(
    Guid Id,
    string Kind,
    string Title,
    ActivityState State,
    string Phase,
    int Completed,
    int? Total,
    string? Detail,
    DateTimeOffset StartedAt,
    DateTimeOffset UpdatedAt)
{
    public bool IsRunning => State == ActivityState.Running;

    /// <summary>Progress between 0 and 1 when the amount of work is known.</summary>
    public double? Fraction => Total is > 0 ? Math.Clamp((double)Completed / Total.Value, 0, 1) : null;
}

/// <summary>What a running activity uses to say what it is doing. A spinner alone is never enough.</summary>
public interface IActivityProgress
{
    CancellationToken Cancellation { get; }

    /// <summary>Begins a named phase, optionally with a known amount of work.</summary>
    void Phase(string phase, int? total = null);

    /// <summary>Records completed work within the phase, optionally naming the item just finished.</summary>
    void Advance(string? detail = null, int count = 1);
}

/// <summary>
/// Runs background work off the interface thread and reports precise, throttled progress. Status changes are
/// raised on the synchronisation context the center was created on, so an interface can bind to them directly.
/// One activity of a given kind runs at a time; starting a running kind returns the one already in flight.
/// </summary>
public sealed class ActivityCenter
{
    private const int HistoryLimit = 40;
    private static readonly TimeSpan ReportInterval = TimeSpan.FromMilliseconds(60);

    private readonly TimeProvider _time;
    private readonly IStructuredLogger _log;
    private readonly SynchronizationContext? _context;
    private readonly Lock _gate = new();
    private readonly List<ActivityStatus> _history = [];
    private readonly Dictionary<Guid, CancellationTokenSource> _cancellations = [];
    private readonly Dictionary<string, (Guid Id, Task<ActivityStatus> Task)> _running = new(StringComparer.Ordinal);

    public ActivityCenter(TimeProvider time, IStructuredLogger log)
    {
        _time = time;
        _log = log;
        _context = SynchronizationContext.Current;
    }

    /// <summary>Raised whenever an activity starts, progresses, or finishes.</summary>
    public event Action<ActivityStatus>? Changed;

    /// <summary>Recent activities, newest first.</summary>
    public IReadOnlyList<ActivityStatus> History
    {
        get { lock (_gate) return [.. _history]; }
    }

    public bool IsRunning(string kind)
    {
        lock (_gate) return _running.ContainsKey(kind);
    }

    /// <summary>
    /// Starts <paramref name="work"/>, which returns a one-line outcome for the person. The returned task
    /// completes with the final status; it never faults, because failure is itself a reported outcome.
    /// </summary>
    public Task<ActivityStatus> Start(string kind, string title, Func<IActivityProgress, Task<string>> work, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_running.TryGetValue(kind, out var existing)) return existing.Task;
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var now = _time.GetUtcNow();
            var progress = new Progress(this, new ActivityStatus(Guid.NewGuid(), kind, title, ActivityState.Running, "Starting", 0, null, null, now, now), cancellation.Token);
            _cancellations[progress.Id] = cancellation;
            var task = Task.Run(() => RunAsync(progress, work), CancellationToken.None);
            _running[kind] = (progress.Id, task);
            return task;
        }
    }

    public void Cancel(Guid activityId)
    {
        lock (_gate)
            if (_cancellations.TryGetValue(activityId, out var cancellation)) cancellation.Cancel();
    }

    /// <summary>Cancels the running activity of a kind, if there is one, and waits until it has really stopped.</summary>
    public Task StopAsync(string kind)
    {
        lock (_gate)
        {
            if (!_running.TryGetValue(kind, out var running)) return Task.CompletedTask;
            Cancel(running.Id);
            return running.Task;
        }
    }

    private async Task<ActivityStatus> RunAsync(Progress progress, Func<IActivityProgress, Task<string>> work)
    {
        Publish(progress.Current);
        _log.Write("activity.started", new Dictionary<string, object?> { ["phase"] = progress.Current.Kind });
        ActivityStatus final;
        try
        {
            var outcome = await work(progress).ConfigureAwait(false);
            final = progress.Finish(ActivityState.Completed, "Done", outcome);
        }
        catch (OperationCanceledException) when (progress.Cancellation.IsCancellationRequested)
        {
            final = progress.Finish(ActivityState.Cancelled, "Cancelled", "Stopped safely. Nothing already saved was lost.");
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            final = progress.Finish(ActivityState.Failed, "Failed", exception.Message);
        }

        _log.Write("activity.finished", new Dictionary<string, object?>
        {
            ["phase"] = final.Kind,
            ["outcome"] = final.State.ToString(),
            ["count"] = final.Completed,
            ["durationMs"] = (long)(final.UpdatedAt - final.StartedAt).TotalMilliseconds,
        });

        lock (_gate)
        {
            _running.Remove(final.Kind);
            if (_cancellations.Remove(final.Id, out var cancellation)) cancellation.Dispose();
        }

        Publish(final);
        return final;
    }

    private void Publish(ActivityStatus status)
    {
        lock (_gate)
        {
            var index = _history.FindIndex(item => item.Id == status.Id);
            if (index >= 0) _history[index] = status;
            else
            {
                _history.Insert(0, status);
                if (_history.Count > HistoryLimit) _history.RemoveAt(_history.Count - 1);
            }
        }

        if (_context is null) Changed?.Invoke(status);
        else _context.Post(_ => Changed?.Invoke(status), null);
    }

    private sealed class Progress(ActivityCenter center, ActivityStatus initial, CancellationToken cancellation) : IActivityProgress
    {
        private readonly Lock _gate = new();
        private long _lastReport;

        public ActivityStatus Current { get; private set; } = initial;

        public Guid Id => Current.Id;

        public CancellationToken Cancellation => cancellation;

        public void Phase(string phase, int? total = null)
        {
            cancellation.ThrowIfCancellationRequested();
            Update(status => status with { Phase = phase, Completed = 0, Total = total, Detail = null }, force: true);
        }

        public void Advance(string? detail = null, int count = 1)
        {
            cancellation.ThrowIfCancellationRequested();
            Update(status => status with { Completed = status.Completed + count, Detail = detail ?? status.Detail }, force: false);
        }

        public ActivityStatus Finish(ActivityState state, string phase, string detail)
        {
            lock (_gate)
            {
                Current = Current with { State = state, Phase = phase, Detail = detail, UpdatedAt = center._time.GetUtcNow() };
                return Current;
            }
        }

        private void Update(Func<ActivityStatus, ActivityStatus> change, bool force)
        {
            // Publishing inside the lock keeps reports in order when parallel work advances concurrently.
            lock (_gate)
            {
                Current = change(Current) with { UpdatedAt = center._time.GetUtcNow() };
                var now = center._time.GetTimestamp();
                var due = force || Current.Completed == Current.Total || center._time.GetElapsedTime(_lastReport, now) >= ReportInterval;
                if (!due) return;
                _lastReport = now;
                center.Publish(Current);
            }
        }
    }
}
