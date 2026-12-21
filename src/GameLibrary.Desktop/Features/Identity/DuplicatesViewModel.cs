using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Identity;

/// <summary>One side of a possible duplicate.</summary>
internal sealed record CandidateSide(GameId Id, string Title, string Platforms, string Facts, string StateName, LifecycleState State, string? CoverPath, uint? Accent);

/// <summary>Two games that may be the same, and the decisions available for them.</summary>
internal sealed partial class CandidateViewModel
{
    private readonly Workspace _workspace;
    private readonly Func<CandidateViewModel, GameId?, Func<Task>, Task> _decide;

    public CandidateViewModel(Workspace workspace, IdentityCandidate candidate, Func<CandidateViewModel, GameId?, Func<Task>, Task>? decide = null)
    {
        _workspace = workspace;
        _decide = decide ?? ((_, _, save) => save());
        First = Side(workspace, workspace.View[candidate.First]);
        Second = Side(workspace, workspace.View[candidate.Second]);
        Confidence = candidate.Match.Confidence;
        ConfidenceLabel = candidate.Match.Confidence switch
        {
            MatchConfidence.High => "Very likely the same",
            MatchConfidence.Medium => "Probably the same",
            _ => "Possibly the same",
        };
        Reason = candidate.Match.Reason;
    }

    public CandidateSide First { get; }

    public CandidateSide Second { get; }

    public MatchConfidence Confidence { get; }

    public string ConfidenceLabel { get; }

    public string Reason { get; }

    /// <summary>Whether this would show exactly what another card shows, so the card can stay as it is.</summary>
    public bool Matches(CandidateViewModel other)
        => Drawn(First) == Drawn(other.First) && Drawn(Second) == Drawn(other.Second) && Confidence == other.Confidence && Reason == other.Reason;

    // A cover's colour is worked out the first time it is drawn and then recorded, so the card already shows it.
    private static CandidateSide Drawn(CandidateSide side) => side with { Accent = null };

    /// <summary>With identical titles there is nothing to choose between: one merge serves.</summary>
    public bool SameTitle => string.Equals(First.Title, Second.Title, StringComparison.OrdinalIgnoreCase);

    public string MergeIntoFirstLabel => SameTitle ? "Merge into one game" : $"Keep “{First.Title}”";

    public string MergeIntoSecondLabel => $"Keep “{Second.Title}”";

    private static CandidateSide Side(Workspace workspace, LibraryEntry entry) => new(
        entry.Id,
        entry.Title,
        Presentation.Platforms(entry),
        Presentation.PlayFacts(entry.PlaytimeMinutes, entry.LastPlayedAt, workspace.Now),
        Presentation.Name(entry.Game.State),
        entry.Game.State,
        workspace.Services.Artwork.PathFor(entry),
        entry.Artwork?.AccentArgb);

    /// <summary>Merges the second game into the first, which keeps its title.</summary>
    [RelayCommand]
    private Task MergeIntoFirst() => _decide(this, Second.Id, () => _workspace.MergeAsync(Second.Id, First.Id));

    [RelayCommand]
    private Task MergeIntoSecond() => _decide(this, First.Id, () => _workspace.MergeAsync(First.Id, Second.Id));

    [RelayCommand]
    private Task KeepSeparate() => _decide(this, null, () => _workspace.RunAsync(token => _workspace.Services.Identity.KeepSeparateAsync(First.Id, Second.Id, token)));

    /// <summary>Different games that belong together, such as an original and its remaster.</summary>
    [RelayCommand]
    private async Task Relate()
    {
        var choices = new[]
        {
            new RelationshipChoice(RelationshipKind.Supersedes, true, $"“{First.Title}” supersedes “{Second.Title}”"),
            new RelationshipChoice(RelationshipKind.Supersedes, false, $"“{Second.Title}” supersedes “{First.Title}”"),
            new RelationshipChoice(RelationshipKind.RemasterOf, true, $"“{First.Title}” is a remaster of “{Second.Title}”"),
            new RelationshipChoice(RelationshipKind.RemasterOf, false, $"“{Second.Title}” is a remaster of “{First.Title}”"),
            new RelationshipChoice(RelationshipKind.EditionOf, true, $"“{First.Title}” is an edition of “{Second.Title}”"),
            new RelationshipChoice(RelationshipKind.EditionOf, false, $"“{Second.Title}” is an edition of “{First.Title}”"),
        };
        var picked = await _workspace.Dialogs.ShowAsync(new PickGameDialogViewModel(
            "How are these related?",
            "Both games stay in your library, and the pair is no longer suggested as a duplicate.",
            "Relate",
            [new GameChoice(Second.Id, Second.Title, Second.Platforms)],
            choices));
        if (picked?.Relationship is not { } relationship)
            return;
        var (from, to) = relationship.CurrentIsFrom ? (First.Id, Second.Id) : (Second.Id, First.Id);
        await _decide(this, null, () => _workspace.RunAsync(token => _workspace.Services.Curation.RelateAsync(from, to, relationship.Kind, token)));
    }
}

/// <summary>A past identity decision, which can be undone.</summary>
internal sealed partial class DecisionViewModel(Workspace workspace, IdentityDecision decision, string description)
{
    private IdentityDecision Record { get; } = decision;

    public string Description { get; } = description;

    public string Kind { get; } = decision.Kind switch
    {
        IdentityDecisionKind.Merge => "Merged",
        IdentityDecisionKind.Split => "Split",
        _ => "Kept separate",
    };

    public string When { get; } = Presentation.Ago(decision.DecidedAt, workspace.Now);

    public bool IsReverted => Record.IsReverted;

    public bool CanUndo => !Record.IsReverted;

    public string Status => Record.RevertedAt is { } reverted ? $"Undone {Presentation.Ago(reverted, workspace.Now)}" : string.Empty;

    [RelayCommand]
    private async Task Undo() => await workspace.TryAsync(() => Task.Run(() => workspace.Services.Identity.RevertAsync(Record.Id)), "Decision undone.");

    /// <summary>Whether this would show exactly what another row shows, so the row can stay as it is.</summary>
    public bool Matches(DecisionViewModel other) => Record == other.Record && Description == other.Description && When == other.When;
}

/// <summary>
/// Possible duplicates across platforms and editions, strongest first. Nothing is merged without the
/// person's say, and every decision stays reversible from the history below.
/// </summary>
internal sealed partial class DuplicatesViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    // Pairs whose decision is still being saved, with the game a merge is folding away. Their cards are already gone.
    private readonly List<(GameId First, GameId Second, GameId? Gone)> _saving = [];
    private bool _deciding;
    private int _waiting;

    public DuplicatesViewModel(Workspace workspace)
    {
        _workspace = workspace;
        workspace.ViewChanged += _ => Refresh();
        Refresh();
    }

    // Changed in place: rebuilding every card stalls the interface just as a decision's effect is playing.
    public ObservableCollection<CandidateViewModel> Candidates { get; } = [];

    public ObservableCollection<DecisionViewModel> History { get; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    public bool IsEmpty => Candidates.Count == 0;

    public bool HasHistory => History.Count > 0;

    private async Task DecideAsync(CandidateViewModel candidate, GameId? gone, Func<Task> save)
    {
        var pair = (candidate.First.Id, candidate.Second.Id, gone);
        _deciding = true;
        _saving.Add(pair);
        ShowCandidates();
        try
        {
            await save();
        }
        finally
        {
            // A decision that could not be saved brings its card back.
            _saving.Remove(pair);
            ShowCandidates();
        }
    }

    private void ShowCandidates()
    {
        var view = _workspace.View;
        Sync(Candidates, [.. view.IdentityCandidates
            .Where(candidate => !_saving.Any(saving => (saving.First, saving.Second) == (candidate.First, candidate.Second)
                || saving.Gone == candidate.First || saving.Gone == candidate.Second))
            .OrderByDescending(candidate => candidate.Match.Confidence)
            .ThenBy(candidate => view[candidate.First].Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(candidate => new CandidateViewModel(_workspace, candidate, DecideAsync))],
            (old, now) => old.Matches(now));
        Summary = Candidates.Count == 0
            ? "No possible duplicates"
            : $"{Presentation.Count(Candidates.Count, "possible duplicate")} to review";
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void Refresh()
    {
        var view = _workspace.View;
        var had = _waiting;
        _waiting = view.IdentityCandidates.Count;
        ShowCandidates();
        if (_deciding && had != _waiting)
        {
            _deciding = false;
            // The person just decided the last one: the queue is clear. It waits for a merge's own moment to finish.
            if (had > 0 && _waiting == 0)
                Avalonia.Threading.DispatcherTimer.RunOnce(
                    () => _workspace.Mark(new Moment(MomentKind.AllClear, "All clear: no duplicates left", Design.Palette.Positive)),
                    TimeSpan.FromSeconds(!Design.Motion.IsEnabled ? 0.2 : Design.Motion.Deranged ? 2.2 : 1.2));
        }

        Sync(History, [.. view.Decisions
            .OrderByDescending(decision => decision.DecidedAt)
            .Take(50)
            .Select(decision => new DecisionViewModel(_workspace, decision, Describe(view, decision)))],
            (old, now) => old.Matches(now));
        OnPropertyChanged(nameof(HasHistory));
    }

    /// <summary>Makes a list read as wanted while leaving alone every item that already does.</summary>
    private static void Sync<T>(ObservableCollection<T> shown, List<T> wanted, Func<T, T, bool> same)
    {
        for (var index = shown.Count - 1; index >= 0; index--)
            if (!wanted.Any(item => same(shown[index], item)))
                shown.RemoveAt(index);
        for (var index = 0; index < wanted.Count; index++)
        {
            var found = index;
            while (found < shown.Count && !same(shown[found], wanted[index])) found++;
            if (found == shown.Count) shown.Insert(index, wanted[index]);
            else if (found != index) shown.Move(found, index);
        }

        while (shown.Count > wanted.Count) shown.RemoveAt(shown.Count - 1);
    }

    private static string Describe(LibraryView view, IdentityDecision decision)
    {
        if (decision.Reason.Length > 0 && decision.Kind != IdentityDecisionKind.KeepSeparate)
            return decision.Reason.TrimEnd('.');
        string Title(GameId id) => view.Find(id)?.Title is { } title ? $"“{title}”" : "a game";
        return decision.Kind switch
        {
            IdentityDecisionKind.Merge => $"Merged {Title(decision.Source)} into {Title(decision.Target)}",
            IdentityDecisionKind.Split => $"Split {Title(decision.Target)} out of {Title(decision.Source)}",
            _ => $"{Title(decision.Source)} and {Title(decision.Target)} kept separate",
        };
    }
}
