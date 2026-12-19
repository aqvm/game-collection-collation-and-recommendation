using System.Collections;
using Avalonia;
using Avalonia.Controls;

namespace GameLibrary.Desktop.Markup;

/// <summary>
/// A list whose rows are kept and handed the new items when its source is replaced, rather than thrown away
/// and built again. For rows that are bound to their data context and costly to build: a view model rebuilt
/// after every change would otherwise rebuild every row with it, a hitch the person sees on each press.
/// </summary>
internal sealed class SteadyList : StackPanel
{
    public static readonly StyledProperty<IEnumerable?> ItemsSourceProperty =
        AvaloniaProperty.Register<SteadyList, IEnumerable?>(nameof(ItemsSource));

    private readonly Func<Control> _row;

    public SteadyList(Func<Control> row) => _row = row;

    public IEnumerable? ItemsSource
    {
        get => GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ItemsSourceProperty) return;
        var items = ItemsSource?.Cast<object>().ToList() ?? [];
        while (Children.Count > items.Count) Children.RemoveAt(Children.Count - 1);
        while (Children.Count < items.Count) Children.Add(_row());
        for (var index = 0; index < items.Count; index++)
            Children[index].DataContext = items[index];
    }
}
