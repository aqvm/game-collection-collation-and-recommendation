using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;
using GameLibrary.Infrastructure.Launchers;

namespace GameLibrary.Desktop.Features.Connections;

/// <summary>A game a launcher lists that the library does not have yet. Unticking it leaves it out.</summary>
internal sealed partial class LauncherPickViewModel(LauncherGame game, Action changed) : ObservableObject
{
    public LauncherGame Game { get; } = game;

    public string Title => Game.Title;

    public string Platform => Game.Platform;

    [ObservableProperty]
    public partial bool IsPicked { get; set; } = true;

    partial void OnIsPickedChanged(bool value) => changed();
}

/// <summary>
/// Importing Epic and GOG games from what their launchers keep on this computer. Nothing is read until asked,
/// and nothing is added until the person has seen the list. Games already in the library are left as they are,
/// so importing again never undoes what the person has changed.
/// </summary>
internal sealed partial class LauncherImportViewModel(Workspace workspace) : ObservableObject
{
    private List<LauncherPickViewModel> _all = [];
    private bool _bulk;

    [ObservableProperty]
    public partial string Sources { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<LauncherPickViewModel> Shown { get; private set; } = [];

    [ObservableProperty]
    public partial bool HasGames { get; private set; }

    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ImportLabel { get; private set; } = "Import";

    partial void OnFilterChanged(string value) => Show();

    [RelayCommand]
    private async Task Look()
    {
        Clear();
        await workspace.TryAsync(async () =>
        {
            var sources = await Task.Run(() => workspace.Services.ReadLaunchersAsync());
            if (sources.Count == 0)
            {
                Sources = "Neither the Epic Games launcher nor GOG Galaxy has a list of games on this computer.";
                return;
            }

            Sources = string.Join(Environment.NewLine, sources.Select(source => source.Problem is { } problem
                ? $"{source.Name}: {problem}"
                : $"{source.Name}: {Presentation.Count(source.Games.Count, "game")}, as of {source.AsOf.ToLocalTime():d MMMM yyyy}."));

            var found = LauncherReader.Combine(sources);
            if (found.Count == 0) return;
            var preview = await Task.Run(() => workspace.Services.Import.PreviewAsync([.. found.Select(Entry)]));
            var fresh = found.Zip(preview.Outcomes).Where(pair => pair.Second.Action == ImportAction.Create).Select(pair => pair.First).ToList();
            _all = [.. fresh.Select(game => new LauncherPickViewModel(game, Count))];
            var known = found.Count - fresh.Count;
            Summary = fresh.Count == 0
                ? "Everything they list is already in your library."
                : $"{Presentation.Count(fresh.Count, "game")} to add{(known > 0 ? $"; {known:N0} already in your library are left as they are" : "")}. Untick any you do not own.";
            HasGames = fresh.Count > 0;
            Show();
            Count();
        });
    }

    [RelayCommand]
    private void PickShown() => SetShown(true);

    [RelayCommand]
    private void UnpickShown() => SetShown(false);

    private bool CanImport() => _all.Any(pick => pick.IsPicked);

    [RelayCommand(CanExecute = nameof(CanImport))]
    private async Task Import()
    {
        var picked = _all.Where(pick => pick.IsPicked).Select(pick => Entry(pick.Game)).ToList();
        var added = 0;
        if (!await workspace.TryAsync(async () => added = await Task.Run(async () =>
        {
            var preview = await workspace.Services.Import.PreviewAsync(picked);
            // The library may have changed since the list was made; only what is still new is added.
            var fresh = picked.Zip(preview.Outcomes).Where(pair => pair.Second.Action == ImportAction.Create).Select(pair => pair.First).ToList();
            return fresh.Count == 0 ? 0 : (await workspace.Services.Import.CommitAsync(await workspace.Services.Import.PreviewAsync(fresh))).Created;
        })))
            return;

        Clear();
        workspace.Notifications.Show($"{Presentation.Count(added, "game")} imported.", ToastKind.Success);
        if (added > 0)
            workspace.FetchCovers();
        if (added > 0)
            workspace.Mark(new Moment(MomentKind.Arrival, added == 1 ? "{0} new game" : "{0} new games", Palette.Accent, added));
    }

    [RelayCommand]
    private void Clear()
    {
        _all = [];
        Shown = [];
        HasGames = false;
        Sources = Summary = string.Empty;
        Filter = string.Empty;
        Count();
    }

    private static ManualCopyEntry Entry(LauncherGame game) => new(game.Title, game.Platform, game.ProductId, OwnershipNature.Owned,
        game.PlaytimeMinutes, game.PlaytimeMinutes is null ? null : "GOG Galaxy", LifecycleState.Unknown, false);

    private void SetShown(bool picked)
    {
        _bulk = true;
        foreach (var pick in Shown)
            pick.IsPicked = picked;
        _bulk = false;
        Count();
    }

    private void Show()
    {
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Shown = [.. _all.Where(pick => words.All(word => pick.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase)))];
    }

    private void Count()
    {
        if (_bulk) return;
        var picked = _all.Count(pick => pick.IsPicked);
        ImportLabel = picked == 0 ? "Import" : $"Import {Presentation.Count(picked, "game")}";
        ImportCommand.NotifyCanExecuteChanged();
    }
}
