using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Activity;
using GameLibrary.Application.Artwork;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Support;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Settings;

internal sealed partial class MotionOptionViewModel(MotionPreference preference, string label, string detail, Func<MotionOptionViewModel, Task> choose) : ObservableObject
{
    [RelayCommand]
    private Task Choose() => choose(this);

    public MotionPreference Preference { get; } = preference;

    public string Label { get; } = label;

    public string Detail { get; } = detail;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}

/// <summary>A game the person never wants recommended, and the way to change their mind.</summary>
internal sealed partial class NeverRecommendedViewModel(Workspace workspace, GameId game, string title)
{
    public string Title { get; } = title;

    [RelayCommand]
    private Task Allow() => workspace.RunAsync(token => workspace.Services.Recommendations.SetNeverAsync(game, false, token));
}

/// <summary>Preferences, storage, and an honest account of where the library's data lives.</summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    public SettingsViewModel(Workspace workspace, AppSettings saved)
    {
        _workspace = workspace;
        Support = new SupportViewModel(workspace, Version);
        _crashReports = saved.CrashReports;
        _level = Motion.Level;
        _volume = Sound.Volume;
        _song = Songbook.Find(Sound.Tune);
        _manual = saved.Tune;
        _randomizeTune = saved.RandomizeTune;
        _soundEnabled = Sound.Enabled;
        MotionOptions =
        [
            new(MotionPreference.System, "Follow Windows", "Use the animation setting in Windows.", ChooseMotionAsync),
            new(MotionPreference.Reduced, "Reduce motion", "Changes appear instantly, without animation.", ChooseMotionAsync),
            new(MotionPreference.Full, "Full motion", "Use the selected Juice level even when Windows animations are off.", ChooseMotionAsync),
        ];
        foreach (var option in MotionOptions)
            option.IsSelected = option.Preference == Motion.Preference;
        // Cover fetching may also start on its own after launch, so the card follows the activity, not the button.
        workspace.Services.Activity.Changed += OnActivityChanged;
        workspace.ViewChanged += _ => ListNeverRecommended();
        ListNeverRecommended();
        Refresh();
    }

    public IReadOnlyList<MotionOptionViewModel> MotionOptions { get; }

    public SupportViewModel Support { get; }

    private bool _crashReports;
    public bool CrashReports
    {
        get => _crashReports;
        set
        {
            if (!SetProperty(ref _crashReports, value)) return;
            _workspace.Services.Crashes.Enabled = value;
            _ = SaveAsync();
        }
    }

    private HoverTune _manual;
    private bool _randomizeTune;
    public bool RandomizeTune
    {
        get => _randomizeTune;
        set
        {
            if (!SetProperty(ref _randomizeTune, value)) return;
            if (!value) SetProperty(ref _song, Songbook.Find(_manual), nameof(Song));
            _ = SaveAsync();
        }
    }

    private Song _song;
    public Song Song
    {
        get => _song;
        set
        {
            if (value == null || !SetProperty(ref _song, value)) return;
            _manual = value.Id;
            _ = SaveAsync();
            value.Play(0);
        }
    }

    private JuiceLevel _level;
    private double _volume;
    private bool _soundEnabled;
    private Task _pending = Task.CompletedTask;
    public static IReadOnlyList<JuiceLevel> Levels { get; } = Enum.GetValues<JuiceLevel>();

    public JuiceLevel Level
    {
        get => _level;
        set
        {
            if (!SetProperty(ref _level, value)) return;
            OnPropertyChanged(nameof(Description));
            _ = SaveAsync();
            Sound.Play(Cue.Deal);
        }
    }

    public string Description => Level switch
    {
        JuiceLevel.Reduced => "Still cards and instant changes.",
        JuiceLevel.Standard => "A light touch, a little sparkle and a quick shuffle.",
        JuiceLevel.Unrestrained => "Big springs, swirling cards and showers of light.",
        _ => "The deck has achieved sentience. Expect mayhem. Ctrl+7 brings you back here.",
    };

    public bool SoundEnabled
    {
        get => _soundEnabled;
        set
        {
            if (!SetProperty(ref _soundEnabled, value)) return;
            _ = SaveAsync();
            Sound.Play(Cue.Accept);
        }
    }

    public double Volume
    {
        get => _volume;
        set
        {
            if (SetProperty(ref _volume, Math.Clamp(Math.Round(value), 0, 100)))
                _ = SaveAsync();
        }
    }

    internal Task Pending => _pending;

    private Task SaveAsync()
    {
        // Volume and Juice changes must not turn this session's random draw into a permanent pick.
        var next = new AppSettings(Motion.Preference, Level, SoundEnabled, (int)Volume, _manual, RandomizeTune, CrashReports);
        Motion.Configure(next with { Tune = Song.Id });
        return _pending = WriteAsync(_pending, next);
    }

    private async Task WriteAsync(Task previous, AppSettings next)
    {
        await previous;
        await _workspace.TryAsync(() => _workspace.Services.Settings.SaveAsync(next, CancellationToken.None));
    }

    public string DataFolder => _workspace.Services.Profile.Directory;

    public bool IsSandbox => _workspace.Services.Profile.IsSandbox;

    public string Version { get; } = AppVersion.Current;

    public string SchemaVersion => $"Library format {_workspace.Services.Migration.ToVersion}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNeverRecommended))]
    public partial IReadOnlyList<NeverRecommendedViewModel> NeverRecommended { get; private set; } = [];

    public bool HasNeverRecommended => NeverRecommended.Count > 0;

    [ObservableProperty]
    public partial string CoverCache { get; private set; } = string.Empty;

    /// <summary>True while covers are downloading, from this button or from the fetch that follows launch.</summary>
    [ObservableProperty]
    public partial bool IsFetchingCovers { get; private set; }

    /// <summary>What the last or current cover fetch is doing, in words: progress while running, then its outcome.</summary>
    [ObservableProperty]
    public partial string? CoverStatus { get; private set; }

    [ObservableProperty]
    public partial bool CoverStatusFailed { get; private set; }

    /// <summary>Between 0 and 100 while the amount of work is known; null while still finding out.</summary>
    [ObservableProperty]
    public partial double? CoverProgress { get; private set; }

    public void Refresh() => CoverCache = Presentation.Bytes(_workspace.Services.Artwork.CacheSizeInBytes);

    private void ListNeverRecommended() => NeverRecommended =
    [
        .. _workspace.View.Active
            .Where(entry => _workspace.View.Feedback.GetValueOrDefault(entry.Id) is { NeverRecommend: true })
            .Select(entry => new NeverRecommendedViewModel(_workspace, entry.Id, entry.Title)),
    ];

    private void OnActivityChanged(ActivityStatus status)
    {
        if (status.Kind != ArtworkService.FetchKind) return;
        IsFetchingCovers = status.IsRunning;
        CoverProgress = status.Fraction * 100;
        CoverStatusFailed = status.State == ActivityState.Failed;
        CoverStatus = status.IsRunning
            ? status.Total is > 0 ? $"Downloading {status.Completed:N0} of {status.Total:N0} covers…" : "Looking for missing covers…"
            : status.State == ActivityState.Cancelled ? "Stopped. Covers already downloaded are kept." : status.Detail;
        if (!status.IsRunning) Refresh();
    }

    private async Task ChooseMotionAsync(MotionOptionViewModel option)
    {
        foreach (var candidate in MotionOptions)
            candidate.IsSelected = ReferenceEquals(candidate, option);
        Motion.Preference = option.Preference;
        await SaveAsync();
    }

    [RelayCommand]
    private async Task ClearCoverCache()
    {
        if (!await _workspace.Dialogs.ConfirmAsync("Clear cached covers?", "Cover images are deleted from this computer and downloaded again as needed. Your library is not affected.", "Clear covers"))
            return;
        await _workspace.TryAsync(() => Task.Run(() => _workspace.Services.Artwork.ClearCacheAsync()), "Cached covers cleared.");
        Refresh();
    }

    [RelayCommand(CanExecute = nameof(CanFetchCovers))]
    private async Task FetchCovers()
    {
        var status = await _workspace.Services.Artwork.FetchMissingAsync();
        var outcome = status.Detail ?? "Cover art is up to date.";
        if (status.State == ActivityState.Failed) _workspace.Notifications.Show(outcome, ToastKind.Error);
        else if (status.State == ActivityState.Completed) _workspace.Notifications.Show(outcome, ToastKind.Success);
    }

    private bool CanFetchCovers() => !IsFetchingCovers;

    partial void OnIsFetchingCoversChanged(bool value) => FetchCoversCommand.NotifyCanExecuteChanged();

    [RelayCommand]
    private void OpenDataFolder()
    {
        if (OperatingSystem.IsWindows())
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });
    }
}
