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
    private readonly Action _deciding;

    public CandidateViewModel(Workspace workspace, IdentityCandidate candidate, Action? deciding = null)
    {
        _workspace = workspace;
        _deciding = deciding ?? (() => { });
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
    private Task MergeIntoFirst() => Decide(token => _workspace.Services.Identity.MergeAsync(Second.Id, First.Id, token));

    private Task Decide(Func<CancellationToken, Task<GameLibrary.Application.Curation.Change>> decision)
    {
        _deciding();
        return _workspace.RunAsync(decision);
    }

    [RelayCommand]
    private Task MergeIntoSecond() => Decide(token => _workspace.Services.Identity.MergeAsync(First.Id, Second.Id, token));

    [RelayCommand]
    private Task KeepSeparate() => Decide(token => _workspace.Services.Identity.KeepSeparateAsync(First.Id, Second.Id, token));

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
        await Decide(token => _workspace.Services.Curation.RelateAsync(from, to, relationship.Kind, token));
    }
}

/// <summary>A past identity decision, which can be undone.</summary>
internal sealed partial class DecisionViewModel(Workspace workspace, IdentityDecision decision, string description)
{
    public string Description { get; } = description;

    public string Kind { get; } = decision.Kind switch
    {
        IdentityDecisionKind.Merge => "Merged",
        IdentityDecisionKind.Split => "Split",
        _ => "Kept separate",
    };

    public string When { get; } = Presentation.Ago(decision.DecidedAt, workspace.Now);

    public bool IsReverted => decision.IsReverted;

    public bool CanUndo => !decision.IsReverted;

    public string Status => decision.RevertedAt is { } reverted ? $"Undone {Presentation.Ago(reverted, workspace.Now)}" : string.Empty;

    [RelayCommand]
    private async Task Undo() => await workspace.TryAsync(() => Task.Run(() => workspace.Services.Identity.RevertAsync(decision.Id)), "Decision undone.");
}

/// <summary>
/// Possible duplicates across platforms and editions, strongest first. Nothing is merged without the
/// person's say, and every decision stays reversible from the history below.
/// </summary>
internal sealed partial class DuplicatesViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private bool _deciding;

    public DuplicatesViewModel(Workspace workspace)
    {
        _workspace = workspace;
        workspace.ViewChanged += _ => Refresh();
        Refresh();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<CandidateViewModel> Candidates { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHistory))]
    public partial IReadOnlyList<DecisionViewModel> History { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    public bool IsEmpty => Candidates.Count == 0;

    public bool HasHistory => History.Count > 0;

    private void Refresh()
    {
        var view = _workspace.View;
        var had = Candidates.Count;
        Candidates = [.. view.IdentityCandidates
            .OrderByDescending(candidate => candidate.Match.Confidence)
            .ThenBy(candidate => view[candidate.First].Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(candidate => new CandidateViewModel(_workspace, candidate, () => _deciding = true))];
        if (_deciding && had != Candidates.Count)
        {
            _deciding = false;
            // The person just decided the last one: the queue is clear. It waits for a merge's own moment to finish.
            if (had > 0 && Candidates.Count == 0)
                Avalonia.Threading.DispatcherTimer.RunOnce(
                    () => _workspace.Mark(new Moment(MomentKind.AllClear, "All clear: no duplicates left", Design.Palette.Positive)),
                    TimeSpan.FromSeconds(!Design.Motion.IsEnabled ? 0.2 : Design.Motion.Deranged ? 2.2 : 1.2));
        }
        History = [.. view.Decisions
            .OrderByDescending(decision => decision.DecidedAt)
            .Take(50)
            .Select(decision => new DecisionViewModel(_workspace, decision, Describe(view, decision)))];
        Summary = Candidates.Count == 0
            ? "No possible duplicates"
            : $"{Presentation.Count(Candidates.Count, "possible duplicate")} to review";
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
