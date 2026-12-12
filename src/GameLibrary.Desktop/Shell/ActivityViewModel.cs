using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Activity;

namespace GameLibrary.Desktop.Shell;

/// <summary>One background activity as the status bar and its history show it.</summary>
internal sealed partial class ActivityItemViewModel(ActivityStatus status, ActivityCenter center, DateTimeOffset now) : ObservableObject
{
    public ActivityStatus Status { get; } = status;

    public string Title => Status.Title;

    public string Line => Status.IsRunning
        ? Status.Detail is { Length: > 0 } detail ? $"{Status.Phase} · {detail}" : Status.Phase
        : Status.Detail is { Length: > 0 } outcome ? outcome : Status.Phase;

    public string When => Status.IsRunning ? "Now" : Presentation.Recently(Status.UpdatedAt, now);

    public bool IsRunning => Status.IsRunning;

    public bool HasProgress => Status.Fraction is not null;

    public double Progress => (Status.Fraction ?? 0) * 100;

    public bool Failed => Status.State == ActivityState.Failed;

    [RelayCommand]
    private void Cancel() => center.Cancel(Status.Id);
}

/// <summary>
/// The status bar: what is happening in the background right now, and a short history of what happened.
/// Background work never blocks the page; this is where it is visible.
/// </summary>
internal sealed partial class ActivityViewModel : ObservableObject
{
    private readonly ActivityCenter _center;
    private readonly TimeProvider _time;

    public ActivityViewModel(ActivityCenter center, TimeProvider time)
    {
        (_center, _time) = (center, time);
        center.Changed += OnChanged;
    }

    /// <summary>The activity the bar is showing: the latest running one, else the latest finished one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCurrent))]
    public partial ActivityItemViewModel? Current { get; private set; }

    public bool HasCurrent => Current is not null;

    public ObservableCollection<ActivityItemViewModel> History { get; } = [];

    [ObservableProperty]
    public partial bool IsHistoryOpen { get; set; }

    [RelayCommand]
    private void ToggleHistory() => IsHistoryOpen = !IsHistoryOpen;

    private void OnChanged(ActivityStatus status)
    {
        var now = _time.GetUtcNow();
        var history = _center.History;
        History.Clear();
        foreach (var item in history.OrderByDescending(item => item.StartedAt))
            History.Add(new ActivityItemViewModel(item, _center, now));
        Current = History.FirstOrDefault(item => item.IsRunning) ?? new ActivityItemViewModel(status, _center, now);
    }
}
