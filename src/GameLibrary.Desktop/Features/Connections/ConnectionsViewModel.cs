using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Dlc;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Import;
using GameLibrary.Application.Ports;
using GameLibrary.Application.Research;
using GameLibrary.Application.Steam;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Connections;

internal sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

internal sealed record DisconnectChoice(bool RemoveKey, bool RemoveData);

/// <summary>Asks how thoroughly to disconnect Steam.</summary>
internal sealed partial class DisconnectDialogViewModel() : DialogViewModel<DisconnectChoice>("Disconnect Steam")
{
    [ObservableProperty]
    public partial bool RemoveKey { get; set; } = true;

    [ObservableProperty]
    public partial bool RemoveData { get; set; }

    [RelayCommand]
    private void Confirm() => Close(new DisconnectChoice(RemoveKey, RemoveData));
}

/// <summary>One line of an import preview.</summary>
internal sealed record ImportLine(string Record, string Title, string Action, string Message, bool IsProblem);

/// <summary>
/// Where games come from: Steam (connected and synced on request), single games added by hand, and
/// JSON imports for everything else. Every import is previewed before anything is written.
/// </summary>
internal sealed partial class ConnectionsViewModel : ObservableObject
{
    private static readonly Color SteamBlue = Color.Parse("#66C0F4");
    private readonly Workspace _workspace;
    private ImportPreview? _preview;

    public ConnectionsViewModel(Workspace workspace)
    {
        _workspace = workspace;
        Launchers = new LauncherImportViewModel(workspace);
        workspace.Services.Activity.Changed += OnActivity;
        ManualState = States[0];
        ManualOwnership = Ownerships[0];
    }

    // ---- Steam ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSetup), nameof(SetupTitle), nameof(KeyPlaceholder))]
    public partial SteamStatus? Steam { get; private set; }

    [ObservableProperty]
    public partial string SteamHeadline { get; private set; } = "Checking…";

    [ObservableProperty]
    public partial string SteamDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool SteamHealthy { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSetup))]
    public partial bool IsEditingSteam { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SyncCommand))]
    public partial bool IsSyncing { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectSteamCommand))]
    public partial string Profile { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectSteamCommand))]
    public partial string ApiKey { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectSteamCommand))]
    public partial bool AcceptedTerms { get; set; }

    [ObservableProperty]
    public partial string? SetupError { get; private set; }

    public LauncherImportViewModel Launchers { get; }

    public bool IsSteamConnected => Steam?.IsConnected == true;

    public bool ShowSetup => !IsSteamConnected || IsEditingSteam;

    public string SetupTitle => Steam?.Connection is null ? "Connect Steam" : "Update the Steam connection";

    public string KeyPlaceholder => Steam?.HasSavedKey == true ? "Leave empty to keep the saved key" : "Paste your Steam Web API key";

    public async Task LoadAsync()
    {
        var status = await _workspace.Services.Steam.GetStatusAsync();
        Steam = status;
        OnPropertyChanged(nameof(IsSteamConnected));
        IsSyncing = _workspace.Services.Activity.IsRunning(SteamService.SyncKind);
        if (status.Connection is { } connection && Profile.Length == 0)
            Profile = connection.ProfileInput;

        var now = _workspace.Now;
        (SteamHeadline, SteamDetail, SteamHealthy) = status switch
        {
            { IsConnected: false, Connection: not null } => ("The saved key is missing", "Paste your API key again to resume syncing.", false),
            { IsConnected: false } => ("Not connected", "Connect to bring in every game you own on Steam, with playtime and achievements.", false),
            { LastSync: null } => ("Connected", "Not synced yet. Sync to bring in your games.", true),
            { LastSync: { Health: ConnectionHealth.Failing } failed } => ($"Last sync failed {Presentation.Recently(failed.CompletedAt, now)}", failed.Summary, false),
            { LastSync: { } synced } => ($"Synced {Presentation.Recently(synced.CompletedAt, now)}", synced.Summary, true),
        };
        await LoadIgdbAsync();
    }

    private bool CanConnect() => AcceptedTerms && Profile.Trim().Length > 0 && (ApiKey.Trim().Length > 0 || Steam?.HasSavedKey == true);

    [RelayCommand(CanExecute = nameof(CanConnect))]
    private async Task ConnectSteam()
    {
        SetupError = null;
        try
        {
            await Task.Run(() => _workspace.Services.Steam.ConnectAsync(Profile, ApiKey));
            ApiKey = string.Empty;
            IsEditingSteam = false;
            await LoadAsync();
            _workspace.Notifications.Show("Steam is connected. Syncing your library now.", ToastKind.Success);
            _workspace.Mark(new Moment(MomentKind.Connected, "Steam connected", SteamBlue));
            await Sync();
        }
        catch (SteamKeyRejectedException)
        {
            SetupError = "Steam rejected that API key. Check that you copied the whole key.";
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException)
        {
            SetupError = Workspace.Friendly(exception);
        }
    }

    [RelayCommand]
    private void EditSteam() => IsEditingSteam = true;

    [RelayCommand]
    private void CancelEditSteam()
    {
        IsEditingSteam = false;
        ApiKey = string.Empty;
        SetupError = null;
    }

    private bool CanSync() => !IsSyncing;

    [RelayCommand(CanExecute = nameof(CanSync))]
    private async Task Sync()
    {
        IsSyncing = true;
        var first = Steam?.LastSync is null;
        var before = _workspace.View.Entries.Count;
        var result = await _workspace.Services.Steam.SyncAsync();
        if (result.State == ActivityState.Failed)
            _workspace.Notifications.Show(result.Detail ?? "The sync failed.", ToastKind.Error);
        else if (result.State == ActivityState.Completed)
        {
            // Asked for by the person, so arriving games get their moment. A sync with nothing new stays quiet.
            var arrived = Math.Max(0, _workspace.View.Entries.Count - before);
            _workspace.Notifications.Show(arrived switch
            {
                0 => "Steam sync finished. Nothing new.",
                1 => "Steam sync finished. 1 new game.",
                _ => $"Steam sync finished. {arrived:N0} new games.",
            }, ToastKind.Success);
            if (arrived > 0)
                _workspace.Mark(new Moment(MomentKind.Arrival, first ? "{0} games arrived from Steam" : arrived == 1 ? "{0} new game" : "{0} new games", SteamBlue, arrived));
        }
    }

    [RelayCommand]
    private void CancelSync()
    {
        if (_workspace.Services.Activity.History.FirstOrDefault(item => item.Kind == SteamService.SyncKind && item.IsRunning) is { } running)
            _workspace.Services.Activity.Cancel(running.Id);
    }

    [RelayCommand]
    private async Task Disconnect()
    {
        var choice = await _workspace.Dialogs.ShowAsync(new DisconnectDialogViewModel());
        if (choice is null)
            return;
        await _workspace.TryAsync(() => Task.Run(async () =>
        {
            // A DLC round under way would put back what is about to be removed.
            await _workspace.Services.Activity.StopAsync(DlcService.Kind);
            await _workspace.Services.Steam.DisconnectAsync(choice.RemoveKey, choice.RemoveData);
        }), "Steam is disconnected.");
        await LoadAsync();
    }

    private void OnActivity(ActivityStatus status)
    {
        if (status.Kind != SteamService.SyncKind)
            return;
        IsSyncing = status.IsRunning;
        if (!status.IsRunning)
            _ = LoadAsync();
    }

    // ---- IGDB ----

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIgdbConnected), nameof(ShowIgdbSetup))]
    public partial IgdbStatus? Igdb { get; private set; }

    public bool IsIgdbConnected => Igdb?.IsConnected == true;

    public bool ShowIgdbSetup => !IsIgdbConnected;

    [ObservableProperty]
    public partial string IgdbHeadline { get; private set; } = "Checking…";

    [ObservableProperty]
    public partial string IgdbDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectIgdbCommand))]
    public partial string IgdbClientId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectIgdbCommand))]
    public partial string IgdbSecret { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectIgdbCommand))]
    public partial bool AcceptedIgdbTerms { get; set; }

    [ObservableProperty]
    public partial string? IgdbError { get; private set; }

    public async Task LoadIgdbAsync()
    {
        var status = await _workspace.Services.Igdb.GetStatusAsync();
        Igdb = status;
        (IgdbHeadline, IgdbDetail) = status.IsConnected
            ? ($"Connected with client ID {status.ClientIdHint}",
                status.GamesDescribed == 0
                    ? "IGDB will be asked about your games in the next round of research."
                    : $"IGDB has described {Presentation.Count(status.GamesDescribed, "game")}, including how long they take to finish.")
            : ("Not connected", "Optional. IGDB adds genres, themes and how long games take to finish, which the other sources cannot tell. It needs your own free Twitch developer application.");
    }

    private bool CanConnectIgdb() => AcceptedIgdbTerms && IgdbClientId.Trim().Length > 0 && IgdbSecret.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanConnectIgdb))]
    private async Task ConnectIgdb()
    {
        IgdbError = null;
        try
        {
            await Task.Run(() => _workspace.Services.Igdb.ConnectAsync(IgdbClientId, IgdbSecret));
            (IgdbClientId, IgdbSecret) = (string.Empty, string.Empty);
            await LoadIgdbAsync();
            _workspace.Notifications.Show("IGDB is connected. Researching your games with it now.", ToastKind.Success);
            _workspace.Mark(new Moment(MomentKind.Connected, "IGDB connected", Color.Parse("#9147FF")));
            _ = ResearchWithIgdbAsync();
        }
        catch (IgdbCredentialsRejectedException)
        {
            IgdbError = "Twitch rejected that client ID and secret. Check that the application's client type is Confidential and that you copied the whole secret.";
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or HttpRequestException or TaskCanceledException or SourceBusyException)
        {
            IgdbError = Workspace.Friendly(exception);
        }
    }

    /// <summary>A round already under way began without IGDB, so let it finish, then start one that includes it.</summary>
    private async Task ResearchWithIgdbAsync()
    {
        var research = _workspace.Services.Research;
        if (_workspace.Services.Activity.IsRunning(ResearchService.Kind))
            await research.RunAsync();
        await research.RunAsync();
        await LoadIgdbAsync();
    }

    [RelayCommand]
    private async Task DisconnectIgdb()
    {
        var wasResearching = _workspace.Services.Activity.IsRunning(ResearchService.Kind);
        await _workspace.TryAsync(() => Task.Run(() => _workspace.Services.Igdb.DisconnectAsync()), "IGDB is disconnected, and what it told us has been deleted.");
        await LoadIgdbAsync();
        // Disconnecting stops research; the other sources carry on where they were.
        if (wasResearching)
            await _workspace.Services.Research.RunAsync();
    }

    // ---- Add one game by hand ----

    public IReadOnlyList<string> PlatformSuggestions { get; } = ["GOG", "Epic Games Store", "Xbox", "PlayStation", "Nintendo Switch", "itch.io", "Humble", "Physical", "DRM-free", "Emulation"];

    public IReadOnlyList<Choice<LifecycleState>> States { get; } = [.. Presentation.States.Select(state => new Choice<LifecycleState>(state, Presentation.Name(state)))
        .OrderBy(choice => choice.Value == LifecycleState.Unknown ? 0 : 1)];

    public IReadOnlyList<Choice<OwnershipNature>> Ownerships { get; } = [.. new[] { OwnershipNature.Owned, OwnershipNature.Subscription, OwnershipNature.Free, OwnershipNature.Borrowed, OwnershipNature.Unknown }
        .Select(nature => new Choice<OwnershipNature>(nature, Presentation.Ownership(nature)))];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGameCommand))]
    public partial string ManualTitle { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddGameCommand))]
    public partial string ManualPlatform { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ManualHours { get; set; } = string.Empty;

    [ObservableProperty]
    public partial Choice<LifecycleState> ManualState { get; set; }

    [ObservableProperty]
    public partial Choice<OwnershipNature> ManualOwnership { get; set; }

    [ObservableProperty]
    public partial string ManualNote { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ManualError { get; private set; }

    private bool CanAddGame() => ManualTitle.Trim().Length > 0 && ManualPlatform.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanAddGame))]
    private async Task AddGame()
    {
        ManualError = null;
        int? minutes = null;
        if (ManualHours.Trim().Length > 0)
        {
            if (!double.TryParse(ManualHours.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out var hours) || hours < 0 || hours > 100_000)
            {
                ManualError = "Hours played should be a number, such as 12 or 3.5.";
                return;
            }

            minutes = (int)Math.Round(hours * 60);
        }

        var entry = new ManualCopyEntry(ManualTitle.Trim(), ManualPlatform.Trim(), null, ManualOwnership.Value, minutes, minutes is null ? null : "Entered by hand",
            ManualState.Value, Excluded: false, ManualNote.Trim().Length > 0 ? ManualNote.Trim() : null);
        var preview = await Task.Run(() => _workspace.Services.Import.PreviewAsync([entry]));
        if (!preview.CanCommit)
        {
            ManualError = string.Join(" ", preview.Problems.Select(problem => problem.Message));
            return;
        }

        if (await _workspace.TryAsync(() => Task.Run(() => _workspace.Services.Import.CommitAsync(preview)), $"Added “{entry.Title}” to your library."))
        {
            var added = entry.Title;
            (ManualTitle, ManualHours, ManualNote) = (string.Empty, string.Empty, string.Empty);
            ManualState = States[0];
            if (_workspace.View.Entries.FirstOrDefault(game => game.Title == added && game.Copies.Any(copy => copy.IsManual)) is { } created)
                LastAdded = created.Id;
            _workspace.FetchCovers();
            _workspace.Mark(new Moment(MomentKind.Arrival, $"“{added}” added", Palette.Accent));
        }
    }

    /// <summary>The game most recently added by hand, for a "show it" shortcut.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastAdded))]
    public partial GameId? LastAdded { get; private set; }

    public bool HasLastAdded => LastAdded is not null;

    [RelayCommand]
    private void ShowLastAdded()
    {
        if (LastAdded is { } game)
            _workspace.Navigate(Destination.Library, game);
    }

    // ---- Import JSON ----

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PreviewImportCommand))]
    public partial string ImportText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? ImportSource { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    public partial IReadOnlyList<ImportLine> PreviewLines { get; private set; } = [];

    [ObservableProperty]
    public partial string PreviewSummary { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CommitImportCommand))]
    public partial bool CanCommitImport { get; private set; }

    public bool HasPreview => PreviewLines.Count > 0;

    partial void OnImportTextChanged(string value) => ClearPreview();

    private bool CanPreview() => ImportText.Trim().Length > 0;

    [RelayCommand(CanExecute = nameof(CanPreview))]
    private async Task PreviewImport()
    {
        var preview = await Task.Run(() => _workspace.Services.Import.PreviewAsync(ImportText));
        _preview = preview;
        CanCommitImport = preview.CanCommit;
        var problems = preview.Problems.Count();
        PreviewSummary = problems > 0
            ? $"{Presentation.Count(problems, "problem")} to fix before importing. Nothing has been changed."
            : $"Ready: {preview.Creates:N0} new, {preview.Updates:N0} updated. Nothing is written until you import.";
        PreviewLines = [.. preview.Outcomes
            .OrderByDescending(outcome => outcome.Action == ImportAction.Reject)
            .ThenBy(outcome => outcome.Record)
            .Select(outcome => new ImportLine(
                outcome.Record > 0 ? $"#{outcome.Record}" : string.Empty,
                outcome.Title,
                outcome.Action switch { ImportAction.Create => "New", ImportAction.Update => "Update", _ => "Problem" },
                outcome.Message,
                outcome.Action == ImportAction.Reject))];
    }

    [RelayCommand(CanExecute = nameof(CanCommitImport))]
    private async Task CommitImport()
    {
        if (_preview is not { CanCommit: true } preview)
            return;
        ImportResult? result = null;
        if (await _workspace.TryAsync(async () => result = await Task.Run(() => _workspace.Services.Import.CommitAsync(preview))))
        {
            _workspace.Notifications.Show($"Imported {result!.Created:N0} new and {result.Updated:N0} updated.", ToastKind.Success);
            _workspace.FetchCovers();
            if (result.Created > 0)
                _workspace.Mark(new Moment(MomentKind.Arrival, result.Created == 1 ? "{0} game imported" : "{0} games imported", Palette.Accent, result.Created));
            ImportText = string.Empty;
            ImportSource = null;
        }
    }

    [RelayCommand]
    private void ClearImport()
    {
        ImportText = string.Empty;
        ImportSource = null;
    }

    /// <summary>Loads a file the person picked. Large files are refused rather than read into memory.</summary>
    public async Task LoadImportFileAsync(string name, Stream stream)
    {
        const long Limit = 16 * 1024 * 1024;
        if (stream.CanSeek && stream.Length > Limit)
        {
            _workspace.Notifications.Show("That file is larger than 16 MB, which is too large to import.", ToastKind.Error);
            return;
        }

        using var reader = new StreamReader(stream);
        ImportText = await reader.ReadToEndAsync();
        ImportSource = name;
        await PreviewImport();
    }

    private void ClearPreview()
    {
        _preview = null;
        PreviewLines = [];
        PreviewSummary = string.Empty;
        CanCommitImport = false;
    }
}
