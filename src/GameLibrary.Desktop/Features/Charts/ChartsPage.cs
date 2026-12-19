using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Features.Library;
using GameLibrary.Desktop.Markup;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Features.Charts;

/// <summary>Chart colours, checked for colour-blind separation and contrast against the card surface.</summary>
internal static class ChartColors
{
    public static readonly Color First = Color.Parse("#338CED");
    public static readonly Color Second = Color.Parse("#E76624");
    public static readonly Color Third = Color.Parse("#00A888");
}

/// <summary>The collection in four pictures, each with what it counts and a table of the same figures.</summary>
internal sealed class ChartsPage : View<ChartsViewModel>
{
    private const double LabelWidth = 130;

    public ChartsPage()
    {
        var filter = new ComboBox { MinWidth = 180 }.Named("ChartPlatform").Labelled("Platform shown")
            .Bound(ItemsControl.ItemsSourceProperty, B(vm => vm.Platforms))
            .Bound(SelectingItemsControl.SelectedItemProperty, B(vm => vm.Platform, Avalonia.Data.BindingMode.TwoWay));
        var header = Parts.Header("Charts", Ui.Text(null, "caption").Named("ChartSummary").Bound(TextBlock.TextProperty, B(vm => vm.Summary)), filter);

        var body = Ui.Column(Space.L, header,
            Section("Genres", "Genres",
                "A genre is counted when a research tag names it, so a game can count under several and the shares add to more than 100%. Games with no genre tag are left out. Hours are those recorded by a platform.",
                Genres, GenreTable, B(vm => vm.ShowGenreTable, Avalonia.Data.BindingMode.TwoWay)),
            Section("Where your games stand", "States",
                "Each game once, by its status. Games in Purgatory are not counted.",
                States, StateTable, B(vm => vm.ShowStateTable, Avalonia.Data.BindingMode.TwoWay)),
            Section("How well each game is understood", "Scales",
                "The six scales used to recommend. Researched rests on evidence; guessed has too little to trust; corrected is your own answer.",
                Scales, ScaleTable, B(vm => vm.ShowScaleTable, Avalonia.Data.BindingMode.TwoWay)),
            Section("Platforms", "Platforms",
                "A game owned on several platforms is one game in the library and counts once under each of its platforms.",
                Platforms, PlatformTable, B(vm => vm.ShowPlatformTable, Avalonia.Data.BindingMode.TwoWay)));
        body.Margin = new Thickness(Space.XXL);
        body.MaxWidth = 860;
        body.HorizontalAlignment = HorizontalAlignment.Left;
        Content = Ui.Scroll(body);
    }

    private static Border Section(string title, string name, string definition,
        Func<CollectionFigures, Control> chart, Func<CollectionFigures, Control> table, Avalonia.Data.BindingBase showTable)
    {
        var drawn = new ContentControl { ContentTemplate = Ui.Template<CollectionFigures>(chart) }
            .Named(name + "Chart").Bound(ContentControl.ContentProperty, B(vm => vm.Figures));
        var toggle = new ToggleButton { Content = "Show as a table" }.Named("ChartTable").Styled("chip")
            .Labelled($"Show {title} as a table").Bound(ToggleButton.IsCheckedProperty, showTable);
        var figures = new ContentControl { ContentTemplate = Ui.Template<CollectionFigures>(table) }
            .Named(name + "Table").Bound(ContentControl.ContentProperty, B(vm => vm.Figures))
            .Bound(IsVisibleProperty, Bindings.Of((ToggleButton button) => button.IsChecked, on => on == true));
        figures.Bind(IsVisibleProperty, toggle.GetObservable(ToggleButton.IsCheckedProperty, on => on == true));
        toggle.HorizontalAlignment = HorizontalAlignment.Left;
        return Ui.Card(Ui.Column(Space.M, Ui.Text(title, "heading"), Ui.Text(definition, "caption", "faint", "wrap"), drawn, toggle, figures))
            .Also(card => card.Padding = new Thickness(Space.XL));
    }

    private static Control Genres(CollectionFigures figures)
    {
        var note = figures.Unclassified > 0
            ? Ui.Text($"{Presentation.Count(figures.Unclassified, "game")} of {figures.Games:N0} {(figures.Unclassified == 1 ? "has" : "have")} no genre tag yet.", "caption", "muted", "wrap")
            : null;
        return figures.Genres.Count < 3
            ? Ui.Column(Space.S, Ui.Text("The radar needs games in at least three genres. Research fills these in.", "muted", "wrap"), note)
            : Ui.Column(Space.S, Legend(("Share of games", ChartColors.First), ("Share of hours played", ChartColors.Second)), new RadarChart(figures.Genres), note);
    }

    private static Control GenreTable(CollectionFigures figures) => Table(["Genre", "Games", "Share of games", "Hours", "Share of hours"],
        figures.Genres.Select(genre => new[] { genre.Genre, $"{genre.Games:N0}", RadarChart.Percent(genre.OfGames), $"{genre.Minutes / 60d:N0}", RadarChart.Percent(genre.OfHours) }));

    private static Control States(CollectionFigures figures)
    {
        var most = figures.States.Count == 0 ? 1 : figures.States.Max(state => state.Games);
        return Ui.Column(Space.S, [.. figures.States.Select(state => Bar(Presentation.Name(state.State), state.Games, most))]);
    }

    private static Control StateTable(CollectionFigures figures) => Table(["Status", "Games"],
        figures.States.Select(state => new[] { Presentation.Name(state.State), $"{state.Games:N0}" }));

    private static Control Scales(CollectionFigures figures) => Ui.Column(Space.S,
    [
        Legend(("Researched", ChartColors.First), ("Guessed", ChartColors.Second), ("Corrected by you", ChartColors.Third)),
        .. figures.Scales.Select(scale => Stacked(ScaleViewModel.Poles(scale.Trait).Name, (scale.Researched, "researched", ChartColors.First),
            (scale.Guessed, "guessed", ChartColors.Second), (scale.Corrected, "corrected by you", ChartColors.Third))),
    ]);

    private static Control ScaleTable(CollectionFigures figures) => Table(["Scale", "Researched", "Guessed", "Corrected by you"],
        figures.Scales.Select(scale => new[] { ScaleViewModel.Poles(scale.Trait).Name, $"{scale.Researched:N0}", $"{scale.Guessed:N0}", $"{scale.Corrected:N0}" }));

    private static Control Platforms(CollectionFigures figures)
    {
        var most = figures.Platforms.Count == 0 ? 1 : figures.Platforms.Max(platform => platform.Games);
        return Ui.Column(Space.S,
        [
            .. figures.Platforms.Select(platform => Bar(platform.Platform, platform.Games, most)),
            figures.OnSeveral > 0 ? Ui.Text($"{Presentation.Count(figures.OnSeveral, "game")} {(figures.OnSeveral == 1 ? "is" : "are")} on more than one platform.", "caption", "muted") : null,
        ]);
    }

    private static Control PlatformTable(CollectionFigures figures) => Table(["Platform", "Games"],
        figures.Platforms.Select(platform => new[] { platform.Platform, $"{platform.Games:N0}" }));

    private static StackPanel Legend(params (string Label, Color Color)[] series)
        => Ui.Row(Space.L, [.. series.Select(item => Ui.Row(Space.S, Ui.Dot(item.Color, 10), Ui.Text(item.Label, "caption", "muted")))]);

    /// <summary>One bar from a shared baseline, its value beside it.</summary>
    private static Grid Bar(string label, int value, int most)
    {
        var bar = new Grid
        {
            ColumnDefinitions = [new ColumnDefinition(value, GridUnitType.Star), new ColumnDefinition(most - value, GridUnitType.Star)],
            Children = { new Border { Background = Palette.Brush(ChartColors.First), Height = 14, CornerRadius = new CornerRadius(0, 4, 4, 0) } },
        };
        return Row(label, bar, $"{value:N0}");
    }

    /// <summary>One whole divided into its parts, with a gap of card surface between them.</summary>
    private static Grid Stacked(string label, params (int Value, string Name, Color Color)[] parts)
    {
        var bar = new Grid { ColumnSpacing = 2 };
        foreach (var part in parts.Where(part => part.Value > 0))
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition(part.Value, GridUnitType.Star));
            bar.Children.Add(new Border { Background = Palette.Brush(part.Color), Height = 14 }
                .Tip($"{label}: {part.Value:N0} {part.Name}")
                .Cell(column: bar.ColumnDefinitions.Count - 1));
        }

        return Row(label, bar, $"{parts[0].Value + parts[2].Value:N0} of {parts.Sum(part => part.Value):N0} known");
    }

    private static Grid Row(string label, Control bar, string value)
    {
        var row = Ui.Columns($"{LabelWidth},*,110",
            Ui.Text(label, "caption", "trim"),
            bar,
            Ui.Text(value, "caption", "muted").Also(text => text.HorizontalAlignment = HorizontalAlignment.Right));
        Avalonia.Automation.AutomationProperties.SetName(row, $"{label}: {value}");
        return row;
    }

    private static Grid Table(string[] headings, IEnumerable<string[]> rows)
    {
        string[][] all = [headings, .. rows];
        var table = new Grid { ColumnSpacing = Space.L, RowSpacing = Space.XS };
        for (var column = 0; column < headings.Length; column++)
            table.ColumnDefinitions.Add(new ColumnDefinition(column == 0 ? GridLength.Parse($"{LabelWidth}") : GridLength.Auto));
        for (var row = 0; row < all.Length; row++)
        {
            table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var column = 0; column < headings.Length; column++)
            {
                var cell = Ui.Text(all[row][column], row == 0 ? "overline" : "caption");
                cell.HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                // A screen reader hears the heading with each figure.
                if (row > 0 && column > 0)
                    Avalonia.Automation.AutomationProperties.SetName(cell, $"{all[row][0]}, {headings[column]}: {all[row][column]}");
                table.Children.Add(cell.Cell(row, column));
            }
        }

        return table;
    }
}
