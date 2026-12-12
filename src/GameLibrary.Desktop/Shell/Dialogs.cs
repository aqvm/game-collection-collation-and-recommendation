using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Shell;

/// <summary>Shows one modal dialog at a time over the window and hands its answer back to the caller.</summary>
internal sealed partial class DialogHost : ObservableObject
{
    [ObservableProperty]
    public partial DialogViewModel? Current { get; private set; }

    public async Task<TResult?> ShowAsync<TResult>(DialogViewModel<TResult> dialog)
    {
        Current?.Cancel();
        Current = dialog;
        try
        {
            return await dialog.Result;
        }
        finally
        {
            if (ReferenceEquals(Current, dialog))
                Current = null;
        }
    }

    public Task<bool> ConfirmAsync(string title, string message, string confirm, bool destructive = false)
        => ShowAsync(new ConfirmDialogViewModel(title, message, confirm, destructive));
}

internal abstract partial class DialogViewModel : ObservableObject
{
    protected DialogViewModel(string title) => Title = title;

    public string Title { get; }

    /// <summary>Closes the dialog without an answer (Escape, the close button, or clicking outside it).</summary>
    public abstract void Cancel();

    [RelayCommand]
    private void Dismiss() => Cancel();
}

internal abstract partial class DialogViewModel<TResult>(string title) : DialogViewModel(title)
{
    private readonly TaskCompletionSource<TResult?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<TResult?> Result => _result.Task;

    public override void Cancel() => _result.TrySetResult(default);

    protected void Close(TResult result) => _result.TrySetResult(result);
}

internal sealed partial class ConfirmDialogViewModel(string title, string message, string confirmLabel, bool destructive)
    : DialogViewModel<bool>(title)
{
    public string Message { get; } = message;

    public string ConfirmLabel { get; } = confirmLabel;

    public bool IsDestructive { get; } = destructive;

    [RelayCommand]
    private void Confirm() => Close(true);
}

/// <summary>Asks for a line (or a few lines) of text, such as a note or the title of a split-off game.</summary>
internal sealed partial class TextPromptDialogViewModel : DialogViewModel<string>
{
    public TextPromptDialogViewModel(string title, string prompt, string initial, string confirmLabel, bool multiline = false, bool allowEmpty = false)
        : base(title)
    {
        (Prompt, ConfirmLabel, IsMultiline, AllowEmpty) = (prompt, confirmLabel, multiline, allowEmpty);
        Text = initial;
    }

    public string Prompt { get; }

    public string ConfirmLabel { get; }

    public bool IsMultiline { get; }

    public bool AllowEmpty { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial string Text { get; set; }

    private bool CanConfirm() => AllowEmpty || !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm() => Close(Text.Trim());
}

/// <summary>A game offered in a picker.</summary>
internal sealed record GameChoice(GameId Id, string Title, string Detail);

/// <summary>A relationship kind as the picker presents it, phrased from the current game's point of view.</summary>
internal sealed record RelationshipChoice(RelationshipKind Kind, bool CurrentIsFrom, string Label);

internal sealed record PickedGame(GameId Game, RelationshipChoice? Relationship);

/// <summary>Picks another game, for merging into it or recording how it relates.</summary>
internal sealed partial class PickGameDialogViewModel : DialogViewModel<PickedGame>
{
    private readonly IReadOnlyList<GameChoice> _all;

    public PickGameDialogViewModel(string title, string prompt, string confirmLabel, IEnumerable<GameChoice> choices, IReadOnlyList<RelationshipChoice>? relationships = null)
        : base(title)
    {
        (Prompt, ConfirmLabel) = (prompt, confirmLabel);
        _all = [.. choices];
        Relationships = relationships ?? [];
        Relationship = Relationships.Count > 0 ? Relationships[0] : null;
        Matches = [.. _all.Take(MaxShown)];
        if (_all.Count == 1)
            Selected = _all[0];
    }

    /// <summary>A picker with a single candidate needs no search.</summary>
    public bool HasSearch => _all.Count > 1;

    private const int MaxShown = 60;

    public string Prompt { get; }

    public string ConfirmLabel { get; }

    public IReadOnlyList<RelationshipChoice> Relationships { get; }

    public bool HasRelationships => Relationships.Count > 0;

    [ObservableProperty]
    public partial RelationshipChoice? Relationship { get; set; }

    [ObservableProperty]
    public partial string Query { get; set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<GameChoice> Matches { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmCommand))]
    public partial GameChoice? Selected { get; set; }

    partial void OnQueryChanged(string value)
    {
        var words = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        Matches = [.. _all.Where(choice => words.All(word => choice.Title.Contains(word, StringComparison.OrdinalIgnoreCase))).Take(MaxShown)];
        if (Selected is not null && !Matches.Contains(Selected))
            Selected = null;
    }

    private bool CanConfirm() => Selected is not null && (!HasRelationships || Relationship is not null);

    [RelayCommand(CanExecute = nameof(CanConfirm))]
    private void Confirm() => Close(new PickedGame(Selected!.Id, Relationship));

    public static IEnumerable<GameChoice> ChoicesFrom(LibraryView view, GameId except) => view.Entries
        .Where(entry => entry.Id != except)
        .Select(entry => new GameChoice(entry.Id, entry.Title, Presentation.Platforms(entry)));
}
