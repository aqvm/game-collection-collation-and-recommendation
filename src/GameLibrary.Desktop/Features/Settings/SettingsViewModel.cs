using System.Diagnostics;
using System.Reflection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Ports;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Shell;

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

/// <summary>Preferences, storage, and an honest account of where the library's data lives.</summary>
internal sealed partial class SettingsViewModel : ObservableObject
{
    private readonly Workspace _workspace;

    public SettingsViewModel(Workspace workspace)
    {
        _workspace = workspace;
        MotionOptions =
        [
            new(MotionPreference.System, "Follow Windows", "Use the animation setting in Windows.", ChooseMotionAsync),
            new(MotionPreference.Reduced, "Reduce motion", "Changes appear instantly, without animation.", ChooseMotionAsync),
            new(MotionPreference.Full, "Full motion", "Gentle transitions, even if Windows turns them off.", ChooseMotionAsync),
        ];
        foreach (var option in MotionOptions)
            option.IsSelected = option.Preference == Motion.Preference;
        Refresh();
    }

    public IReadOnlyList<MotionOptionViewModel> MotionOptions { get; }

    public string DataFolder => _workspace.Services.Profile.Directory;

    public bool IsSandbox => _workspace.Services.Profile.IsSandbox;

    public string Version { get; } = typeof(SettingsViewModel).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "dev";

    public string SchemaVersion => $"Library format {_workspace.Services.Migration.ToVersion}";

    [ObservableProperty]
    public partial string CoverCache { get; private set; } = string.Empty;

    public void Refresh() => CoverCache = Presentation.Bytes(_workspace.Services.Artwork.CacheSizeInBytes);

    private async Task ChooseMotionAsync(MotionOptionViewModel option)
    {
        foreach (var candidate in MotionOptions)
            candidate.IsSelected = ReferenceEquals(candidate, option);
        Motion.Preference = option.Preference;
        await _workspace.TryAsync(() => _workspace.Services.Settings.SaveAsync(new AppSettings(option.Preference), CancellationToken.None));
    }

    [RelayCommand]
    private async Task ClearCoverCache()
    {
        if (!await _workspace.Dialogs.ConfirmAsync("Clear cached covers?", "Cover images are deleted from this computer and downloaded again as needed. Your library is not affected.", "Clear covers"))
            return;
        await _workspace.TryAsync(() => Task.Run(() => _workspace.Services.Artwork.ClearCacheAsync()), "Cached covers cleared.");
        Refresh();
    }

    [RelayCommand]
    private void FetchCovers() => _ = _workspace.Services.Artwork.FetchMissingAsync();

    [RelayCommand]
    private void OpenDataFolder()
    {
        if (OperatingSystem.IsWindows())
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{DataFolder}\"") { UseShellExecute = true });
    }
}
