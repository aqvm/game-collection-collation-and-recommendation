using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using CommunityToolkit.Mvvm.Input;
using GameLibrary.Application.Library;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;
using GameLibrary.Desktop.Shell;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Library;

/// <summary>One piece of DLC: whether it is owned, what it is, and what it costs.</summary>
internal sealed record DlcRowViewModel(
    string Id,
    string Name,
    DlcKind Kind,
    string Facts,
    bool IsOwned,
    Func<bool, Task> SetOwned,
    Func<DlcKind, Task> SetKind);

/// <summary>A game's DLC: what is missing that changes the play, and the ticking that makes it so.</summary>
internal sealed class DlcViewModel
{
    private static readonly CultureInfo Dollars = CultureInfo.GetCultureInfo("en-US");

    public DlcViewModel(Workspace workspace, LibraryEntry entry)
    {
        var report = entry.Dlc;
        var appId = entry.DlcAppId;
        IsAvailable = appId is not null;
        IsChecked = report is not null;
        CheckLabel = report is null ? "Check for DLC" : "Check again";
        Check = new AsyncRelayCommand(() => appId is null ? Task.CompletedTask : workspace.TryAsync(() => Task.Run(() => workspace.Services.Dlc.CheckAsync(appId))));

        var lines = report?.Lines ?? [];
        var rows = lines.Select(line => Row(workspace, line)).ToArray();
        Rows = [.. rows.Where(row => row.Kind != DlcKind.Cosmetic)];
        Cosmetic = [.. rows.Where(row => row.Kind == DlcKind.Cosmetic)];
        CosmeticHeading = $"{Cosmetic.Count} cosmetic, never counted";

        string[] unticked = [.. lines.Where(line => line.Owned != true).Select(line => line.Item.Id)];
        string[] unanswered = [.. lines.Where(line => line.Owned is null).Select(line => line.Item.Id)];
        CanOwnAll = unticked.Length > 0;
        CanRefuseRest = unanswered.Length > 0;
        OwnAll = new AsyncRelayCommand(() => workspace.RunAsync(token => workspace.Services.Dlc.SetOwnedAsync(unticked, true, $"Ticked all the DLC of “{entry.Title}” as owned", token)));
        RefuseRest = new AsyncRelayCommand(() => workspace.RunAsync(token => workspace.Services.Dlc.SetOwnedAsync(unanswered, false, $"Marked the rest of the DLC of “{entry.Title}” as not owned", token)));

        (Summary, Detail) = report is null
            ? ("Not checked yet", "See what this game has that you may not own, and what it would cost at full price. This asks Steam's store; your key is not sent.")
            : Describe(report, workspace.Now);
    }

    public bool IsAvailable { get; }

    public bool IsChecked { get; }

    public string CheckLabel { get; }

    public IAsyncRelayCommand Check { get; }

    public string Summary { get; }

    public string Detail { get; }

    public IReadOnlyList<DlcRowViewModel> Rows { get; }

    public IReadOnlyList<DlcRowViewModel> Cosmetic { get; }

    public bool HasCosmetic => Cosmetic.Count > 0;

    public string CosmeticHeading { get; }

    public bool CanOwnAll { get; }

    public bool CanRefuseRest { get; }

    public IAsyncRelayCommand OwnAll { get; }

    public IAsyncRelayCommand RefuseRest { get; }

    private static string Price(int cents) => (cents / 100m).ToString("C", Dollars);

    private static (string Summary, string Detail) Describe(DlcReport report, DateTimeOffset now)
    {
        if (report.Lines.Count == 0)
            return ("The store lists no DLC", $"Checked {Presentation.Ago(report.CheckedAt, now)}.");

        var summary = report.MissingGameplay > 0
            ? $"{report.MissingGameplay} gameplay DLC you don't own · {Price(report.MissingCents)} at full price"
            : report.Unanswered > 0 ? "Tick what you own to see what is missing"
            : "No gameplay DLC missing";
        var unsure = report.Lines.Count(line => line.Kind == DlcKind.Unsure && line.Owned == false);
        var detail = string.Join(" ", new[]
        {
            report.Unanswered > 0 ? $"{report.Unanswered} not answered yet, so not counted." : null,
            unsure > 0 ? $"{unsure} you don't own may or may not add to the play; say which to count them." : null,
            $"An estimate from full prices in Steam's US store, checked {Presentation.Ago(report.CheckedAt, now)}.",
        }.Where(part => part is not null));
        return (summary, detail);
    }

    private static DlcRowViewModel Row(Workspace workspace, DlcLine line)
    {
        var item = line.Item;
        var cost = line.Standing switch
        {
            DlcStanding.Free => "Free",
            DlcStanding.Unreleased => "Not out yet",
            DlcStanding.NotSold => "Not sold now",
            DlcStanding.Pass => $"{Price(item.PriceCents!.Value)}, a pass that may hold others here, so not added",
            _ => Price(item.PriceCents!.Value),
        };
        var owned = line.Owned switch
        {
            true when item.SeenInstalled => "found installed",
            false => "not owned",
            _ => null,
        };
        var facts = string.Join(" · ", new[] { cost, line.Reason, owned }.Where(part => part is not null));
        return new DlcRowViewModel(item.Id, item.Name, line.Kind, facts, line.Owned == true,
            value => workspace.RunAsync(token => workspace.Services.Dlc.SetOwnedAsync([item.Id], value,
                value ? $"Ticked “{item.Name}” as owned" : $"Marked “{item.Name}” as not owned", token)),
            kind => workspace.RunAsync(token => workspace.Services.Dlc.SetKindAsync(item.Id, kind,
                $"Marked “{item.Name}” as {kind.ToString().ToLowerInvariant()}", token)));
    }
}

/// <summary>One row, kept while its game is shown and handed the new facts after each change, so focus stays put.</summary>
internal sealed class DlcRow : UserControl
{
    private readonly CheckBox _owned = new CheckBox().Named("DlcOwned");
    private readonly TextBlock _name = Ui.Text(null, "wrap");
    private readonly TextBlock _facts = Ui.Text(null, "caption", "faint", "wrap");
    private readonly Button _kind = Ui.Button(string.Empty, classes: ["ghost", "small"]).Named("DlcKind");

    public DlcRow()
    {
        _owned.Content = _name;
        _owned.Click += async (_, _) =>
        {
            if (DataContext is DlcRowViewModel row) await row.SetOwned(_owned.IsChecked == true);
        };
        _kind.Click += (_, _) =>
        {
            if (DataContext is not DlcRowViewModel row) return;
            var menu = new MenuFlyout();
            foreach (var kind in Enum.GetValues<DlcKind>())
                menu.Items.Add(new MenuItem { Header = kind.ToString(), Command = new AsyncRelayCommand(() => row.SetKind(kind)), IsEnabled = kind != row.Kind });
            menu.ShowAt(_kind);
        };
        _kind.VerticalAlignment = VerticalAlignment.Top;
        _facts.Margin = new Thickness(28, 0, 0, 0);
        Content = Ui.Columns("*,Auto", Ui.Column(0, _owned, _facts), _kind);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (DataContext is not DlcRowViewModel row) return;
        _name.Text = row.Name;
        _facts.Text = row.Facts;
        _owned.IsChecked = row.IsOwned;
        _kind.Content = row.Kind.ToString();
        Avalonia.Automation.AutomationProperties.SetName(_owned, $"I own {row.Name}");
        Avalonia.Automation.AutomationProperties.SetName(_kind, $"{row.Name} is {row.Kind}. Change");
    }
}

/// <summary>The detail pane's DLC section.</summary>
internal static class DlcSection
{
    public static Control Build()
    {
        static SteadyList List() => new(() => new DlcRow()) { Spacing = Space.S };
        static Avalonia.Data.BindingBase B<T>(Func<DlcViewModel, T> read) => Bindings.Of((GameDetailViewModel vm) => vm.Dlc, dlc => dlc is null ? default : read(dlc));

        // The view is kept while its game is shown, so what was opened stays open through each tick.
        var show = new ToggleButton().Styled("ghost", "small").Named("ShowCosmetic")
            .Bound(ContentControl.ContentProperty, B(dlc => dlc.CosmeticHeading));
        var looks = List().Bound(SteadyList.ItemsSourceProperty, B(dlc => dlc.Cosmetic));
        looks.Bind(Visual.IsVisibleProperty, new Avalonia.Data.Binding(nameof(ToggleButton.IsChecked)) { Source = show });
        var cosmetic = Ui.Column(Space.S, show, looks).Bound(Visual.IsVisibleProperty, B(dlc => dlc.HasCosmetic));

        return Parts.Section("DLC",
            Ui.Column(2,
                Ui.Text(null, "heading", "wrap").Bound(TextBlock.TextProperty, B(dlc => dlc.Summary)).Named("DlcSummary"),
                Ui.Text(null, "caption", "wrap").Bound(TextBlock.TextProperty, B(dlc => dlc.Detail))),
            List().Bound(SteadyList.ItemsSourceProperty, B(dlc => dlc.Rows)).Named("DlcRows"),
            cosmetic,
            new WrapPanel
            {
                ItemSpacing = Space.S,
                LineSpacing = Space.S,
                Children =
                {
                    Ui.Button("Check for DLC", classes: ["subtle", "small"]).Bound(Button.CommandProperty, B(dlc => dlc.Check))
                        .Bound(ContentControl.ContentProperty, B(dlc => dlc.CheckLabel)).Named("CheckDlc"),
                    Ui.Button("I own all of these", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(dlc => dlc.OwnAll))
                        .Bound(Visual.IsVisibleProperty, B(dlc => dlc.CanOwnAll)).Named("OwnAllDlc"),
                    Ui.Button("I don't own the rest", classes: ["ghost", "small"]).Bound(Button.CommandProperty, B(dlc => dlc.RefuseRest))
                        .Bound(Visual.IsVisibleProperty, B(dlc => dlc.CanRefuseRest)).Named("RefuseRestDlc"),
                },
            })
            .Bound(Visual.IsVisibleProperty, B(dlc => dlc.IsAvailable));
    }
}
