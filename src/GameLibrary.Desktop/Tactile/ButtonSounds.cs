using Avalonia.Automation;
using Avalonia.Controls;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Shell;

namespace GameLibrary.Desktop.Tactile;

internal static class ButtonSounds
{
    public static void Play(Button button)
    {
        // Navigation also happens by shortcut. The shell scores it once, when it changes pages.
        if (button.DataContext is NavItemViewModel) return;
        Play(ActionOf(button));
    }

    public static void Play(string action)
    {
        var index = ActionScore.Find(Normalize(action));
        if (index < 0) Sound.Play(Cue.Click);
        else Sound.Play(Cue.Action, index);
    }

    internal static string ActionOf(Button button)
    {
        var name = button.Name ?? "";
        if (name == "RelatedGame") return "Related game";
        if (name == "OpenGame") return "Open in library";
        if (name == "ShowRemoved") return "Show removed";
        if (name == "KeepFirst") return "Keep first";
        if (name == "KeepSecond") return "Keep second";
        if (name is "CheckDlc" or "ShowCosmetic" or "CheckAllDlc" or "StopDlc" or "AnotherInsight" or "GoTonight" or "ChartTable"
            or "BackUp" or "Diagnostics" or "CheckForUpdate" or "CrashReports" or "WelcomeConnect" or "WelcomeRestore" or "LookForGames") return "Take a look";
        if (name is "PickShown" or "LauncherPick" or "LauncherImport") return "Accept";
        if (name == "UnpickShown") return "Remove";
        if (name == "Erase") return "Remove";
        if (name == "DlcKind") return "Correct";
        if (name == "OwnAllDlc") return "Accept";
        if (name == "RefuseRestDlc") return "Remove";
        if (ActionScore.Find(name) >= 0) return name;
        if (name.StartsWith("Tag", StringComparison.Ordinal))
            foreach (var lean in Leans)
                if (name.EndsWith(lean, StringComparison.Ordinal)) return lean;
        if (button.DataContext is StateFilterViewModel { Label: "Missing DLC" }) return "Take a look";
        if (button.DataContext is StateFilterViewModel filter) return "Filter " + filter.Label;
        var label = button.Content switch
        {
            string text => text,
            TextBlock text => text.Text,
            Panel panel => panel.Children.OfType<TextBlock>().FirstOrDefault()?.Text,
            _ => null,
        };
        var accessible = AutomationProperties.GetName(button);
        if (accessible?.StartsWith("Mark as ", StringComparison.Ordinal) == true) return accessible[8..];
        if (button.Classes.Contains("link") && label != "Correct") return "Take a look";
        if (label != null && ActionScore.Find(label) >= 0) return label;
        return Normalize(accessible ?? label ?? name);
    }

    private static readonly string[] Leans = ["StronglyLow", "LeansLow", "Nothing", "LeansHigh", "StronglyHigh"];

    private static string Normalize(string label) => label switch
    {
        "Pin to top" or "Pin here" or "Pin to the top" or "Pin to the top of the backlog" => "Pin",
        "Pin all to the backlog" => "Pin all",
        "Remove from the backlog" or "Not now" => "Remove",
        "Remove all from the backlog" => "Remove all",
        "Restore to the backlog" or "Restore to backlog" => "Restore",
        "Relate to another game…" => "Relate…",
        "Merge into another game…" or "Merge into one game" => "Merge into…",
        "Close (Esc)" => "Close",
        _ when label.StartsWith("Purgatory ·", StringComparison.Ordinal) => "Purgatory",
        _ when label.StartsWith("Accept:", StringComparison.Ordinal) => "Accept",
        _ when label.StartsWith("Open ", StringComparison.Ordinal) && ActionScore.Find(label) < 0 => "Source",
        _ => label,
    };
}
