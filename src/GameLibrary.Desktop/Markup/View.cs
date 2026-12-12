using System.Linq.Expressions;
using Avalonia.Controls;
using Avalonia.Data;

namespace GameLibrary.Desktop.Markup;

/// <summary>A code-only view over a view model of a known type, with typed binding shorthands.</summary>
internal abstract class View<TViewModel> : UserControl where TViewModel : class
{
    protected TViewModel? ViewModel => DataContext as TViewModel;

    protected static BindingBase B<TValue>(Expression<Func<TViewModel, TValue>> path, BindingMode mode = BindingMode.OneWay)
        => Bindings.Of(path, mode);

    protected static BindingBase B<TValue, TResult>(Expression<Func<TViewModel, TValue>> path, Func<TValue?, TResult> convert)
        => Bindings.Of(path, convert);
}
