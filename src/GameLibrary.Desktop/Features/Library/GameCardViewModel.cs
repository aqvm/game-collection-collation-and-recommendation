using CommunityToolkit.Mvvm.ComponentModel;
using GameLibrary.Application.Library;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>
/// One cover in the grid. Cards are kept per game across refreshes, so a card's view (and its decoded cover)
/// survives filtering and curation; only the facts that changed raise notifications.
/// </summary>
internal sealed partial class GameCardViewModel : ObservableObject
{
    public GameCardViewModel(LibraryEntry entry, string? coverPath, DateTimeOffset now)
    {
        Id = entry.Id;
        Entry = entry;
        Update(entry, coverPath, now);
    }

    public GameId Id { get; }

    public LibraryEntry Entry { get; private set; }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Caption { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial LifecycleState State { get; private set; }

    [ObservableProperty]
    public partial string StateName { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string? CoverPath { get; private set; }

    [ObservableProperty]
    public partial uint? Accent { get; private set; }

    [ObservableProperty]
    public partial bool IsPinned { get; private set; }

    [ObservableProperty]
    public partial bool HasSuggestion { get; private set; }

    [ObservableProperty]
    public partial bool HasMissingDlc { get; private set; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public void Update(LibraryEntry entry, string? coverPath, DateTimeOffset now)
    {
        Entry = entry;
        Title = entry.Title;
        Caption = Presentation.PlayFacts(entry.PlaytimeMinutes, entry.LastPlayedAt, now, compact: true);
        State = entry.Game.State;
        StateName = Presentation.Name(entry.Game.State);
        CoverPath = coverPath;
        Accent = entry.Artwork?.AccentArgb;
        IsPinned = entry.Backlog.IsPinned && !entry.Game.IsExcluded;
        HasSuggestion = entry.Suggestion is not null;
        HasMissingDlc = entry.HasMissingDlc;
    }
}
