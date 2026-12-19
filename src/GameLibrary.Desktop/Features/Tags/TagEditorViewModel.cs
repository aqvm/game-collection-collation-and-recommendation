using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Application.Tags;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Tags;

/// <summary>An owned game that carries the tag, as a reminder of what the tag looks like in practice.</summary>
internal sealed record TagExample(GameId Id, string Title, string? CoverPath, uint? Accent, IRelayCommand Open);

/// <summary>One line of the preview: a game, and where it would go.</summary>
internal sealed record TagMoveLine(string Title, string Change, bool ChangesSide);

/// <summary>One of the five things a tag can mean on a scale.</summary>
internal sealed partial class TagChoiceViewModel(string name, string label, TagLean lean, Action<TagLean> choose) : ObservableObject
{
    public string Name { get; } = name;

    /// <summary>The whole choice in words, for tooltips and screen readers.</summary>
    public string Label { get; } = label;

    public TagLean Lean { get; } = lean;

    [ObservableProperty]
    public partial bool IsChosen { get; set; }

    [RelayCommand]
    private void Choose() => choose(Lean);
}

/// <summary>What the tag means on one scale: the five choices, and whose meaning is showing.</summary>
internal sealed partial class TagScaleViewModel : ObservableObject
{
    private readonly string _tag;
    private readonly TagScale _saved;
    private readonly Action _changed;

    public TagScaleViewModel(string tag, TagScale saved, Action changed)
    {
        (_tag, _saved, _changed) = (tag, saved, changed);
        (_, Low, High) = ScaleViewModel.Poles(saved.Trait);
        var (low, high) = (Low.ToLowerInvariant(), High.ToLowerInvariant());
        Choices =
        [
            new("Strongly", $"{tag}: strongly {low}", TagLean.StronglyLow, Choose),
            new("Leans", $"{tag}: leans toward {low}", TagLean.LeansLow, Choose),
            new("Says nothing", $"{tag}: says nothing about {low} or {high}", TagLean.Nothing, Choose),
            new("Leans", $"{tag}: leans toward {high}", TagLean.LeansHigh, Choose),
            new("Strongly", $"{tag}: strongly {high}", TagLean.StronglyHigh, Choose),
        ];
        Draft = saved.Lean;
        Show();
    }

    public Trait Trait => _saved.Trait;

    public string Low { get; }

    public string High { get; }

    public IReadOnlyList<TagChoiceViewModel> Choices { get; }

    /// <summary>What is chosen on screen, which may not be saved yet.</summary>
    public TagLean Draft { get; private set; }

    public bool IsChanged => Draft != _saved.Lean;

    /// <summary>What saving would store: null when the choice agrees with the app.</summary>
    public PersonalMeaning? Change => TagMeaningService.Choose(_tag, Trait, Draft);

    [ObservableProperty]
    public partial string Origin { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsYours { get; private set; }

    public void Choose(TagLean lean)
    {
        var changed = Draft != lean;
        Draft = lean;
        Show();
        if (changed)
            _changed();
    }

    public void Cancel() => Choose(_saved.Lean);

    private void Show()
    {
        foreach (var choice in Choices)
            choice.IsChosen = choice.Lean == Draft;
        IsYours = IsChanged || _saved.IsPersonal;
        Origin = (IsChanged, _saved.IsPersonal) switch
        {
            (true, _) => "Not saved yet",
            (_, true) => "Your meaning",
            _ => "The app's meaning",
        };
    }
}

/// <summary>
/// One tag, open for changing. Nothing is saved while choosing: the preview says which games would move, and
/// only then can the change be saved, as one step that can be undone.
/// </summary>
internal sealed partial class TagEditorViewModel : ObservableObject
{
    private const int MovesShown = 6;
    private readonly Workspace _workspace;
    private readonly Action<TagRetune>? _retuned;

    public TagEditorViewModel(Workspace workspace, TagSummary tag, Action<TagRetune>? retuned = null)
    {
        _workspace = workspace;
        _retuned = retuned;
        Name = tag.Name;
        IsPersonal = tag.IsPersonal;
        Carried = $"On {Presentation.Count(tag.Games, "game")} you own{(tag.Games > tag.Examples.Count ? ", such as these" : string.Empty)}";
        Examples = [.. tag.Examples.Select(id => Example(workspace.View[id]))];
        Scales = [.. tag.Scales.Select(scale => new TagScaleViewModel(tag.Name, scale, UpdatePreview))];
        UpdatePreview();
    }

    public string Name { get; }

    public string Carried { get; }

    /// <summary>True when the person has saved a meaning of their own for this tag.</summary>
    public bool IsPersonal { get; }

    public IReadOnlyList<TagExample> Examples { get; }

    public IReadOnlyList<TagScaleViewModel> Scales { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveCommand), nameof(CancelCommand))]
    public partial bool IsChanged { get; private set; }

    [ObservableProperty]
    public partial string Preview { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<TagMoveLine> Moves { get; private set; } = [];

    /// <summary>Puts choices made before the library refreshed back on screen, so background work never discards them.</summary>
    public void Restore(TagEditorViewModel earlier)
    {
        foreach (var scale in earlier.Scales.Where(scale => scale.IsChanged))
            Suggest(scale.Trait, scale.Draft);
    }

    /// <summary>Chooses a meaning on screen, without saving it.</summary>
    public void Suggest(Trait trait, TagLean lean) => Scales.Single(scale => scale.Trait == trait).Choose(lean);

    [RelayCommand(CanExecute = nameof(IsChanged))]
    private Task Save() => SetAsync(Changes(), toAppsMeaning: false);

    [RelayCommand(CanExecute = nameof(IsChanged))]
    private void Cancel()
    {
        foreach (var scale in Scales)
            scale.Cancel();
    }

    [RelayCommand]
    private Task Reset()
    {
        Cancel();
        return SetAsync(Scales.ToDictionary(scale => scale.Trait, _ => (PersonalMeaning?)null), toAppsMeaning: true);
    }

    private Dictionary<Trait, PersonalMeaning?> Changes() => Scales.Where(scale => scale.IsChanged).ToDictionary(scale => scale.Trait, scale => scale.Change);

    /// <summary>Saves for every game at once, then shows the games that moved, worked out from the library as it was.</summary>
    private async Task SetAsync(Dictionary<Trait, PersonalMeaning?> changes, bool toAppsMeaning)
    {
        var view = _workspace.View;
        var preview = TagMeaningService.Preview(view, Name, changes);
        if (await _workspace.TryRunAsync(token => _workspace.Services.Tags.SetAsync(Name, changes, token)))
            _retuned?.Invoke(Retune(view, preview, toAppsMeaning));
    }

    private TagRetune Retune(LibraryView view, TagPreview preview, bool toAppsMeaning) => new(
        Name,
        toAppsMeaning,
        preview.Games,
        preview.ChangingSides,
        [.. preview.Moves.Select(move =>
        {
            var (_, low, high) = ScaleViewModel.Poles(move.Trait);
            var entry = view.Find(move.Game);
            return new RetuneMove(move.Title, move.Trait, low, high, move.From, move.To,
                entry is null ? null : _workspace.Services.Artwork.PathFor(entry), entry?.Artwork?.AccentArgb);
        })]);

    private void UpdatePreview()
    {
        IsChanged = Scales.Any(scale => scale.IsChanged);
        if (!IsChanged)
        {
            (Preview, Moves) = ("Choose something else to see which games would move before you save.", []);
            return;
        }

        var preview = TagMeaningService.Preview(_workspace.View, Name, Changes());
        Preview = Describe(preview);
        Moves = [.. preview.Moves.DistinctBy(move => move.Game).Take(MovesShown).Select(move => new TagMoveLine(move.Title, Describe(move), move.ChangesSide))];
    }

    private static string Describe(TagPreview preview)
    {
        var text = (preview.Games, preview.ChangingSides) switch
        {
            (0, _) => "No games would move.",
            (var games, 0) => $"{Presentation.Count(games, "game")} would move, without changing sides.",
            (1, 1) => "1 game would move, and change sides.",
            var (games, sides) when games == sides => $"{Presentation.Count(games, "game")} would move, and all would change sides.",
            var (games, sides) => $"{Presentation.Count(games, "game")} would move, and {sides:N0} would change sides.",
        };
        return preview.HeldByCorrection switch
        {
            0 => text,
            1 => $"{text} 1 stays where you put it yourself.",
            var held => $"{text} {held:N0} stay where you put them yourself.",
        };
    }

    private static string Describe(TagMove move)
    {
        var (_, low, high) = ScaleViewModel.Poles(move.Trait);
        string Side(double value) => Math.Sign(value - 0.5) switch
        {
            < 0 => low.ToLowerInvariant(),
            > 0 => high.ToLowerInvariant(),
            _ => "undecided",
        };
        if (move.ChangesSide)
            return $"{Side(move.From)} → {Side(move.To)}";
        var amount = Math.Abs(move.To - move.From) < 0.1 ? "a little more" : "more";
        return $"{amount} {Side(move.To > move.From ? 1 : 0)}";
    }

    private TagExample Example(LibraryEntry entry) => new(
        entry.Id,
        entry.Title,
        _workspace.Services.Artwork.PathFor(entry),
        entry.Artwork?.AccentArgb,
        new RelayCommand(() => _workspace.Navigate(Destination.Library, entry.Id)));
}
