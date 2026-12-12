using System.Linq.Expressions;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Markup;

/// <summary>
/// Typed bindings built from expressions: a rename in a view model is a compile error in its view,
/// never a silently blank label.
/// </summary>
internal static class Bindings
{
    public static BindingBase Of<TSource, TValue>(Expression<Func<TSource, TValue>> path, BindingMode mode = BindingMode.OneWay, IValueConverter? converter = null)
        => CompiledBinding.Create(path, converter: converter, mode: mode);

    public static BindingBase Of<TSource, TValue, TResult>(Expression<Func<TSource, TValue>> path, Func<TValue?, TResult> convert)
        => CompiledBinding.Create(path, converter: new FuncValueConverter<TValue, TResult>(convert));

    public static BindingBase TwoWay<TSource, TValue>(Expression<Func<TSource, TValue>> path)
        => CompiledBinding.Create(path, mode: BindingMode.TwoWay);
}

/// <summary>Fluent construction helpers that keep code-only views as readable as markup.</summary>
internal static class Ui
{
    /// <summary>
    /// An item template that is safe to build without an item: containers being recycled are briefly
    /// given null content, and a template must not read from an item that is no longer there.
    /// </summary>
    public static FuncDataTemplate<T> Template<T>(Func<T, Control> build, bool supportsRecycling = false) where T : class =>
        new((item, _) => item is null ? new Panel() : build(item), supportsRecycling);

    /// <summary>Configures a value inline and returns it, for settings no helper covers.</summary>
    public static T Also<T>(this T value, Action<T> configure)
    {
        configure(value);
        return value;
    }

    /// <summary>Binds a property and returns the control, so bindings read inline with construction.</summary>
    public static T Bound<T>(this T target, AvaloniaProperty property, BindingBase binding) where T : AvaloniaObject
    {
        target.Bind(property, binding);
        return target;
    }

    public static T Styled<T>(this T control, params string[] classes) where T : StyledElement
    {
        control.Classes.AddRange(classes);
        return control;
    }

    public static T Cell<T>(this T control, int row = 0, int column = 0, int rowSpan = 1, int columnSpan = 1) where T : Control
    {
        Avalonia.Controls.Grid.SetRow(control, row);
        Avalonia.Controls.Grid.SetColumn(control, column);
        if (rowSpan > 1)
            Avalonia.Controls.Grid.SetRowSpan(control, rowSpan);
        if (columnSpan > 1)
            Avalonia.Controls.Grid.SetColumnSpan(control, columnSpan);
        return control;
    }

    public static T Dock<T>(this T control, Avalonia.Controls.Dock dock) where T : Control
    {
        DockPanel.SetDock(control, dock);
        return control;
    }

    public static T Tip<T>(this T control, string tip) where T : Control
    {
        ToolTip.SetTip(control, tip);
        return control;
    }

    public static T Named<T>(this T control, string name) where T : Control
    {
        control.Name = name;
        Avalonia.Automation.AutomationProperties.SetAutomationId(control, name);
        return control;
    }

    public static T Labelled<T>(this T control, string name) where T : Control
    {
        Avalonia.Automation.AutomationProperties.SetName(control, name);
        return control;
    }

    public static T VisibleWhen<T, TSource>(this T control, Expression<Func<TSource, bool>> condition) where T : Control
        => control.Bound(Visual.IsVisibleProperty, Bindings.Of(condition));

    public static T HiddenWhen<T, TSource>(this T control, Expression<Func<TSource, bool>> condition) where T : Control
        => control.Bound(Visual.IsVisibleProperty, Bindings.Of(condition, value => !value));

    public static TextBlock Text(string? text = null, params string[] classes)
    {
        var block = new TextBlock { Text = text };
        block.Classes.AddRange(classes);
        return block;
    }

    public static TextBlock Text<TSource>(Expression<Func<TSource, string?>> text, params string[] classes)
        => Text(null, classes).Bound(TextBlock.TextProperty, Bindings.Of(text));

    public static StackPanel Column(double spacing, params Control?[] children) => Stack(Orientation.Vertical, spacing, children);

    public static StackPanel Row(double spacing, params Control?[] children)
    {
        var row = Stack(Orientation.Horizontal, spacing, children);
        foreach (var child in row.Children)
            child.VerticalAlignment = child.VerticalAlignment == VerticalAlignment.Stretch ? VerticalAlignment.Center : child.VerticalAlignment;
        return row;
    }

    private static StackPanel Stack(Orientation orientation, double spacing, Control?[] children)
    {
        var panel = new StackPanel { Orientation = orientation, Spacing = spacing };
        foreach (var child in children)
            if (child is not null)
                panel.Children.Add(child);
        return panel;
    }

    public static Grid Table(string columns, string rows, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns), RowDefinitions = new RowDefinitions(rows) };
        grid.Children.AddRange(children);
        return grid;
    }

    public static Grid Columns(string columns, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(columns) };
        for (var index = 0; index < children.Length; index++)
            grid.Children.Add(children[index].Cell(column: index));
        return grid;
    }

    public static Button Button(object content, ICommand? command = null, object? parameter = null, params string[] classes)
    {
        var button = new Button { Content = content, Command = command, CommandParameter = parameter };
        button.Classes.AddRange(classes);
        return button;
    }

    public static Button Button(Geometry icon, string label, ICommand? command = null, object? parameter = null, params string[] classes)
        => Button(Row(Space.S, Icons.Glyph(icon, 14), Text(label)), command, parameter, classes);

    public static Button IconButton(Geometry icon, string tip, ICommand? command = null, object? parameter = null, params string[] classes)
        => Button(Icons.Glyph(icon, 16), command, parameter, ["icon", .. classes]).Tip(tip).Labelled(tip);

    public static Border Divider() => new Border().Styled("divider");

    public static Border Card(Control child, params string[] classes) => new Border { Child = child }.Styled(["card", .. classes]);

    public static Border Dot(Color color, double size = 8) => new()
    {
        Width = size,
        Height = size,
        CornerRadius = new CornerRadius(size / 2),
        Background = Palette.Brush(color),
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static ScrollViewer Scroll(Control content) => new()
    {
        Content = content,
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
    };
}
