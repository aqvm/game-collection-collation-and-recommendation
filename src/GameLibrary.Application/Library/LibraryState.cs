using GameLibrary.Application.Ports;

namespace GameLibrary.Application.Library;

/// <summary>
/// The single source of truth for what the library currently looks like. Every change is written to the
/// store first and then re-read, so the interface only ever shows what was actually saved.
/// </summary>
public sealed class LibraryState(ILibraryStore store, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;

    /// <summary>Raised after <see cref="Current"/> changes, on the synchronisation context the state was created on.</summary>
    public event Action<LibraryView>? Changed;

    public LibraryView Current { get; private set; } = LibraryView.Empty;

    public async Task<LibraryView> RefreshAsync(CancellationToken cancellationToken = default)
    {
        await _refresh.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = await store.LoadAsync(cancellationToken).ConfigureAwait(false);
            Current = LibraryView.Build(snapshot, time.GetUtcNow());
        }
        finally
        {
            _refresh.Release();
        }

        var view = Current;
        if (_context is null) Changed?.Invoke(view);
        else _context.Post(_ => Changed?.Invoke(view), null);
        return view;
    }

    public void Dispose() => _refresh.Dispose();
}
