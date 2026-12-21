using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Home;

/// <summary>One of the games an insight is about, which opens it in the library.</summary>
internal sealed record HomeGameViewModel(GameId Id, string Title, string? CoverPath, uint? Accent, IRelayCommand Open);

/// <summary>
/// The first thing seen: one thing worth knowing about the collection, and an invitation to Tonight. It never names
/// what Tonight would pick. The insight stays put until another is asked for, or it stops being true.
/// </summary>
internal sealed partial class HomeViewModel : ObservableObject
{
    private readonly Workspace _workspace;
    private string? _key;
    private bool _entered;

    public HomeViewModel(Workspace workspace)
    {
        _workspace = workspace;
        (IsWelcome, Found) = Welcome(workspace);
        workspace.ViewChanged += _ => (IsWelcome, Found) = Welcome(workspace);
        workspace.ViewChanged += _ => Queue(Refresh);
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInsight), nameof(HasNothing))]
    public partial string Headline { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string Evidence { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<HomeGameViewModel> Games { get; private set; } = [];

    [ObservableProperty]
    public partial bool CanAskForAnother { get; private set; }

    [ObservableProperty]
    public partial string Nothing { get; private set; } = string.Empty;

    public bool HasInsight => Headline.Length > 0;

    public bool HasNothing => !HasInsight && !IsWelcome;

    /// <summary>True while the library holds nothing, when Home shows how to begin instead.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNothing), nameof(ShowsTonight))]
    public partial bool IsWelcome { get; private set; }

    public bool ShowsTonight => !IsWelcome;

    /// <summary>Which launchers are installed here, in words.</summary>
    [ObservableProperty]
    public partial string Found { get; private set; } = string.Empty;

    [RelayCommand]
    private void Connect() => _workspace.Navigate(Destination.Connections);

    [RelayCommand]
    private void RestoreBackup() => _workspace.Navigate(Destination.Settings);

    private static (bool, string) Welcome(Workspace workspace)
    {
        if (workspace.View.Entries.Count > 0) return (false, string.Empty);
        var launchers = workspace.Services.FindLaunchers();
        if (launchers.Count == 0)
            return (true, "No game launchers were found on this computer. You can still connect Steam with your account, or add games yourself.");
        var found = $"Found on this computer: {string.Join(", ", launchers.Select(launcher => launcher.Name))}. Nothing of theirs has been read.";
        var others = launchers.Where(launcher => !launcher.CanConnect).Select(launcher => launcher.Name).ToList();
        return (true, others.Count == 0 ? found : $"{found} Connecting {string.Join(" and ", others)} is not supported yet, so add those games by hand or import them.");
    }

    /// <summary>The work of choosing under way, so that two changes never choose at once.</summary>
    internal Task Pending { get; private set; } = Task.CompletedTask;

    /// <summary>The page is being shown. The first time, choose what to say; later, keep saying it.</summary>
    public void Enter()
    {
        if (_entered) return;
        _entered = true;
        Queue(ChooseAsync);
    }

    [RelayCommand]
    private Task Another()
    {
        Queue(ChooseAsync);
        return Pending;
    }

    [RelayCommand]
    private void GoTonight() => _workspace.Navigate(Destination.Tonight);

    private void Queue(Func<Task> work)
    {
        var earlier = Pending;
        Pending = RunAsync();

        async Task RunAsync()
        {
            await earlier;
            await _workspace.TryAsync(work);
        }
    }

    private async Task ChooseAsync()
    {
        var view = _workspace.View;
        Show(await Task.Run(() => _workspace.Services.Insights.NextAsync(view)), view);
    }

    /// <summary>Says the same thing with today's numbers, or something else once it is no longer so.</summary>
    private async Task Refresh()
    {
        if (!_entered) return;
        var view = _workspace.View;
        if (_key is { } key && _workspace.Services.Insights.Observe(view).FirstOrDefault(insight => insight.Key == key) is { } current)
            Show(current, view);
        else
            await ChooseAsync();
    }

    private void Show(Insight? insight, LibraryView view)
    {
        _key = insight?.Key;
        Headline = insight?.Headline ?? string.Empty;
        Evidence = insight?.Evidence ?? string.Empty;
        CanAskForAnother = insight is not null && _workspace.Services.Insights.Observe(view).Count > 1;
        Nothing = view.Active.Any()
            ? "Nothing to say about your library yet. It takes a little play history first."
            : "Your library is empty. Connect Steam or add games in Connections to begin.";

        HomeGameViewModel[] games =
        [
            .. (insight?.Games ?? []).Select(view.Find).OfType<LibraryEntry>().Select(entry => new HomeGameViewModel(
                entry.Id, entry.Title, _workspace.Services.Artwork.PathFor(entry), entry.Artwork?.AccentArgb,
                new RelayCommand(() => _workspace.Navigate(Destination.Library, entry.Id)))),
        ];
        // The same games keep their covers, rather than blinking out and back.
        if (!games.Select(game => (game.Id, game.Title, game.CoverPath)).SequenceEqual(Games.Select(game => (game.Id, game.Title, game.CoverPath))))
            Games = games;
    }
}
