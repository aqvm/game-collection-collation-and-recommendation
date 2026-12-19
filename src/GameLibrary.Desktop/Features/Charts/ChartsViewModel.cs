using CommunityToolkit.Mvvm.ComponentModel;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Charts;

/// <summary>A platform to look at, or null for all of them.</summary>
internal sealed record PlatformChoice(string? Platform, string Label)
{
    public override string ToString() => Label;
}

/// <summary>The collection counted for charts: the same games the library shows, so the two always agree.</summary>
internal sealed partial class ChartsViewModel : ObservableObject
{
    private static readonly PlatformChoice Everything = new(null, "All platforms");
    private readonly Workspace _workspace;
    private bool _shown;

    public ChartsViewModel(Workspace workspace)
    {
        _workspace = workspace;
        Platform = Everything;
        workspace.ViewChanged += _ => Refresh();
    }

    [ObservableProperty]
    public partial IReadOnlyList<PlatformChoice> Platforms { get; private set; } = [Everything];

    [ObservableProperty]
    public partial PlatformChoice? Platform { get; set; }

    [ObservableProperty]
    public partial CollectionFigures? Figures { get; private set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowGenreTable { get; set; }

    [ObservableProperty]
    public partial bool ShowStateTable { get; set; }

    [ObservableProperty]
    public partial bool ShowScaleTable { get; set; }

    [ObservableProperty]
    public partial bool ShowPlatformTable { get; set; }

    public void Enter()
    {
        _shown = true;
        Refresh();
    }

    partial void OnPlatformChanged(PlatformChoice? value)
    {
        // A list being replaced briefly leaves nothing chosen.
        if (value is not null) Refresh();
    }

    private void Refresh()
    {
        if (!_shown) return;
        var view = _workspace.View;
        PlatformChoice[] platforms = [Everything, .. view.Active.SelectMany(entry => entry.Platforms).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.OrdinalIgnoreCase).Select(name => new PlatformChoice(name, name))];
        var chosen = platforms.FirstOrDefault(choice => choice.Platform == Platform?.Platform) ?? Everything;
        if (!platforms.SequenceEqual(Platforms)) Platforms = platforms;
        if (Platform != chosen) Platform = chosen;

        var games = view.Active
            .Where(entry => chosen.Platform is null || entry.Platforms.Contains(chosen.Platform))
            .Select(entry => Facts(entry, chosen.Platform))
            .ToArray();
        Figures = ChartPolicy.Count(games);
        Summary = chosen.Platform is null
            ? Presentation.Count(games.Length, "game")
            : $"{Presentation.Count(games.Length, "game")} with a copy on {chosen.Platform}";
    }

    private static ChartGame Facts(LibraryEntry entry, string? platform) => new(
        platform is null ? entry.PlaytimeMinutes : entry.Copies.Where(copy => copy.Platform == platform).Sum(copy => copy.PlaytimeMinutes),
        entry.Game.State,
        [.. entry.Platforms],
        [.. entry.Evidence.SelectMany(evidence => evidence.Tags).Select(tag => tag.Name)],
        entry.Traits);
}
