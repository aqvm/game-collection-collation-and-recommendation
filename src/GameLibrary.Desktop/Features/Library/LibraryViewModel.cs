using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Dlc;
using GameLibrary.Application.Library;
using GameLibrary.Application.Research;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

internal enum SelectionGesture { Replace, Toggle, Extend }

/// <summary>A lifecycle filter chip, with how many games it would show.</summary>
internal sealed partial class StateFilterViewModel(LifecycleState? state, string label, Action<StateFilterViewModel> choose) : ObservableObject
{
    [RelayCommand]
    private void Choose() => choose(this);

    public LifecycleState? State { get; } = state;

    public string Label { get; } = label;

    [ObservableProperty]
    public partial int Count { get; set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>Actions for several selected games at once.</summary>
internal sealed partial class BulkActionsViewModel(Workspace workspace, IReadOnlyList<GameId> games, bool inPurgatory, Action clear)
{
    public string Heading { get; } = $"{Presentation.Count(games.Count, "game")} selected";

    public bool InPurgatory { get; } = inPurgatory;

    public bool InLibrary => !InPurgatory;

    public IReadOnlyList<LifecycleOption> Lifecycle { get; } = [.. Presentation.States.Select(state => new LifecycleOption(state, Presentation.Name(state), Presentation.Meaning(state), false,
        new AsyncRelayCommand(() => workspace.MarkAsync(games, state))))];

    [RelayCommand]
    private Task Pin() => workspace.RunAsync(token => workspace.Services.Curation.PinAsync(games, token));

    [RelayCommand]
    private Task RemoveFromBacklog() => workspace.RunAsync(token => workspace.Services.Curation.RemoveFromBacklogAsync(games, token));

    [RelayCommand]
    private Task RestoreToBacklog() => workspace.RunAsync(token => workspace.Services.Curation.RestoreToBacklogAsync(games, token));

    [RelayCommand]
    private Task SendToPurgatory() => workspace.RunAsync(token => workspace.Services.Curation.SendToPurgatoryAsync(games, token));

    [RelayCommand]
    private Task RestoreFromPurgatory() => workspace.RunAsync(token => workspace.Services.Curation.RestoreFromPurgatoryAsync(games, token));

    [RelayCommand]
    private void ClearSelection() => clear();
}

/// <summary>
/// The library: every game as a cover, searchable and filterable, with a detail pane for the selection.
/// Selection follows desktop conventions (click, Ctrl+click, Shift+click, arrows, Ctrl+A).
/// </summary>
internal sealed partial class LibraryViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly Dictionary<GameId, GameCardViewModel> _cards = [];
    private readonly HashSet<GameId> _selected = [];
    private int _anchor = -1;
    private int _focus = -1;
    private int _shuffle = Random.Shared.Next(1, 1_000_000);

    public LibraryViewModel(Workspace workspace)
    {
        _workspace = workspace;
        StateFilters = [new StateFilterViewModel(null, "All", FilterBy) { IsSelected = true }, .. Presentation.States.Select(state => new StateFilterViewModel(state, Presentation.Name(state), FilterBy))];
        MissingDlcFilter = new StateFilterViewModel(null, "Missing DLC", ToggleMissingDlc);
        Chips = [.. StateFilters, MissingDlcFilter];
        Sort = SortOption.All[0];
        workspace.ViewChanged += _ => Refresh();
        workspace.Services.Activity.Changed += OnActivityChanged;
        Refresh();
    }

    /// <summary>How much of the library research has described, and how many places are still guesses.</summary>
    [ObservableProperty]
    public partial string Readiness { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResearchNowCommand))]
    public partial bool IsResearching { get; private set; }

    /// <summary>What the last or current round of research is doing: progress while running, then its outcome.</summary>
    [ObservableProperty]
    public partial string? ResearchStatus { get; private set; }

    [ObservableProperty]
    public partial double? ResearchProgress { get; private set; }

    [RelayCommand(CanExecute = nameof(CanResearch))]
    private async Task ResearchNow()
    {
        var status = await _workspace.Services.Research.RunAsync();
        if (status.State == ActivityState.Failed && status.Detail is { } failure)
            _workspace.Notifications.Show(failure, ToastKind.Error);
    }

    private bool CanResearch() => !IsResearching;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CheckAllDlcCommand))]
    public partial bool IsCheckingDlc { get; private set; }

    [ObservableProperty]
    public partial string? DlcStatus { get; private set; }

    [ObservableProperty]
    public partial double? DlcProgress { get; private set; }

    [RelayCommand(CanExecute = nameof(CanCheckDlc))]
    private async Task CheckAllDlc()
    {
        var status = await _workspace.Services.Dlc.RefreshAllAsync();
        if (status.State == ActivityState.Failed && status.Detail is { } failure)
            _workspace.Notifications.Show(failure, ToastKind.Error);
    }

    private bool CanCheckDlc() => !IsCheckingDlc;

    [RelayCommand]
    private Task StopDlc() => _workspace.Services.Activity.StopAsync(DlcService.Kind);

    private void OnActivityChanged(ActivityStatus status)
    {
        if (status.Kind == DlcService.Kind)
        {
            IsCheckingDlc = status.IsRunning;
            DlcProgress = status.Fraction * 100;
            DlcStatus = status.IsRunning
                ? status.Total is > 0 ? $"Checking DLC, {status.Completed:N0} of {status.Total:N0}…" : "Finding games to check…"
                : status.Detail;
        }

        if (status.Kind != ResearchService.Kind) return;
        IsResearching = status.IsRunning;
        ResearchProgress = status.Fraction * 100;
        ResearchStatus = status.IsRunning
            ? status.Total is > 0 ? $"Researching {status.Completed:N0} of {status.Total:N0}…" : "Finding games to research…"
            : status.State == ActivityState.Cancelled ? "Stopped. What was found is kept." : status.Detail;
    }

    private static string DescribeReadiness(LibraryView view)
    {
        var active = view.Active.ToList();
        if (active.Count == 0)
            return "Nothing to research yet.";
        var described = active.Count(entry => entry.Evidence.Count > 0);
        var guesses = active.Count(entry => entry.Traits.Any(trait => trait.IsLowConfidence));
        var corrected = active.Count(entry => entry.Traits.Any(trait => trait.IsOverridden));
        var parts = new List<string> { $"{described:N0} of {Presentation.Count(active.Count, "game")} described" };
        if (guesses > 0) parts.Add($"{guesses:N0} still partly guessed");
        if (corrected > 0) parts.Add($"{corrected:N0} corrected by you");
        return string.Join(" · ", parts);
    }

    public IReadOnlyList<StateFilterViewModel> StateFilters { get; }

    /// <summary>Narrows whatever status is chosen to the games missing DLC that changes the play.</summary>
    public StateFilterViewModel MissingDlcFilter { get; }

    public IReadOnlyList<StateFilterViewModel> Chips { get; }

    private void ToggleMissingDlc(StateFilterViewModel filter)
    {
        filter.IsSelected = !filter.IsSelected;
        Refresh();
    }

    /// <summary>The library by status, shown in the pane while nothing is selected.</summary>
    public IReadOnlyList<StateFilterViewModel> StateBreakdown => [.. StateFilters.Skip(1)];

    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    public partial SortOption Sort { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InPurgatory))]
    public partial LibraryScope Scope { get; set; }

    public bool InPurgatory => Scope == LibraryScope.Purgatory;

    [ObservableProperty]
    public partial LifecycleState? StateFilter { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<GameCardViewModel> Items { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial int PurgatoryCount { get; private set; }

    public bool IsEmpty => Items.Count == 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail), nameof(HasPane), nameof(Pane))]
    public partial GameDetailViewModel? Detail { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBulk), nameof(HasPane), nameof(Pane))]
    public partial BulkActionsViewModel? Bulk { get; private set; }

    /// <summary>What the side pane shows: one game's detail, or actions for several.</summary>
    public object? Pane => (object?)Detail ?? Bulk;

    public bool HasDetail => Detail is not null;

    public bool HasBulk => Bulk is not null;

    public bool HasPane => HasDetail || HasBulk;

    /// <summary>The index the keyboard is on, for the view to bring into view.</summary>
    public int FocusIndex => _focus;

    public IReadOnlyCollection<GameId> Selected => _selected;

    partial void OnSearchChanged(string value) => Refresh();

    partial void OnSortChanged(SortOption value) => Refresh();

    partial void OnScopeChanged(LibraryScope value)
    {
        _selected.Clear();
        Refresh();
    }

    public void FilterBy(StateFilterViewModel filter)
    {
        foreach (var chip in StateFilters)
            chip.IsSelected = ReferenceEquals(chip, filter);
        StateFilter = filter.State;
        Refresh();
    }

    public event Action? Shuffling;

    /// <summary>Puts the games in an order nobody chose. Choosing any other order ends it.</summary>
    [RelayCommand]
    private void Shuffle()
    {
        Shuffling?.Invoke();
        _shuffle++;
        if (Sort == SortOption.Shuffled)
            Refresh();
        else
            Sort = SortOption.Shuffled;
    }

    [RelayCommand]
    private void ShowScope(LibraryScope scope) => Scope = scope;

    [RelayCommand]
    public void SelectAll()
    {
        _selected.UnionWith(Items.Select(card => card.Id));
        UpdateSelection();
    }

    [RelayCommand]
    public void ClearSelection()
    {
        _selected.Clear();
        _anchor = _focus = -1;
        UpdateSelection();
    }

    public void Select(GameCardViewModel card, SelectionGesture gesture)
    {
        var index = IndexOf(card.Id);
        if (index < 0)
            return;
        switch (gesture)
        {
            case SelectionGesture.Toggle:
                if (!_selected.Remove(card.Id))
                    _selected.Add(card.Id);
                _anchor = index;
                break;
            case SelectionGesture.Extend when _anchor >= 0:
                _selected.Clear();
                var (from, to) = _anchor <= index ? (_anchor, index) : (index, _anchor);
                for (var position = from; position <= to; position++)
                    _selected.Add(Items[position].Id);
                break;
            default:
                _selected.Clear();
                _selected.Add(card.Id);
                _anchor = index;
                break;
        }

        _focus = index;
        UpdateSelection();
    }

    /// <summary>Moves the keyboard selection by <paramref name="delta"/> cards (a row is the column count).</summary>
    public int Move(int delta, bool extend)
    {
        if (Items.Count == 0)
            return -1;
        var index = _focus < 0 ? 0 : Math.Clamp(_focus + delta, 0, Items.Count - 1);
        Select(Items[index], extend ? SelectionGesture.Extend : SelectionGesture.Replace);
        return index;
    }

    /// <summary>Shows one game, clearing whatever filters would hide it.</summary>
    public void Reveal(GameId game)
    {
        if (_workspace.View.Find(game) is not { } entry)
            return;
        var scope = entry.Game.IsExcluded ? LibraryScope.Purgatory : LibraryScope.Library;
        if (Scope != scope)
            Scope = scope;
        if (StateFilter is not null)
            FilterBy(StateFilters[0]);
        if (MissingDlcFilter.IsSelected)
            ToggleMissingDlc(MissingDlcFilter);
        if (Search.Length > 0)
            Search = string.Empty;
        _selected.Clear();
        _selected.Add(game);
        _focus = _anchor = IndexOf(game);
        UpdateSelection();
        OnPropertyChanged(nameof(FocusIndex));
    }

    private void Refresh()
    {
        var view = _workspace.View;
        var now = _workspace.Now;
        var query = new LibraryQuery(Scope, StateFilter, Search, Sort.Sort, _shuffle, MissingDlcFilter.IsSelected);
        GameId? focused = _focus >= 0 && _focus < Items.Count ? Items[_focus].Id : null;

        var live = new HashSet<GameId>();
        var items = new List<GameCardViewModel>();
        foreach (var entry in query.Apply(view))
        {
            var cover = _workspace.Services.Artwork.PathFor(entry);
            if (_cards.TryGetValue(entry.Id, out var card))
                card.Update(entry, cover, now);
            else
                _cards[entry.Id] = card = new GameCardViewModel(entry, cover, now);
            items.Add(card);
            live.Add(entry.Id);
        }

        foreach (var gone in _cards.Keys.Where(id => view.Find(id) is null).ToList())
            _cards.Remove(gone);
        _selected.IntersectWith(live);

        var inScope = query.InScope(view).ToList();
        StateFilters[0].Count = inScope.Count;
        foreach (var chip in StateFilters.Skip(1))
            chip.Count = inScope.Count(entry => entry.Game.State == chip.State);
        MissingDlcFilter.Count = inScope.Count(entry => entry.HasMissingDlc);
        PurgatoryCount = view.Purgatory.Count();
        Readiness = DescribeReadiness(view);

        // The same cards in the same order keep the same list: a new one makes the grid let go of every card on
        // screen and take it back, which is a visible hitch after a change that moved nothing.
        if (!items.SequenceEqual(Items))
            Items = items;
        Summary = items.Count == inScope.Count
            ? Presentation.Count(items.Count, "game")
            : $"{items.Count:N0} of {Presentation.Count(inScope.Count, "game")}";
        EmptyMessage = inScope.Count == 0
            ? Scope == LibraryScope.Purgatory
                ? "Purgatory is empty. Games you set aside, such as free weekends or tools, wait here without cluttering your library."
                : "Your library is empty. Connect Steam or add games in Connections to begin."
            : "No games match. Try a different search or filter.";

        _focus = focused is { } id && _selected.Contains(id) ? IndexOf(id) : _selected.Count > 0 ? IndexOf(_selected.First()) : -1;
        _anchor = _focus;
        UpdateSelection();
    }

    private int IndexOf(GameId game)
    {
        for (var index = 0; index < Items.Count; index++)
            if (Items[index].Id == game)
                return index;
        return -1;
    }

    private void UpdateSelection()
    {
        foreach (var card in Items)
            card.IsSelected = _selected.Contains(card.Id);

        if (_selected.Count == 1 && _workspace.View.Find(_selected.First()) is { } entry)
        {
            Bulk = null;
            Detail = new GameDetailViewModel(_workspace, entry, Reveal);
        }
        else if (_selected.Count > 1)
        {
            Detail = null;
            Bulk = new BulkActionsViewModel(_workspace, [.. _selected], InPurgatory, ClearSelection);
        }
        else
        {
            Detail = null;
            Bulk = null;
        }
    }
}
