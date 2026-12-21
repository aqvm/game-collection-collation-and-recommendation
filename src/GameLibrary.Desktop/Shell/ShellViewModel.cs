using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Composition;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Charts;
using GameLibrary.Desktop.Features.Home;
using GameLibrary.Desktop.Features.Backlog;
using GameLibrary.Desktop.Features.Connections;
using GameLibrary.Desktop.Features.Identity;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Features.Settings;
using GameLibrary.Desktop.Features.Tags;
using GameLibrary.Desktop.Features.Tonight;
using GameLibrary.Domain;
using GameLibrary.Infrastructure;
using GameLibrary.Infrastructure.Backup;

namespace GameLibrary.Desktop.Shell;

/// <summary>An entry in the sidebar.</summary>
internal sealed partial class NavItemViewModel(Destination page, string label, Avalonia.Media.Geometry icon, string shortcut) : ObservableObject
{
    public Destination Page { get; } = page;

    public string Label { get; } = label;

    public Avalonia.Media.Geometry Icon { get; } = icon;

    public string Shortcut { get; } = shortcut;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>A count worth the person's attention, such as duplicates awaiting a decision.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial int Badge { get; set; }

    public bool HasBadge => Badge > 0;
}

/// <summary>
/// The window's model: opening the library, the sidebar, the current page, and the shared surfaces
/// (notifications, dialogs, background activity) that sit above every page.
/// </summary>
internal sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    private readonly LibraryProfile _profile;
    private readonly AppOptions _options;
    private AppServices? _services;

    public ShellViewModel(LibraryProfile profile, AppOptions? options = null)
    {
        (_profile, _options) = (profile, options ?? new AppOptions());
        Navigation =
        [
            new(Destination.Home, "Home", Icons.Home, "Ctrl+0"),
            new(Destination.Tonight, "Tonight", Icons.Moon, "Ctrl+1"),
            new(Destination.Library, "Library", Icons.Library, "Ctrl+2"),
            new(Destination.Backlog, "Backlog", Icons.Backlog, "Ctrl+3"),
            new(Destination.Duplicates, "Duplicates", Icons.Duplicates, "Ctrl+4"),
            new(Destination.Connections, "Connections", Icons.Connections, "Ctrl+5"),
            new(Destination.Tags, "Tags", Icons.Tag, "Ctrl+6"),
            new(Destination.Charts, "Charts", Icons.Charts, "Ctrl+8"),
            new(Destination.Settings, "Settings", Icons.Settings, "Ctrl+7"),
        ];
    }

    public IReadOnlyList<NavItemViewModel> Navigation { get; }

    /// <summary>Notifications and dialogs exist before the library opens, so the window can bind to them at once.</summary>
    public Notifications Notifications { get; } = new();

    public DialogHost Dialogs { get; } = new();

    public bool IsSandbox => _profile.IsSandbox;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading))]
    public partial bool IsReady { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLoading), nameof(HasStartupError))]
    public partial string? StartupError { get; private set; }

    public bool IsLoading => !IsReady && StartupError is null;

    public bool HasStartupError => StartupError is not null;

    [ObservableProperty]
    public partial Workspace? Workspace { get; private set; }

    [ObservableProperty]
    public partial ActivityViewModel? Activity { get; private set; }

    [ObservableProperty]
    public partial object? CurrentPage { get; private set; }

    [ObservableProperty]
    public partial string LibrarySummary { get; private set; } = string.Empty;

    public HomeViewModel? Home { get; private set; }

    public ChartsViewModel? Charts { get; private set; }

    public TonightViewModel? Tonight { get; private set; }

    public LibraryViewModel? Library { get; private set; }

    public BacklogViewModel? Backlog { get; private set; }

    public DuplicatesViewModel? Duplicates { get; private set; }

    public ConnectionsViewModel? Connections { get; private set; }

    public TagsViewModel? Tags { get; private set; }

    public SettingsViewModel? Settings { get; private set; }

    public AppServices? Services => _services;

    /// <summary>Opens (and if needed migrates) the library. Never contacts any platform.</summary>
    public async Task OpenAsync()
    {
        try
        {
            _services = await AppServices.OpenAsync(_profile, _options);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            StartupError = exception.Message;
            return;
        }

        var saved = _options.InitialSettings ?? await _services.Settings.LoadAsync(CancellationToken.None);
        Motion.Configure(saved with { Tune = Songbook.AtStartup(saved, Random.Shared) });
        _services.Crashes.Enabled = saved.CrashReports;
        var workspace = new Workspace(_services, Notifications, Dialogs);
        Workspace = workspace;
        Activity = new ActivityViewModel(_services.Activity, _services.Time);
        Home = new HomeViewModel(workspace);
        Charts = new ChartsViewModel(workspace);
        Tonight = new TonightViewModel(workspace);
        Library = new LibraryViewModel(workspace);
        Backlog = new BacklogViewModel(workspace);
        Duplicates = new DuplicatesViewModel(workspace);
        Connections = new ConnectionsViewModel(workspace);
        Tags = new TagsViewModel(workspace);
        Settings = new SettingsViewModel(workspace, saved);
        workspace.ViewChanged += OnViewChanged;
        workspace.NavigationRequested += (page, game) => Show(page, game);
        workspace.TagRequested += OpenTag;
        OnViewChanged(workspace.View);

        Show(_options.StartPage);
        IsReady = true;

        if (_services.Migration is { Migrated: true, FromVersion: > 0 } migration)
            workspace.Notifications.Show(
                migration.BackupPath is null
                    ? "Your library was upgraded to the new format."
                    : "Your library was upgraded to the new format. A backup of the old one was kept.",
                ToastKind.Info);

        if (_services.Pending.Outcome == PendingOutcome.Restored)
            workspace.Notifications.Show("Your backup is restored. The library it replaced is in the backups folder.", ToastKind.Success);
        else if (_services.Pending.Outcome == PendingOutcome.Erased)
            workspace.Notifications.Show("Everything Game Library had stored was deleted.", ToastKind.Success);
        else if (_services.Pending.Problem is { } problem)
            workspace.Notifications.Show(problem, ToastKind.Error);
        if (_services.Crashes.TakeUnseen())
            workspace.Notifications.Show("Game Library closed unexpectedly last time. A report was kept on this computer; see Help on the Settings page.", ToastKind.Info);

        _ = Connections.LoadAsync();
    }

    /// <summary>Starts work that should wait until the window is interactive, such as fetching missing covers.</summary>
    public void StartBackgroundWork()
    {
        if (_services is not { Profile.IsSandbox: false } services)
            return;
        // Covers first, since they are seen at once; then research, which is slow and polite by design.
        var covers = services.Options.FetchArtworkInBackground ? services.Artwork.FetchMissingAsync() : Task.CompletedTask;
        // DLC last: it asks Steam's store about one game at a time and can take the longest.
        var research = services.Options.ResearchInBackground
            ? covers.ContinueWith(_ => services.Research.RunAsync(), TaskScheduler.Default).Unwrap()
            : covers;
        if (services.Options.DlcInBackground)
            _ = research.ContinueWith(_ => services.Dlc.RefreshAllAsync(), TaskScheduler.Default);
    }

    [RelayCommand]
    private void Navigate(Destination page) => Show(page);

    [RelayCommand]
    private Task Undo() => Workspace?.UndoLatestAsync() ?? Task.CompletedTask;

    internal static Cue PageSound(Destination page) => page switch
    {
        Destination.Home => Cue.Home,
        Destination.Tonight => Cue.Tonight,
        Destination.Library => Cue.Library,
        Destination.Backlog => Cue.Backlog,
        Destination.Duplicates => Cue.Duplicates,
        Destination.Connections => Cue.Connections,
        Destination.Tags => Cue.Tags,
        Destination.Charts => Cue.Charts,
        Destination.Settings => Cue.Settings,
        _ => throw new ArgumentOutOfRangeException(nameof(page)),
    };

    public void Show(Destination page, GameId? game = null)
    {
        if (!IsReady && Library is null)
            return;
        if (IsReady) Sound.Play(PageSound(page));
        Tags!.IsShown = page == Destination.Tags;
        foreach (var item in Navigation)
            item.IsSelected = item.Page == page;
        CurrentPage = page switch
        {
            Destination.Home => Home,
            Destination.Tonight => Tonight,
            Destination.Library => Library,
            Destination.Backlog => Backlog,
            Destination.Duplicates => Duplicates,
            Destination.Connections => Connections,
            Destination.Tags => Tags,
            Destination.Charts => Charts,
            _ => Settings,
        };
        if (page == Destination.Library && game is { } shown)
            Library!.Reveal(shown);
        if (page == Destination.Backlog && game is { } highlighted)
            Backlog!.Highlight(highlighted);
        if (page == Destination.Home)
            Home!.Enter();
        if (page == Destination.Tonight)
            Tonight!.Enter();
        if (page == Destination.Charts)
            Charts!.Enter();
        if (page == Destination.Tags)
            Tags.Enter();
        if (page == Destination.Settings)
            Settings!.Refresh();
    }

    /// <summary>Opens a tag from wherever it was noticed, so the person can go straight back there.</summary>
    private void OpenTag(string tag)
    {
        var from = Navigation.FirstOrDefault(item => item.IsSelected)?.Page;
        Show(Destination.Tags);
        Tags!.Open(tag, from == Destination.Tags ? null : from);
    }

    private void OnViewChanged(LibraryView view)
    {
        Navigation.Single(item => item.Page == Destination.Duplicates).Badge = view.IdentityCandidates.Count;
        var active = view.Active.Count();
        LibrarySummary = Presentation.Count(active, "game");
    }

    public void Dispose()
    {
        if (_services is not null)
            _ = _services.DisposeAsync().AsTask();
    }
}
