using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Composition;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Shell;

/// <summary>The pages a person can visit, in sidebar order.</summary>
internal enum Destination { Home, Tonight, Library, Backlog, Duplicates, Connections, Tags, Charts, Settings }

/// <summary>
/// What every page shares: the services, the current library view, notifications, dialogs, navigation,
/// and the undo history. Pages never talk to each other directly; they talk to the workspace.
/// </summary>
internal sealed class Workspace
{
    private const int UndoDepth = 25;
    private readonly List<(Change Change, ToastViewModel? Toast)> _undo = [];

    public Workspace(AppServices services, Notifications notifications, DialogHost dialogs)
    {
        Services = services;
        Notifications = notifications;
        Dialogs = dialogs;
        View = services.Library.Current;
        services.Library.Changed += view =>
        {
            Changing?.Invoke(View, view);
            View = view;
            ViewChanged?.Invoke(view);
        };
    }

    public AppServices Services { get; }

    public LibraryView View { get; private set; }

    public DateTimeOffset Now => Services.Time.GetUtcNow();

    public Notifications Notifications { get; }

    public DialogHost Dialogs { get; }

    public event Action<LibraryView, LibraryView>? Changing;

    public event Action<LibraryView>? ViewChanged;

    public event Action<Destination, GameId?>? NavigationRequested;

    /// <summary>Asks for one tag to be opened on the tags page.</summary>
    public event Action<string>? TagRequested;

    public bool CanUndo => _undo.Count > 0;

    /// <summary>Raised when a change has just been undone.</summary>
    public event Action? Undone;

    /// <summary>Raised when the person asks to undo and there is nothing left to undo.</summary>
    public event Action? NothingToUndo;

    public void Navigate(Destination page, GameId? game = null) => NavigationRequested?.Invoke(page, game);

    /// <summary>Raised when the person has just finished one or more games: not for changes that undo or repeat it.</summary>
    public event Action<IReadOnlyList<GameId>>? Finished;

    /// <summary>Raised when the person has just moved games into another state with a moment of its own, such as starting them.</summary>
    public event Action<IReadOnlyList<GameId>, LifecycleState>? Reached;

    /// <summary>Raised for a moment that belongs to no single game, such as a library arriving or a queue cleared.</summary>
    public event Action<Moment>? Marked;

    /// <summary>Marks a moment the person caused. Routine background work never calls this.</summary>
    public void Mark(Moment moment) => Marked?.Invoke(moment);

    public void OpenTag(string tag) => TagRequested?.Invoke(tag);

    /// <summary>
    /// Runs a change off the interface thread, then confirms it with a notification that can undo it.
    /// Failures become notifications rather than exceptions: nothing a person does should crash the app.
    /// </summary>
    public Task RunAsync(Func<CancellationToken, Task<Change>> action) => TryRunAsync(action);

    /// <summary>As <see cref="RunAsync"/>, and says whether the change was made.</summary>
    public async Task<bool> TryRunAsync(Func<CancellationToken, Task<Change>> action)
    {
        try
        {
            var change = await Task.Run(() => action(CancellationToken.None));
            Remember(change);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Notifications.Show(Friendly(exception), ToastKind.Error);
            return false;
        }
    }

    /// <summary>Sets a lifecycle state, and marks the moment when that finishes a game.</summary>
    public Task MarkAsync(IReadOnlyCollection<GameId> games, LifecycleState state)
        => FinishingAsync(games, state, token => Services.Curation.SetLifecycleAsync(games, state, token));

    /// <summary>Accepts the app's suggested state for a game, which may also finish it.</summary>
    public Task AcceptSuggestionAsync(GameId game)
        => FinishingAsync([game], View.Find(game)?.Suggestion?.State, token => Services.Curation.AcceptSuggestionAsync(game, token));

    private async Task FinishingAsync(IReadOnlyCollection<GameId> games, LifecycleState? state, Func<CancellationToken, Task<Change>> action)
    {
        // Only games that were not already there: repeating a state is not a moment.
        GameId[] reaching = state is { } target && Moment.For(target) is not null ? [.. games.Where(id => View.Find(id) is { } entry && entry.Game.State != target)] : [];
        // The moment answers the press, not the save: waiting for the disk puts a gap between the hand and the
        // burst. A save that fails says so with its own notification.
        if (reaching.Length > 0)
        {
            if (state == LifecycleState.Done) Finished?.Invoke(reaching);
            else Reached?.Invoke(reaching, state!.Value);
        }
        await TryRunAsync(action);
    }

    /// <summary>Starts looking for covers, after games have arrived that may not have one.</summary>
    public void FetchCovers()
    {
        if (Services.Options.FetchArtworkInBackground)
            _ = Services.Artwork.FetchMissingAsync();
    }

    /// <summary>Raised as the person asks for two games to be merged, source first, before anything is saved.</summary>
    public event Action<GameId, GameId>? Merging;

    /// <summary>Raised when a merge announced by <see cref="Merging"/> could not be saved.</summary>
    public event Action<GameId, GameId>? MergeFailed;

    /// <summary>Merges one game into another. The effect answers the press, not the save, which takes a while in a large library.</summary>
    public async Task MergeAsync(GameId source, GameId target)
    {
        Merging?.Invoke(source, target);
        if (!await TryRunAsync(token => Services.Identity.MergeAsync(source, target, token)))
            MergeFailed?.Invoke(source, target);
    }

    /// <summary>Runs work that has no undo, reporting failure as a notification.</summary>
    public async Task<bool> TryAsync(Func<Task> action, string? success = null)
    {
        try
        {
            await action();
            if (success is not null)
                Notifications.Show(success, ToastKind.Success);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Notifications.Show(Friendly(exception), ToastKind.Error);
            return false;
        }
    }

    /// <summary>Undoes the most recent change that has not been undone yet.</summary>
    public Task UndoLatestAsync()
    {
        if (_undo.Count > 0) return UndoAsync(_undo[^1].Change);
        NothingToUndo?.Invoke();
        return Task.CompletedTask;
    }

    private void Remember(Change change)
    {
        if (change.Undo is null)
        {
            Notifications.Show(change.Description, ToastKind.Success);
            return;
        }

        var toast = Notifications.Show(change.Description, ToastKind.Success, () => UndoAsync(change));
        _undo.Add((change, toast));
        if (_undo.Count > UndoDepth)
        {
            _undo[0].Toast?.ForgetUndo();
            _undo.RemoveAt(0);
        }
    }

    private async Task UndoAsync(Change change)
    {
        var index = _undo.FindIndex(entry => ReferenceEquals(entry.Change, change));
        if (index < 0)
            return;
        var toast = _undo[index].Toast;
        _undo.RemoveAt(index);
        if (toast is not null)
            Notifications.Dismiss(toast);
        if (await TryAsync(() => Task.Run(() => change.Undo!(CancellationToken.None))))
        {
            Undone?.Invoke();
            Notifications.Show($"Undone: {Lowercase(change.Description)}", ToastKind.Info);
        }
    }

    private static string Lowercase(string text) => text.Length > 1 && char.IsUpper(text[0]) && !char.IsUpper(text[1]) ? char.ToLowerInvariant(text[0]) + text[1..] : text;

    public static string Friendly(Exception exception) => exception switch
    {
        HttpRequestException => "The connection failed. Check your internet connection and try again.",
        TaskCanceledException => "The request took too long and was stopped.",
        _ => exception.Message,
    };
}

internal enum ToastKind { Info, Success, Error }

internal sealed partial class ToastViewModel(string message, ToastKind kind, Func<Task>? undo, Action<ToastViewModel> dismiss) : ObservableObject
{
    public string Message { get; } = message;

    public ToastKind Kind { get; } = kind;

    private bool _seen;

    /// <summary>True the first time it is asked: a toast reacts as it arrives, not each time the list shows it again.</summary>
    public bool TakeFresh() => !_seen && (_seen = true);

    private Func<Task>? _undo = undo;
    public bool CanUndo => _undo is not null;

    public void ForgetUndo()
    {
        _undo = null;
        OnPropertyChanged(nameof(CanUndo));
    }

    [RelayCommand]
    private Task Undo() => _undo?.Invoke() ?? Task.CompletedTask;

    [RelayCommand]
    private void Dismiss() => dismiss(this);
}

/// <summary>Session history, newest first. Only the badge is live while the flyout is closed.</summary>
internal sealed class Notifications : ObservableObject
{
    internal const int Capacity = 50;
    private int _unread;
    public int Unread { get => _unread; private set => SetProperty(ref _unread, value); }
    public ObservableCollection<ToastViewModel> Items { get; } = [];
    public bool IsOpen { get; private set; }

    public void SetOpen(bool open)
    {
        IsOpen = open;
        if (open) Unread = 0;
    }

    /// <summary>Raised for each new notification, which otherwise waits unseen behind the bell.</summary>
    public event Action<ToastViewModel>? Shown;

    public ToastViewModel Show(string message, ToastKind kind = ToastKind.Info, Func<Task>? undo = null)
    {
        var toast = new ToastViewModel(message, kind, undo, Dismiss);
        Items.Insert(0, toast);
        if (Items.Count > Capacity) Items.RemoveAt(Capacity);
        if (!IsOpen) Unread = Math.Min(Items.Count, Unread + 1);
        Shown?.Invoke(toast);
        return toast;
    }

    public void Dismiss(ToastViewModel toast)
    {
        var index = Items.IndexOf(toast);
        if (index < 0) return;
        Items.RemoveAt(index);
        if (index < Unread) Unread--;
    }

    public void Clear()
    {
        Items.Clear();
        Unread = 0;
    }
}
