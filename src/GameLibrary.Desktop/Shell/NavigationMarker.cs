using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Shell;

/// <summary>A small light beside the current page in the sidebar. It shoots to the next one, stretching as it goes.</summary>
internal sealed class NavigationMarker : Border
{
    private const double Length = 18;
    private readonly IReadOnlyList<NavItemViewModel> _items;
    private readonly Control _navigation;
    private readonly MatrixTransform _transform = new();
    private readonly Spring _y = new(Feel.Settling, precision: 0.1);
    private readonly SpringDriver _driver;
    private bool _isPlaced;

    public NavigationMarker(IReadOnlyList<NavItemViewModel> items, Control navigation)
    {
        (_items, _navigation) = (items, navigation);
        (Width, Height, CornerRadius) = (3, Length, Radius.Pill);
        Background = Palette.Brush(Palette.Accent);
        (HorizontalAlignment, VerticalAlignment) = (HorizontalAlignment.Left, VerticalAlignment.Top);
        IsHitTestVisible = false;
        Opacity = 0;
        RenderTransform = _transform;
        _driver = new SpringDriver(this, Show, _y);
        foreach (var item in items)
        {
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(NavItemViewModel.IsSelected) && item.IsSelected)
                    Follow();
            };
        }
        navigation.LayoutUpdated += (_, _) =>
        {
            if (!_isPlaced)
                Follow();
        };
    }

    /// <summary>Where the marker is drawn, measured down the sidebar.</summary>
    internal double Top => _y.Value;

    internal bool IsSettled => _y.IsSettled;

    private void Follow()
    {
        if (_items.FirstOrDefault(item => item.IsSelected) is not { } current
            || _navigation.GetVisualDescendants().OfType<ToggleButton>().FirstOrDefault(button => button.DataContext == current) is not { Bounds.Height: > 0 } button
            || button.TranslatePoint(default, _navigation) is not { } at)
            return;
        _y.Target = at.Y + (button.Bounds.Height - Length) / 2;
        if (!_isPlaced)
            _y.Jump(_y.Target);
        (_isPlaced, Opacity) = (true, 1);
        _driver.Wake();
        Show();
    }

    private void Show() => _transform.Matrix = Matrix.CreateScale(1, 1 + Math.Min(1.8, Math.Abs(_y.Velocity) / 700)) * Matrix.CreateTranslation(0, _y.Value);
}
