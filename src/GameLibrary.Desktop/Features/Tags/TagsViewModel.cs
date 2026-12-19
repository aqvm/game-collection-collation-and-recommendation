using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Tags;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;

namespace GameLibrary.Desktop.Features.Tags;

/// <summary>Which tags the list shows.</summary>
internal enum TagFilter { InUse, Silent, Yours }

internal sealed partial class TagFilterViewModel(TagFilter filter, string meaning, Action<TagFilter> choose) : ObservableObject
{
    public TagFilter Filter { get; } = filter;

    public string Meaning { get; } = meaning;

    [ObservableProperty]
    public partial string Label { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    [RelayCommand]
    private void Choose() => choose(Filter);
}

/// <summary>One tag in the list, with what it means in a few words.</summary>
internal sealed record TagRow(string Name, string Meaning, string Games, bool IsPersonal);

/// <summary>An offer to change a tag that corrections to single games keep contradicting.</summary>
internal sealed record TagSuggestionRow(string Text, IRelayCommand Open);

/// <summary>
/// What tags mean: every tag in the library, the most influential first, each open to the person's own meaning.
/// The page works out its list only while it is being looked at.
/// </summary>
internal sealed partial class TagsViewModel : ObservableObject
{
    private const int SuggestionsShown = 2;
    private const string SaysNothing = "Says nothing";
    private readonly Workspace _workspace;
    private IReadOnlyList<TagSummary> _tags = [];
    private TagFilter _filter = TagFilter.InUse;
    private Destination? _cameFrom;
    private bool _refreshing;

    public TagsViewModel(Workspace workspace)
    {
        _workspace = workspace;
        Filters =
        [
            new(TagFilter.InUse, "Tags that place your games on a scale, the most influential first", ChooseFilter),
            new(TagFilter.Silent, "Tags that place your games on no scale yet, the most common first", ChooseFilter),
            new(TagFilter.Yours, "Tags you have given a meaning of your own", ChooseFilter),
        ];
        workspace.ViewChanged += _ =>
        {
            if (IsShown)
                Refresh();
        };
    }

    /// <summary>Raised when a meaning was just saved, with the games it moved.</summary>
    public event Action<TagRetune>? Retuned;

    /// <summary>Raised when the person goes to another page.</summary>
    public event Action? Left;

    /// <summary>Set by the shell: whether this is the page on screen.</summary>
    public bool IsShown
    {
        get;
        set
        {
            var leaving = field && !value;
            field = value;
            if (leaving) Left?.Invoke();
        }
    }

    public IReadOnlyList<TagFilterViewModel> Filters { get; }

    /// <summary>Searching looks through every tag, whichever filter is chosen.</summary>
    [ObservableProperty]
    public partial string Search { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<TagRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial TagRow? Selected { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasEditor))]
    public partial TagEditorViewModel? Editor { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSuggestions))]
    public partial IReadOnlyList<TagSuggestionRow> Suggestions { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBack))]
    public partial string? BackLabel { get; private set; }

    public bool HasBack => BackLabel is not null;

    public bool HasEditor => Editor is not null;

    public bool HasSuggestions => Suggestions.Count > 0;

    public bool IsEmpty => Rows.Count == 0;

    /// <summary>The page was chosen from the sidebar, so there is nowhere in particular to go back to.</summary>
    public void Enter()
    {
        (_cameFrom, BackLabel) = (null, null);
        Refresh();
    }

    /// <summary>Opens one tag, as when a reason names it, remembering where the person came from.</summary>
    public void Open(string tag, Destination? cameFrom)
    {
        _cameFrom = cameFrom;
        BackLabel = cameFrom is { } page ? $"Back to {page}" : null;
        Refresh();
        if (_tags.FirstOrDefault(item => Same(item.Name, tag)) is not { } found)
            return;
        _filter = !found.SaysNothing ? TagFilter.InUse : found.IsPersonal ? TagFilter.Yours : TagFilter.Silent;
        Search = string.Empty;
        ShowRows();
        Edit(found);
    }

    partial void OnSearchChanged(string value) => ShowRows();

    partial void OnSelectedChanged(TagRow? value)
    {
        // The list clears its selection while its rows are replaced; that is not the person choosing nothing.
        if (_refreshing || value is null || (Editor is { } open && Same(open.Name, value.Name)))
            return;
        Edit(_tags.Single(tag => tag.Name == value.Name));
    }

    [RelayCommand]
    private void Back()
    {
        if (_cameFrom is { } page)
            _workspace.Navigate(page);
    }

    private void Refresh()
    {
        _tags = TagMeaningService.Overview(_workspace.View);
        Suggestions = [.. TagMeaningService.Suggestions(_workspace.View).Take(SuggestionsShown).Select(Row)];
        var inUse = _tags.Count(tag => !tag.SaysNothing);
        Summary = _tags.Count == 0
            ? "Tags arrive when your games are researched."
            : $"{Presentation.Count(inUse, "tag")} decide where your games sit on the scales. Change any you see differently.";
        Count(TagFilter.InUse, "In use", inUse);
        Count(TagFilter.Silent, "Say nothing", _tags.Count - inUse);
        Count(TagFilter.Yours, "Yours", _tags.Count(tag => tag.IsPersonal));

        if (Editor is { } open)
            Editor = _tags.FirstOrDefault(tag => Same(tag.Name, open.Name)) is { } current ? Reopen(current, open) : null;
        ShowRows();
        if (Editor is null && Rows.Count > 0)
            Edit(_tags.Single(tag => tag.Name == Rows[0].Name));
    }

    private TagEditorViewModel Reopen(TagSummary tag, TagEditorViewModel earlier)
    {
        var editor = new TagEditorViewModel(_workspace, tag, OnRetuned);
        editor.Restore(earlier);
        return editor;
    }

    private void Count(TagFilter filter, string name, int count) => Filters.Single(item => item.Filter == filter).Label = $"{name} · {count:N0}";

    private void ChooseFilter(TagFilter filter)
    {
        _filter = filter;
        if (Search.Length > 0)
            Search = string.Empty;
        else
            ShowRows();
    }

    private void ShowRows()
    {
        var words = Search.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var searching = words.Length > 0;
        foreach (var filter in Filters)
            filter.IsChosen = !searching && filter.Filter == _filter;
        var shown = _tags.Where(tag => searching
            ? words.All(word => tag.Name.Contains(word, StringComparison.CurrentCultureIgnoreCase))
            : _filter switch
            {
                TagFilter.Silent => tag.SaysNothing,
                TagFilter.Yours => tag.IsPersonal,
                _ => !tag.SaysNothing,
            });

        EmptyMessage = searching
            ? "No tag matches that search."
            : _filter switch
            {
                TagFilter.Yours => "You have not changed any tag yet. Open one and choose what it means to you.",
                TagFilter.Silent when _tags.Count > 0 => "Every tag in your library says something.",
                _ => "No tags yet. They arrive when your games are researched, which starts on its own.",
            };
        _refreshing = true;
        Rows = [.. shown.Select(tag => new TagRow(tag.Name, Describe(tag), Presentation.Count(tag.Games, "game"), tag.IsPersonal))];
        Selected = Find(Editor?.Name);
        _refreshing = false;
    }

    private void Edit(TagSummary tag)
    {
        Editor = new TagEditorViewModel(_workspace, tag, OnRetuned);
        _refreshing = true;
        Selected = Find(tag.Name);
        _refreshing = false;
    }

    private void OnRetuned(TagRetune retune) => Retuned?.Invoke(retune);

    private TagRow? Find(string? name) => name is null ? null : Rows.FirstOrDefault(row => Same(row.Name, name));

    private TagSuggestionRow Row(TagSuggestion suggestion)
    {
        var (_, low, high) = ScaleViewModel.Poles(suggestion.Trait);
        (low, high) = (low.ToLowerInvariant(), high.ToLowerInvariant());
        var meaning = suggestion.Lean switch
        {
            TagLean.StronglyLow => $"mean strongly {low}",
            TagLean.LeansLow => $"lean toward {low}",
            TagLean.LeansHigh => $"lean toward {high}",
            TagLean.StronglyHigh => $"mean strongly {high}",
            _ => $"say nothing about {low} or {high}",
        };
        return new TagSuggestionRow(
            $"You moved {suggestion.Corrections:N0} games tagged {suggestion.Tag} the other way from what the tag says. Should it {meaning} instead?",
            new RelayCommand(() =>
            {
                Open(suggestion.Tag, _cameFrom);
                Editor?.Suggest(suggestion.Trait, suggestion.Lean);
            }));
    }

    /// <summary>What a tag means in a few words, such as "Vibing · Short sessions · Intense".</summary>
    private static string Describe(TagSummary tag) => tag.SaysNothing
        ? SaysNothing
        : string.Join(" · ", tag.Scales.Where(scale => scale.Pull is not null).Select(scale =>
        {
            var (_, low, high) = ScaleViewModel.Poles(scale.Trait);
            return scale.Pull < 0.5 ? low : high;
        }));

    private static bool Same(string first, string second) => string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
}
