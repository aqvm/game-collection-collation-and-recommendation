using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace GameLibrary.Desktop.Shell;

/// <summary>
/// Says to a screen reader what the window otherwise only shows: a notification waiting behind the bell, the words
/// drawn in a moment, a form turning something down. It draws nothing and takes no click. Failures and refusals
/// interrupt; everything else waits its turn.
/// </summary>
internal sealed class Announcer : Panel
{
    private const string Unspoken = "\u200B";
    private static readonly ConditionalWeakTable<TopLevel, Announcer> Windows = [];
    private readonly TextBlock _polite = Region("Announce", AutomationLiveSetting.Polite);
    private readonly TextBlock _urgent = Region("AnnounceUrgent", AutomationLiveSetting.Assertive);

    public Announcer()
    {
        IsHitTestVisible = false;
        // Transparent rather than hidden: a hidden control is left out of what a screen reader can see.
        Opacity = 0;
        Width = 1;
        Height = 1;
        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Children.Add(_polite);
        Children.Add(_urgent);
    }

    /// <summary>Says something through the announcer of the window a control is in, if it has one.</summary>
    public static void Say(Visual from, string words, bool urgent = false)
    {
        if (TopLevel.GetTopLevel(from) is { } top && Windows.TryGetValue(top, out var announcer))
            announcer.Say(words, urgent);
    }

    public void Say(string words, bool urgent = false)
    {
        var region = urgent ? _urgent : _polite;
        // One change of text is one announcement. The same words twice running differ by a mark that is not spoken,
        // so they are still a change.
        region.Text = words == region.Text ? words + Unspoken : words;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top)
            Windows.AddOrUpdate(top, this);
    }

    private static TextBlock Region(string name, AutomationLiveSetting setting)
    {
        var region = new TextBlock { Name = name };
        AutomationProperties.SetLiveSetting(region, setting);
        return region;
    }
}
