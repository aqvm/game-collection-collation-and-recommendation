using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Backlog;

internal enum BacklogSection { Pinned, Calculated, Removed }

/// <summary>One game in the backlog list, with the reasons for its place.</summary>
internal sealed partial class BacklogRowViewModel
{
    private readonly Workspace _workspace;

    public BacklogRowViewModel(Workspace workspace, LibraryEntry entry, BacklogSection section, int pinnedCount, string? header)
    {
        _workspace = workspace;
        var now = workspace.Now;
        Id = entry.Id;
        Section = section;
        Header = header;
        Title = entry.Title;
        CoverPath = workspace.Services.Artwork.PathFor(entry);
        Accent = entry.Artwork?.AccentArgb;
        State = entry.Game.State;
        StateName = Presentation.Name(entry.Game.State);
        Rank = entry.Placement is { } placement ? placement.Rank.ToString(CultureInfo.CurrentCulture) : "–";
        Position = entry.Backlog.PinnedPosition ?? 0;
        PinnedCount = pinnedCount;

        var contributions = entry.Placement?.Score.Contributions.Where(line => Math.Abs(line.Points) >= 0.05).OrderByDescending(line => Math.Abs(line.Points)).ToList() ?? [];
        Reasons = [.. contributions.Select(line => new ScoreLine(line.Reason, Presentation.Points(line.Points), line.Points >= 0))];
        (Score, Explanation) = section switch
        {
            BacklogSection.Pinned => ("Pinned", "Kept in the order you chose"),
            BacklogSection.Removed => (string.Empty, entry.Backlog.RemovedAt is { } removed ? $"Removed {Presentation.Ago(removed, now)}" : "Removed"),
            _ => (Presentation.Score(entry.Placement?.Score.Total ?? 0), string.Join(" · ", contributions.Take(2).Select(line => line.Reason))),
        };
        Facts = Presentation.PlayFacts(entry.PlaytimeMinutes, entry.LastPlayedAt, now);
    }

    public GameId Id { get; }

    public BacklogSection Section { get; }

    /// <summary>The section title shown above the first row of each section.</summary>
    public string? Header { get; }

    public bool HasHeader => Header is not null;

    public string Title { get; }

    public string? CoverPath { get; }

    public uint? Accent { get; }

    public LifecycleState State { get; }

    public string StateName { get; }

    public string Rank { get; }

    public int Position { get; }

    public int PinnedCount { get; }

    public string Score { get; }

    public string Explanation { get; }

    public string Facts { get; }

    public IReadOnlyList<ScoreLine> Reasons { get; }

    public bool IsPinned => Section == BacklogSection.Pinned;

    public bool IsCalculated => Section == BacklogSection.Calculated;

    public bool IsRemoved => Section == BacklogSection.Removed;

    public bool CanMoveUp => IsPinned && Position > 1;

    public bool CanMoveDown => IsPinned && Position < PinnedCount;

    [RelayCommand]
    private Task Pin() => _workspace.RunAsync(token => _workspace.Services.Curation.PinAsync([Id], token));

    [RelayCommand]
    private Task Unpin() => _workspace.RunAsync(token => _workspace.Services.Curation.UnpinAsync([Id], token));

    [RelayCommand]
    private Task Remove() => _workspace.RunAsync(token => _workspace.Services.Curation.RemoveFromBacklogAsync([Id], token));

    [RelayCommand]
    private Task Restore() => _workspace.RunAsync(token => _workspace.Services.Curation.RestoreToBacklogAsync([Id], token));

    [RelayCommand]
    private Task<bool> MoveUp() => MoveTo(Position - 1);

    [RelayCommand]
    private Task<bool> MoveDown() => MoveTo(Position + 1);

    [RelayCommand]
    private void ShowInLibrary() => _workspace.Navigate(Destination.Library, Id);

    /// <returns>Whether the order changed.</returns>
    public Task<bool> MoveTo(int position)
        => IsPinned && position >= 1 && position <= PinnedCount && position != Position
            ? _workspace.TryRunAsync(token => _workspace.Services.Curation.MovePinnedAsync(Id, position, token))
            : Task.FromResult(false);
}

/// <summary>
/// The backlog: every active game in the order it deserves attention. Pins are the person's own order;
/// everything else follows an explained score. Removed games are listed apart, ready to restore.
/// </summary>
internal sealed partial class BacklogViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    public BacklogViewModel(Workspace workspace)
    {
        _workspace = workspace;
        workspace.ViewChanged += _ => Refresh();
        Refresh();
    }

    [ObservableProperty]
    public partial string Filter { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool ShowRemoved { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<BacklogRowViewModel> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTop))]
    public partial BacklogRowViewModel? Top { get; private set; }

    [ObservableProperty]
    public partial BacklogRowViewModel? Selected { get; set; }

    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string RemovedLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasRemoved { get; private set; }

    public bool HasTop => Top is not null;

    public bool IsEmpty => Rows.Count == 0;

    public string EmptyMessage => Filter.Length > 0
        ? "Nothing in the backlog matches that filter."
        : "The backlog is empty. Every active game joins it automatically, so add games in Connections to begin.";

    partial void OnFilterChanged(string value)
    {
        Refresh();
        OnPropertyChanged(nameof(EmptyMessage));
    }

    partial void OnShowRemovedChanged(bool value) => Refresh();

    public void Highlight(GameId game)
    {
        if (Filter.Length > 0)
            Filter = string.Empty;
        if (_workspace.View.Find(game) is { Backlog.IsRemoved: true })
            ShowRemoved = true;
        Selected = Rows.FirstOrDefault(row => row.Id == game);
    }

    private void Refresh()
    {
        var view = _workspace.View;
        var selected = Selected?.Id;
        var words = Filter.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool Matches(LibraryEntry entry) => words.All(word => entry.Title.Contains(word, StringComparison.CurrentCultureIgnoreCase));

        var placed = view.Backlog.Select(placement => view[placement.GameId]).ToList();
        var pinned = placed.Where(entry => entry.Backlog.IsPinned).ToList();
        var calculated = placed.Where(entry => !entry.Backlog.IsPinned).ToList();
        var removed = view.RemovedFromBacklog.OrderBy(entry => entry.Title, StringComparer.CurrentCultureIgnoreCase).ToList();

        var rows = new List<BacklogRowViewModel>();
        void AddSection(IEnumerable<LibraryEntry> entries, BacklogSection section, string header)
        {
            var first = true;
            foreach (var entry in entries.Where(Matches))
            {
                rows.Add(new BacklogRowViewModel(_workspace, entry, section, pinned.Count, first ? header : null));
                first = false;
            }
        }

        AddSection(pinned, BacklogSection.Pinned, $"Pinned · {pinned.Count}");
        AddSection(calculated, BacklogSection.Calculated, pinned.Count > 0 ? "Then, by score" : "By score");
        if (ShowRemoved)
            AddSection(removed, BacklogSection.Removed, $"Removed · {removed.Count}");

        Rows = rows;
        Top = words.Length == 0 && placed.Count > 0 ? rows[0] : null;
        Selected = selected is { } id ? rows.FirstOrDefault(row => row.Id == id) : null;
        Summary = pinned.Count > 0
            ? $"{Presentation.Count(placed.Count, "game")} · {pinned.Count:N0} pinned"
            : Presentation.Count(placed.Count, "game");
        HasRemoved = removed.Count > 0;
        RemovedLabel = $"Show {Presentation.Count(removed.Count, "removed game")}";
    }
}
