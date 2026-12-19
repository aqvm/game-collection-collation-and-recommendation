using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Curation;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Imaging;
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

    /// <summary>Returns to "no preference" without telling the page, which clears several at once.</summary>
    public void Reset()
    {
        _clearing = true;
        Value = Middle;
        _clearing = false;
        IsSet = false;
    }
}

/// <summary>The recommended game itself. Its reasons can change while it is shown, so they live on the page.</summary>
internal sealed class PickViewModel(Workspace workspace, LibraryEntry entry, uint? accent)
{
    public GameId Id { get; } = entry.Id;

    public string Title { get; } = entry.Title;

    public string? CoverPath { get; } = workspace.Services.Artwork.PathFor(entry);

    public uint? Accent { get; } = accent;

    public LifecycleState State { get; } = entry.Game.State;

    public string Facts { get; } = Presentation.PlayFacts(entry.PlaytimeMinutes, entry.LastPlayedAt, workspace.Now);

    public string Where { get; } = entry.Preferred is { } preferred ? $"on {preferred.Copy.Platform}" : string.Empty;

    public IReadOnlyList<ScaleViewModel> Scales { get; } = [.. entry.Traits.Select(trait => new ScaleViewModel(workspace, entry.Id, trait, entry.Evidence.Count > 0))];
}

/// <summary>An earlier answer, for the person who wonders what they said last week.</summary>
internal sealed record PastPick(string Title, string Outcome);

/// <summary>Where the evening stands: setting the mood, waiting for the answer, or looking at it.</summary>
internal enum TonightStage { Mood, Choosing, Revealed }

/// <summary>
/// Tonight: one game, never a list, and never before the person has committed to a mood. Once a game is shown, only
/// the person replaces it: corrections and background work update its reasons and at most offer to pick again.
/// </summary>
internal sealed partial class TonightViewModel : ObservableObject
{
    private const int PastPicksShown = 5;
    private readonly Workspace _workspace;
    private TonightRequest _asked = TonightRequest.Anything;
    private RecommendationResult? _result;
    private LibraryView? _shownFrom;
    private DateTimeOffset _revealedAt;
    private bool _isAnswering;
    private (GameId Game, uint? Accent)? _coming;

    /// <summary>Counts commitments, so undoing an old answer never replaces what came of a newer mood.</summary>
    private int _commitment;

    public TonightViewModel(Workspace workspace)
    {
        _workspace = workspace;
        Moods = [.. TraitPolicy.All.Select(trait => new MoodViewModel(trait, OnMoodChanged))];
        // Asking again weighs the whole library. It runs after the frame that shows the change, not inside it.
        workspace.ViewChanged += _ => Avalonia.Threading.Dispatcher.UIThread.Post(Refresh, Avalonia.Threading.DispatcherPriority.Background);
        Refresh();
    }

    public IReadOnlyList<MoodViewModel> Moods { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsking), nameof(IsEmpty))]
    public partial TonightStage Stage { get; private set; }

    /// <summary>The game on the page. Null until it is revealed, so nothing can show it early.</summary>
    [ObservableProperty]
    public partial PickViewModel? Pick { get; private set; }

    /// <summary>The colour of the game on its way, for the light around the hidden card.</summary>
    public uint? ComingAccent => _coming?.Accent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAsking), nameof(IsEmpty))]
    private partial bool HasCandidates { get; set; }

    public bool IsAsking => Stage == TonightStage.Mood && HasCandidates;

    public bool IsEmpty => Stage == TonightStage.Mood && !HasCandidates;

    /// <summary>The answer in a sentence or two.</summary>
    /// <summary>What the game on the page is missing that changes how it plays, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDlcNote))]
    public partial string DlcNote { get; private set; } = string.Empty;

    public bool HasDlcNote => DlcNote.Length > 0;

    [ObservableProperty]
    public partial string Explanation { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<ScoreLine> Reasons { get; private set; } = [];

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string EmptyMessage { get; private set; } = string.Empty;

    /// <summary>What the person asked for, beside the answer it led to.</summary>
    [ObservableProperty]
    public partial string AskedFor { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CommitLabel))]
    public partial bool HasMood { get; private set; }

    public string CommitLabel => HasMood ? "Find my game" : "Surprise me";

    /// <summary>Why another pick is worth asking for, or empty. The next game itself is never named.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPickAgain))]
    public partial string PickAgainReason { get; private set; } = string.Empty;

    public bool CanPickAgain => PickAgainReason.Length > 0;

    /// <summary>True once the person has said yes to the game on the page tonight.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanAccept))]
    public partial bool IsAccepted { get; private set; }

    public bool CanAccept => !IsAccepted;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPastPicks))]
    public partial IReadOnlyList<PastPick> PastPicks { get; private set; } = [];

    public bool HasPastPicks => PastPicks.Count > 0;

    /// <summary>Called when the page is opened. Yesterday's answer is put away, because tonight needs its own mood.</summary>
    public void Enter()
    {
        if (Stage == TonightStage.Revealed && _workspace.Now - _revealedAt >= RecommendationPolicy.RejectionPause)
            ChangeMood();
        Refresh();
    }

    private void OnMoodChanged() => HasMood = Moods.Any(mood => mood.IsSet);

    /// <summary>Brings the page up to date with the library without ever changing which game is shown.</summary>
    private void Refresh()
    {
        var view = _workspace.View;
        if (Stage == TonightStage.Revealed && !_isAnswering)
            Present(Pick!.Id);
        if (Stage != TonightStage.Revealed)
            _result = _workspace.Services.Recommendations.Recommend(_asked);

        HasCandidates = _result!.EligibleCount > 0;
        Summary = HasCandidates ? $"One game from {Presentation.Count(_result.EligibleCount, "candidate")}, and why" : "One game, and why";
        EmptyMessage = HasCandidates ? string.Empty : WhyNothing(_result);
        PastPicks =
        [
            .. view.Recommendations
                .Where(answer => view.Find(answer.GameId) is { Game.IsExcluded: false })
                .Take(PastPicksShown)
                .Select(answer => new PastPick(view[answer.GameId].Title, Outcome(answer, _workspace.Now))),
        ];
    }

    /// <summary>Shows one game with its reasons as they stand now. If it has left the library, returns to the mood.</summary>
    private void Present(GameId game)
    {
        var view = _workspace.View;
        _result = _workspace.Services.Recommendations.Recommend(_asked);
        if (view.Find(game) is not { } entry || _workspace.Services.Recommendations.Explain(game, _asked) is not { } shown)
        {
            ChangeMood();
            return;
        }

        // The game is redrawn only when it or the library changed, and never while a correction is being made.
        var isSame = Pick?.Id == game;
        if (!isSame || (!ReferenceEquals(_shownFrom, view) && !Pick!.Scales.Any(scale => scale.IsEditing)))
            Pick = new PickViewModel(_workspace, entry, entry.Artwork?.AccentArgb ?? (_coming?.Game == game ? _coming?.Accent : null));
        _shownFrom = view;

        Explanation = Explain(shown);
        DlcNote = entry.HasMissingDlc ? DescribeMissing(entry.Dlc!) : string.Empty;
        Reasons = [.. shown.Contributions.Where(line => Math.Abs(line.Points) >= 0.5).Select(line => new ScoreLine(line.Reason, Presentation.Points(Math.Round(line.Points)), line.Points >= 0))];
        var latest = view.Recommendations.FirstOrDefault(answer => answer.GameId == game);
        IsAccepted = latest is { Decision: RecommendationDecision.Accepted } && _workspace.Now - latest.DecidedAt < RecommendationPolicy.RejectionPause;
        PickAgainReason = IsAccepted || _result.Chosen is null || _result.Chosen.GameId == game
            ? string.Empty
            : "Something changed since this was picked, and another game now fits better.";
        // From here on the result is about the game on the page, so an answer is recorded against what the person saw.
        _result = _result with { Chosen = shown };
        Stage = TonightStage.Revealed;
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

    private static string DescribeMissing(DlcReport report)
    {
        var price = (report.MissingCents / 100m).ToString("C", CultureInfo.GetCultureInfo("en-US"));
        return report.MissingGameplay == 1
            ? $"You are missing 1 piece of DLC that adds to the play: {price} at full price."
            : $"You are missing {report.MissingGameplay} pieces of DLC that add to the play: {price} at full price.";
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
        OnMoodChanged();
    }

    /// <summary>Commits to the mood as it stands. No slider moved means "surprise me".</summary>
    [RelayCommand]
    private void Commit()
    {
        if (!IsAsking)
            return;
        _commitment++;
        _asked = new(Moods.Where(mood => mood.IsSet).ToDictionary(mood => mood.Trait, mood => mood.Value / 100));
        AskedFor = Describe(Moods);
        Choose();
    }

    /// <summary>Puts the game away. The sliders are as they were left, and a new answer needs a new commitment.</summary>
    [RelayCommand]
    private void ChangeMood()
    {
        _commitment++;
        Stage = TonightStage.Mood;
        Pick = null;
        PickAgainReason = string.Empty;
    }

    /// <summary>Asks again with the same mood, after something changed.</summary>
    [RelayCommand]
    private void PickAgain()
    {
        if (Stage == TonightStage.Revealed)
            Choose();
    }

    private void Choose()
    {
        _result = _workspace.Services.Recommendations.Recommend(_asked);
        if (_result.Chosen is not { } chosen)
        {
            Stage = TonightStage.Mood;
            Pick = null;
            Refresh();
            return;
        }

        // The cover is fetched now so that it is there the moment the card turns.
        var entry = _workspace.View[chosen.GameId];
        _coming = (entry.Id, entry.Artwork?.AccentArgb);
        if (_workspace.Services.Artwork.PathFor(entry) is { } cover)
            _ = PrepareAsync(entry.Id, cover);
        Stage = TonightStage.Choosing;
    }

    private async Task PrepareAsync(GameId game, string cover)
    {
        if (await CoverImages.LoadAsync(cover) is { } image && _coming is { Accent: null } coming && coming.Game == game)
            _coming = (game, image.Accent.ToUInt32());
    }

    /// <summary>Ends the wait. The page calls this when its build-up is over, skipped, or no longer on screen.</summary>
    public void Arrive()
    {
        if (Stage != TonightStage.Choosing)
            return;
        // Asked afresh, because the library may have changed during the build-up.
        if (_workspace.Services.Recommendations.Recommend(_asked).Chosen is not { } chosen)
        {
            Choose();
            return;
        }
        _revealedAt = _workspace.Now;
        Present(chosen.GameId);
        Refresh();
    }

    [RelayCommand]
    private Task Accept()
    {
        // Captured now, so the answer is about the game the person saw even if the library refreshes meanwhile.
        var (result, asked) = (_result!, _asked);
        return Stage == TonightStage.Revealed
            ? _workspace.RunAsync(token => _workspace.Services.Recommendations.AcceptAsync(result, asked, token))
            : Task.CompletedTask;
    }

    [RelayCommand]
    private Task Reject()
    {
        var (result, asked) = (_result!, _asked);
        return SendAwayAsync(token => _workspace.Services.Recommendations.RejectAsync(result, asked, token));
    }

    [RelayCommand]
    private Task Never()
    {
        var game = Pick?.Id;
        return SendAwayAsync(token => _workspace.Services.Recommendations.SetNeverAsync(game!.Value, true, token));
    }

    /// <summary>Records a refusal, then earns another reveal with the same mood. Undoing it brings the refused game back.</summary>
    private async Task SendAwayAsync(Func<CancellationToken, Task<Change>> refuse)
    {
        if (Stage != TonightStage.Revealed || _isAnswering)
            return;
        var (game, commitment) = (Pick!.Id, _commitment);
        _isAnswering = true;
        var refused = await _workspace.TryRunAsync(async token =>
        {
            var change = await refuse(token);
            return change with
            {
                Undo = async undoing =>
                {
                    await change.Undo!(undoing);
                    await Dispatcher.UIThread.InvokeAsync(() => BringBack(game, commitment));
                },
            };
        });
        _isAnswering = false;
        if (refused && commitment == _commitment)
            Choose();
        else
            Refresh();
    }

    private void BringBack(GameId game, int commitment)
    {
        if (commitment != _commitment)
            return;
        Present(game);
        Refresh();
    }

    [RelayCommand]
    private void ShowInLibrary()
    {
        if (Pick is { } pick)
            _workspace.Navigate(Destination.Library, pick.Id);
    }

    private static string Describe(IEnumerable<MoodViewModel> moods)
    {
        string[] wanted =
        [
            .. moods.Where(mood => mood.IsSet).Select(mood => mood.Value switch
            {
                < 40 => mood.Low.ToLowerInvariant(),
                > 60 => mood.High.ToLowerInvariant(),
                _ => $"middling {mood.Name.ToLowerInvariant()}",
            }),
        ];
        return wanted.Length == 0 ? "You asked for a surprise" : $"You asked for: {string.Join(", ", wanted)}";
    }
}
