using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Research;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>One line of why a game sits where it does on a scale. When it rests on a tag, the tag's meaning can be opened.</summary>
internal sealed record ScaleReason(string Description, string Toward, IRelayCommand? OpenTag = null);

/// <summary>Where the evidence for a game came from, and when.</summary>
internal sealed record EvidenceSourceViewModel(string Name, string Retrieved, Uri? Reference);

/// <summary>
/// A game's place on one scale: the value, how sure the app is, the reasons, and the person's correction.
/// A correction is kept apart from the researched value, so it survives every later round of research.
/// </summary>
internal sealed partial class ScaleViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private readonly GameId _game;

    public ScaleViewModel(Workspace workspace, GameId game, TraitAssessment assessment, bool researched)
    {
        (_workspace, _game) = (workspace, game);
        var (name, low, high) = Poles(assessment.Trait);
        Trait = assessment.Trait;
        Name = name;
        Low = low;
        High = high;
        Position = assessment.Effective;
        IsCorrected = assessment.IsOverridden;
        IsGuess = assessment.IsLowConfidence;
        Certainty = Describe(assessment, researched);
        Reasons = [.. assessment.Reasons.Select(reason => new ScaleReason(
            reason.Description,
            reason.IsPersonal ? $"{Toward(reason.Pull, low, high)}, by your meaning" : Toward(reason.Pull, low, high),
            reason.Tag is { } tag ? new RelayCommand(() => workspace.OpenTag(tag)) : null))];
        Draft = Math.Round(Position * 100);
    }

    public Trait Trait { get; }

    /// <summary>Which scale of which game this is.</summary>
    public object Key => (_game, Trait);

    public string Name { get; }

    public string Low { get; }

    public string High { get; }

    /// <summary>From 0 (fully the first pole) to 1 (fully the second).</summary>
    public double Position { get; }

    public bool LeansLow => !IsGuess && Position < 0.45;

    public bool LeansHigh => !IsGuess && Position > 0.55;

    public bool IsCorrected { get; }

    public bool IsGuess { get; }

    public string Certainty { get; }

    public IReadOnlyList<ScaleReason> Reasons { get; }

    public bool ShowsReasons => Reasons.Count > 0 && !IsEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsReading), nameof(ShowsReasons))]
    public partial bool IsEditing { get; set; }

    public bool IsReading => !IsEditing;

    /// <summary>The correction being made, from 0 to 100.</summary>
    [ObservableProperty]
    public partial double Draft { get; set; }

    public static (string Name, string Low, string High) Poles(Trait trait) => trait switch
    {
        Trait.Novelty => ("Novelty", "Familiar", "Novel"),
        Trait.Thinking => ("Thinking", "Thinking", "Vibing"),
        Trait.Session => ("Session", "Short sessions", "Long sessions"),
        Trait.Intensity => ("Intensity", "Relaxing", "Intense"),
        Trait.Commitment => ("Commitment", "Quick to finish", "Long commitment"),
        Trait.Neglect => ("Neglect", "Recently added", "Long neglected"),
        _ => throw new ArgumentOutOfRangeException(nameof(trait), trait, null),
    };

    private static string Describe(TraitAssessment assessment, bool researched) => assessment switch
    {
        { IsOverridden: true } => "Your correction",
        { Confidence: 0 } => researched ? "No evidence yet" : "Not researched yet",
        { Confidence: >= 0.7 } => "Sure",
        { Confidence: >= TraitAssessment.LowConfidence } => "Fairly sure",
        _ => "A guess",
    };

    private static string Toward(double pull, string low, string high) => pull switch
    {
        < 0.4 => $"toward {low.ToLowerInvariant()}",
        > 0.6 => $"toward {high.ToLowerInvariant()}",
        _ => "in between",
    };

    [RelayCommand]
    private void Edit()
    {
        Draft = Math.Round(Position * 100);
        IsEditing = true;
    }

    [RelayCommand]
    private void Cancel() => IsEditing = false;

    [RelayCommand]
    private Task Save()
    {
        IsEditing = false;
        var value = Math.Clamp(Draft, 0, 100) / 100;
        return _workspace.RunAsync(token => _workspace.Services.Research.CorrectAsync(_game, Trait, value, token));
    }

    [RelayCommand]
    private Task Reset()
    {
        IsEditing = false;
        return _workspace.RunAsync(token => _workspace.Services.Research.CorrectAsync(_game, Trait, null, token));
    }

    /// <summary>The sources behind a game's scales, newest retrieval per source.</summary>
    public static IReadOnlyList<EvidenceSourceViewModel> Sources(IEnumerable<GameEvidence> evidence, DateTimeOffset now) =>
        [.. evidence
            .GroupBy(item => ResearchService.Name(item.Source))
            .Select(group => group.MaxBy(item => item.RetrievedAt)!)
            .OrderBy(item => ResearchService.Name(item.Source), StringComparer.Ordinal)
            .Select(item => new EvidenceSourceViewModel(
                ResearchService.Name(item.Source),
                $"checked {Presentation.Ago(item.RetrievedAt, now)}",
                Uri.TryCreate(item.Reference, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null))];
}
