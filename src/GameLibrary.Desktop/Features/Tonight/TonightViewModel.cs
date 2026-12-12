using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;
using GameLibrary.Domain.Policies;

namespace GameLibrary.Desktop.Features.Tonight;

/// <summary>One slider. Until it is moved it means "no preference", which is not the same as the middle.</summary>
internal sealed partial class MoodViewModel : ObservableObject
{
    private const double Middle = 50;
    private readonly Action _changed;
    private bool _clearing;

    public MoodViewModel(Trait trait, Action changed)
    {
        _clearing = true;
        (Trait, _changed) = (trait, changed);
        (Name, Low, High) = ScaleViewModel.Poles(trait);
        Value = Middle;
        _clearing = false;
    }

    public Trait Trait { get; }

    public string Name { get; }

    public string Low { get; }

    public string High { get; }

    [ObservableProperty]
    public partial double Value { get; set; }

    [ObservableProperty]
    public partial bool IsSet { get; private set; }

    partial void OnValueChanged(double value)
    {
        if (_clearing)
            return;
        IsSet = true;
        _changed();
    }

    [RelayCommand]
    private void Clear()
    {
        Reset();
        _changed();
    }

    /// <summary>Returns to "no preference" without asking for a new answer.</summary>
    public void Reset()
    {
        _clearing = true;
        Value = Middle;
        _clearing = false;
        IsSet = false;
    }
}

/// <summary>The recommended game itself. Its reasons change with the sliders, so they live on the page.</summary>
internal sealed class PickViewModel(Workspace workspace, LibraryEntry entry)
{
    public GameId Id { get; } = entry.Id;

    public string Title { get; } = entry.Title;

    public string? CoverPath { get; } = workspace.Services.Artwork.PathFor(entry);

    public uint? Accent { get; } = entry.Artwork?.AccentArgb;

    public LifecycleState State { get; } = entry.Game.State;

    public string Facts { get; } = Presentation.PlayFacts(entry.PlaytimeMinutes, entry.LastPlayedAt, workspace.Now);

    public string Where { get; } = entry.Preferred is { } preferred ? $"on {preferred.Copy.Platform}" : string.Empty;

    public IReadOnlyList<ScaleViewModel> Scales { get; } = [.. entry.Traits.Select(trait => new ScaleViewModel(workspace, entry.Id, trait, entry.Evidence.Count > 0))];
}

/// <summary>An earlier answer, for the person who wonders what they said last week.</summary>
internal sealed record PastPick(string Title, string Outcome);

/// <summary>
/// Tonight: one game, never a list. Moving a slider changes the answer at once; turning the game down brings
/// the next best. Everything that led to the answer is on the page.
/// </summary>
internal sealed partial class TonightViewModel : ObservableObject
{
    private const int PastPicksShown = 5;
    private readonly Workspace _workspace;
    private RecommendationResult? _result;
    private LibraryView? _shownFrom;

    public TonightViewModel(Workspace workspace)
    {
        _workspace = workspace;
        Moods = [.. TraitPolicy.All.Select(trait => new MoodViewModel(trait, Refresh))];
        workspace.ViewChanged += _ => Refresh();
        Refresh();
    }

    public IReadOnlyList<MoodViewModel> Moods { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPick), nameof(IsEmpty))]
    public partial PickViewModel? Pick { get; private set; }

    public bool HasPick => Pick is not null;

    public bool IsEmpty => Pick is null;

    /// <summary>The answer in a sentence or two.</summary>
    [ObservableProperty]
    public partial string Explanation { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ScoreLine> Reasons { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasMood { get; private set; }

    /// <summary>True once the person has said yes to the game on the page tonight.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAccept))]
    public partial bool IsAccepted { get; private set; }

    public bool CanAccept => !IsAccepted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPastPicks))]
    public partial IReadOnlyList<PastPick> PastPicks { get; private set; } = [];

    public bool HasPastPicks => PastPicks.Count > 0;

    private TonightRequest Request => new(Moods.Where(mood => mood.IsSet).ToDictionary(mood => mood.Trait, mood => mood.Value / 100));

    /// <summary>Asks again. Also called when the page is opened, because a night's rest ends with the clock alone.</summary>
    public void Refresh()
    {
        var view = _workspace.View;
        _result = _workspace.Services.Recommendations.Recommend(Request);
        HasMood = Moods.Any(mood => mood.IsSet);
        Summary = _result.EligibleCount == 0 ? "One game, and why" : $"One game from {Presentation.Count(_result.EligibleCount, "candidate")}, and why";

        // The game is redrawn only when it or the library changed, so dragging a slider never makes it flicker
        // and never discards a correction in progress.
        var chosen = _result.Chosen;
        var isSame = Pick is not null && Pick.Id == chosen?.GameId;
        var isCorrecting = isSame && Pick!.Scales.Any(scale => scale.IsEditing);
        if (chosen is null)
            Pick = null;
        else if (!isSame || (!ReferenceEquals(_shownFrom, view) && !isCorrecting))
            Pick = new PickViewModel(_workspace, view[chosen.GameId]);
        _shownFrom = view;

        Explanation = chosen is null ? string.Empty : Explain(chosen);
        Reasons = chosen is null
            ? []
            : [.. chosen.Contributions.Where(line => Math.Abs(line.Points) >= 0.5).Select(line => new ScoreLine(line.Reason, Presentation.Points(Math.Round(line.Points)), line.Points >= 0))];
        EmptyMessage = chosen is null ? WhyNothing(_result) : string.Empty;

        var latest = chosen is null ? null : view.Recommendations.FirstOrDefault(answer => answer.GameId == chosen.GameId);
        IsAccepted = latest is { Decision: RecommendationDecision.Accepted } && _workspace.Now - latest.DecidedAt < RecommendationPolicy.RejectionPause;
        PastPicks =
        [
            .. view.Recommendations
                .Where(answer => view.Find(answer.GameId) is { Game.IsExcluded: false })
                .Take(PastPicksShown)
                .Select(answer => new PastPick(view[answer.GameId].Title, Outcome(answer, _workspace.Now))),
        ];
    }

    /// <summary>Says the strongest reasons as a sentence, then admits any catch and what the app does not know.</summary>
    internal static string Explain(Recommendation chosen)
    {
        const string NotSure = "Not sure ";
        var reasons = chosen.Contributions.Where(line => line.Points >= 1).Take(3).Select(Phrase).ToArray();
        var text = reasons.Length switch
        {
            0 => "Nothing you own is a close match for that mood. This comes nearest.",
            1 => $"Picked because {reasons[0]}.",
            _ => $"Picked because {string.Join(", ", reasons[..^1])} and {reasons[^1]}.",
        };
        if (chosen.Contributions.FirstOrDefault(line => line.Trait is not null && line.Points <= -3) is { } against)
            text += $" The catch: {Phrase(against)}.";
        var unsure = chosen.Contributions
            .Where(line => line.Reason.StartsWith(NotSure, StringComparison.Ordinal))
            .Select(line => line.Reason[NotSure.Length..])
            .ToArray();
        return unsure.Length == 0 ? text : $"{text} The app is not sure {string.Join(" or ", unsure)}.";
    }

    private static string Phrase(FitContribution line)
    {
        var text = char.ToLowerInvariant(line.Reason[0]) + line.Reason[1..];
        return line.Trait switch
        {
            null when text.StartsWith("you ", StringComparison.Ordinal) => text,
            Trait.Session when text.Contains("sessions", StringComparison.Ordinal) => $"it has {text}",
            Trait.Neglect when text.StartsWith("neglected", StringComparison.Ordinal) => $"it has been {text}",
            Trait.Neglect when text.StartsWith("touched", StringComparison.Ordinal) => $"it was {text}",
            _ when text.StartsWith("not sure", StringComparison.Ordinal) => $"the app is {text}",
            _ => $"it is {text}",
        };
    }

    private static string WhyNothing(RecommendationResult result)
    {
        if (result.SetAside.ContainsKey(Ineligibility.RejectedRecently))
            return "You have turned down everything there is tonight. Those games will be back tomorrow.";
        return result.SetAside.Count > 0
            ? "No game can be recommended right now. Each one is finished, abandoned, removed from the backlog, or set aside some other way."
            : "There is nothing to choose from yet. Connect Steam or add games in Connections to begin.";
    }

    private static string Outcome(RecommendationEvent answer, DateTimeOffset now)
    {
        var when = Presentation.Ago(answer.DecidedAt, now);
        return answer switch
        {
            { PlayedAt: not null } => $"Accepted {when}, and you played it",
            { Decision: RecommendationDecision.Accepted } => $"Accepted {when}",
            _ => $"Turned down {when}",
        };
    }

    [RelayCommand]
    private void ClearMood()
    {
        foreach (var mood in Moods)
            mood.Reset();
        Refresh();
    }

    [RelayCommand]
    private Task Accept() => AnswerAsync((result, request, token) => _workspace.Services.Recommendations.AcceptAsync(result, request, token));

    [RelayCommand]
    private Task Reject() => AnswerAsync((result, request, token) => _workspace.Services.Recommendations.RejectAsync(result, request, token));

    [RelayCommand]
    private Task Never() => Pick is { } pick
        ? _workspace.RunAsync(token => _workspace.Services.Recommendations.SetNeverAsync(pick.Id, true, token))
        : Task.CompletedTask;

    [RelayCommand]
    private void ShowInLibrary()
    {
        if (Pick is { } pick)
            _workspace.Navigate(Destination.Library, pick.Id);
    }

    private Task AnswerAsync(Func<RecommendationResult, TonightRequest, CancellationToken, Task<Change>> answer)
    {
        // Captured now, so the answer is about the game the person saw even if the library refreshes meanwhile.
        var (result, request) = (_result, Request);
        return result?.Chosen is null ? Task.CompletedTask : _workspace.RunAsync(token => answer(result, request, token));
    }
}
