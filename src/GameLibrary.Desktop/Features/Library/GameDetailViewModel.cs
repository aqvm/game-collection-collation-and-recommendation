using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>A lifecycle state offered as a choice for the selected game or games.</summary>
internal sealed record LifecycleOption(LifecycleState State, string Name, string Meaning, bool IsCurrent, IAsyncRelayCommand Choose);

/// <summary>One line of a backlog score's explanation.</summary>
internal sealed record ScoreLine(string Reason, string Points, bool IsPositive);

/// <summary>One copy of the game on one platform.</summary>
internal sealed record CopyViewModel(
    CopyKey Key,
    string Platform,
    string Origin,
    string Facts,
    string? Achievements,
    double AchievementPercent,
    bool HasAchievements,
    bool IsPreferred,
    string? PreferredReason,
    string? Missing,
    string? Note,
    bool CanSplit,
    IAsyncRelayCommand EditNote,
    IAsyncRelayCommand Split)
{
    public bool IsMissing => Missing is not null;

    public bool HasNote => !string.IsNullOrWhiteSpace(Note);
}

internal sealed record RelatedGameViewModel(string Description, IRelayCommand Open, IAsyncRelayCommand Remove);

/// <summary>
/// Everything about one game and every decision a person can make about it. Rebuilt from the library view
/// after each change, so it can never show stale facts.
/// </summary>
internal sealed partial class GameDetailViewModel
{
    private readonly Workspace _workspace;
    private readonly LibraryEntry _entry;

    public GameDetailViewModel(Workspace workspace, LibraryEntry entry, Action<GameId> open)
    {
        (_workspace, _entry) = (workspace, entry);
        var now = workspace.Now;
        var game = entry.Game;

        Id = entry.Id;
        Title = entry.Title;
        CoverPath = workspace.Services.Artwork.PathFor(entry);
        Accent = entry.Artwork?.AccentArgb;
        State = game.State;
        StateName = Presentation.Name(game.State);
        StateSource = Presentation.Source(game.Lifecycle, now);
        Facts = string.Join("  ·  ", new[]
        {
            Presentation.PlayFacts(entry.PlaytimeMinutes, entry.LastPlayedAt, now),
            entry.BestAchievements is { } best ? Presentation.Achievements(best) : null,
        }.Where(fact => fact is not null));
        Added = $"In your library since {game.AddedAt.ToLocalTime():d MMMM yyyy}";

        Lifecycle = [.. Presentation.States.Select(state => new LifecycleOption(state, Presentation.Name(state), Presentation.Meaning(state), state == game.State,
            new AsyncRelayCommand(() => workspace.RunAsync(token => workspace.Services.Curation.SetLifecycleAsync([Id], state, token)))))];

        if (entry.Suggestion is { } suggestion)
        {
            Suggestion = $"Looks {Presentation.Name(suggestion.State).ToLowerInvariant()}";
            SuggestionReason = suggestion.Reason;
        }

        IsExcluded = game.IsExcluded;
        (BacklogStatus, BacklogDetail) = DescribeBacklog(entry, now);
        Score = entry.Placement is { IsPinned: false } placement
            ? [.. placement.Score.Contributions.Where(line => Math.Abs(line.Points) >= 0.05).Select(line => new ScoreLine(line.Reason, Presentation.Points(line.Points), line.Points >= 0))]
            : [];

        var canSplit = entry.Copies.Count > 1;
        Copies = [.. entry.Copies
            .OrderByDescending(copy => entry.Preferred?.Copy.Key == copy.Key)
            .ThenBy(copy => copy.Platform, StringComparer.Ordinal)
            .Select(copy => new CopyViewModel(
                copy.Key,
                copy.Platform,
                copy.IsManual ? "Added by you" : $"From {copy.Platform}",
                Presentation.PlayFacts(copy.PlaytimeMinutes, copy.LastPlayedAt, now),
                copy.Achievements is { Total: > 0 } progress ? Presentation.Achievements(progress) : null,
                (copy.Achievements?.Fraction ?? 0) * 100,
                copy.Achievements is { Total: > 0 },
                entry.Preferred?.Copy.Key == copy.Key && entry.Copies.Count > 1,
                entry.Preferred?.Copy.Key == copy.Key ? entry.Preferred.Reason : null,
                copy.MissingSince is { } missing ? $"{copy.Platform} stopped reporting this copy {Presentation.Ago(missing, now)}" : null,
                copy.Note,
                canSplit,
                new AsyncRelayCommand(() => EditNoteAsync(copy)),
                new AsyncRelayCommand(() => SplitAsync(copy))))];

        Scales = [.. entry.Traits.Select(assessment => new ScaleViewModel(workspace, Id, assessment, entry.Evidence.Count > 0))];
        Sources = ScaleViewModel.Sources(entry.Evidence, now);
        ResearchStatus = DescribeResearch(entry, now);

        Related = [.. entry.Relationships.Select(related => new RelatedGameViewModel(
            related.Description,
            new RelayCommand(() => open(related.Other)),
            new AsyncRelayCommand(() => workspace.RunAsync(token => workspace.Services.Curation.RemoveRelationshipAsync(related.Relationship, token)))))];
    }

    public GameId Id { get; }

    public string Title { get; }

    public string? CoverPath { get; }

    public uint? Accent { get; }

    public LifecycleState State { get; }

    public string StateName { get; }

    public string StateSource { get; }

    public string Facts { get; }

    public string Added { get; }

    public IReadOnlyList<LifecycleOption> Lifecycle { get; }

    public string? Suggestion { get; }

    public string? SuggestionReason { get; }

    public bool HasSuggestion => Suggestion is not null;

    public bool IsExcluded { get; }

    public string BacklogStatus { get; }

    public string BacklogDetail { get; }

    public bool IsPinned => _entry.Backlog.IsPinned && !IsExcluded;

    public bool CanPin => !IsExcluded && !_entry.Backlog.IsRemoved && !_entry.Backlog.IsPinned;

    public bool CanRemoveFromBacklog => !IsExcluded && !_entry.Backlog.IsRemoved;

    public bool CanRestoreToBacklog => !IsExcluded && _entry.Backlog.IsRemoved;

    public IReadOnlyList<ScoreLine> Score { get; }

    public bool HasScore => Score.Count > 0;

    public IReadOnlyList<CopyViewModel> Copies { get; }

    public string CopiesHeading => Copies.Count == 1 ? "Copy" : $"{Copies.Count} copies";

    public IReadOnlyList<ScaleViewModel> Scales { get; }

    public IReadOnlyList<EvidenceSourceViewModel> Sources { get; }

    public bool HasSources => Sources.Count > 0;

    public string ResearchStatus { get; }

    public IReadOnlyList<RelatedGameViewModel> Related { get; }

    public bool HasRelated => Related.Count > 0;

    private static string DescribeResearch(LibraryEntry entry, DateTimeOffset now)
    {
        if (entry.Evidence.Count > 0)
            return "Placed from what these sources say, weighed against what you play most. Correct any scale that feels wrong, or open a tag to change what it means for every game. Research never overwrites either.";
        if (entry.Research.Count == 0)
            return "Not researched yet, so these are neutral guesses. Research runs in the background after each launch.";
        var last = entry.Research.Max(attempt => attempt.AttemptedAt);
        return entry.Research.All(attempt => attempt.Outcome == ResearchOutcome.Failed)
            ? $"Research could not reach its sources {Presentation.Ago(last, now)}, and will try again. Until then these are neutral guesses."
            : $"No source described this game when checked {Presentation.Ago(last, now)}, so these are neutral guesses. Correct any that you know.";
    }

    private static (string Status, string Detail) DescribeBacklog(LibraryEntry entry, DateTimeOffset now)
    {
        if (entry.Game.IsExcluded)
            return ("Not in the backlog", "Games in purgatory stay out of the backlog until you restore them.");
        if (entry.Backlog.RemovedAt is { } removed)
            return ("Removed from the backlog", $"You took it out {Presentation.Ago(removed, now)}. It stays in your library.");
        if (entry.Placement is not { } placement)
            return ("Not in the backlog", string.Empty);
        return placement.IsPinned
            ? ($"Pinned at {Presentation.Ordinal(placement.Rank)}", "Pinned games stay in the order you set, above everything calculated.")
            : ($"{Presentation.Ordinal(placement.Rank)} in the backlog", $"Score {Presentation.Score(placement.Score.Total)}, from these reasons:");
    }

    [RelayCommand]
    private Task AcceptSuggestion() => _workspace.RunAsync(token => _workspace.Services.Curation.AcceptSuggestionAsync(Id, token));

    [RelayCommand]
    private Task SendToPurgatory() => _workspace.RunAsync(token => _workspace.Services.Curation.SendToPurgatoryAsync([Id], token));

    [RelayCommand]
    private Task RestoreFromPurgatory() => _workspace.RunAsync(token => _workspace.Services.Curation.RestoreFromPurgatoryAsync([Id], token));

    [RelayCommand]
    private Task Pin() => _workspace.RunAsync(token => _workspace.Services.Curation.PinAsync([Id], token));

    [RelayCommand]
    private Task Unpin() => _workspace.RunAsync(token => _workspace.Services.Curation.UnpinAsync([Id], token));

    [RelayCommand]
    private Task RemoveFromBacklog() => _workspace.RunAsync(token => _workspace.Services.Curation.RemoveFromBacklogAsync([Id], token));

    [RelayCommand]
    private Task RestoreToBacklog() => _workspace.RunAsync(token => _workspace.Services.Curation.RestoreToBacklogAsync([Id], token));

    [RelayCommand]
    private void ShowInBacklog() => _workspace.Navigate(Destination.Backlog, Id);

    [RelayCommand]
    private async Task MergeInto()
    {
        var picked = await _workspace.Dialogs.ShowAsync(new PickGameDialogViewModel(
            $"Merge “{Title}” into another game",
            "Its copies move to the game you pick, which keeps its own title. You can undo this from Duplicates at any time.",
            "Merge",
            PickGameDialogViewModel.ChoicesFrom(_workspace.View, Id)));
        if (picked is not null)
            await _workspace.RunAsync(token => _workspace.Services.Identity.MergeAsync(Id, picked.Game, token));
    }

    [RelayCommand]
    private async Task Relate()
    {
        var picked = await _workspace.Dialogs.ShowAsync(new PickGameDialogViewModel(
            $"Relate “{Title}” to another game",
            "Relationships explain your library. A superseded game drops down the backlog while the game that replaces it is active.",
            "Relate",
            PickGameDialogViewModel.ChoicesFrom(_workspace.View, Id),
            RelationshipChoices));
        if (picked?.Relationship is not { } relationship)
            return;
        var (from, to) = relationship.CurrentIsFrom ? (Id, picked.Game) : (picked.Game, Id);
        await _workspace.RunAsync(token => _workspace.Services.Curation.RelateAsync(from, to, relationship.Kind, token));
    }

    public static readonly IReadOnlyList<RelationshipChoice> RelationshipChoices =
    [
        new(RelationshipKind.Supersedes, true, "This game supersedes…"),
        new(RelationshipKind.Supersedes, false, "This game is superseded by…"),
        new(RelationshipKind.RemasterOf, true, "This game is a remaster of…"),
        new(RelationshipKind.RemasterOf, false, "This game was remastered as…"),
        new(RelationshipKind.EditionOf, true, "This game is an edition of…"),
        new(RelationshipKind.EditionOf, false, "Another edition of this game is…"),
    ];

    private async Task EditNoteAsync(PlatformCopy copy)
    {
        var note = await _workspace.Dialogs.ShowAsync(new TextPromptDialogViewModel(
            "Note", $"A private note on the {copy.Platform} copy of {Title}.", copy.Note ?? string.Empty, "Save note", multiline: true, allowEmpty: true));
        if (note is not null && note != (copy.Note ?? string.Empty))
            await _workspace.RunAsync(token => _workspace.Services.Curation.SetNoteAsync(copy.Key, note, token));
    }

    private async Task SplitAsync(PlatformCopy copy)
    {
        var title = await _workspace.Dialogs.ShowAsync(new TextPromptDialogViewModel(
            "Split into its own game",
            $"The {copy.Platform} copy becomes a separate game. What should it be called?",
            copy.Title,
            "Split"));
        if (title is not null)
            await _workspace.RunAsync(token => _workspace.Services.Identity.SplitAsync(copy.Key, title, token));
    }
}
