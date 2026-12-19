using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Features.Tonight;

internal sealed class Glint : Control
{
    private readonly DispatcherTimer _timer = new();
    private readonly Timeline _sweep;
    private double _progress;

    public Glint()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _sweep = new Timeline(this);
        _timer.Interval = TimeSpan.FromSeconds(Motion.Deranged ? 2.5 : 8);
        _timer.Tick += (_, _) =>
        {
            if (!Motion.IsEnabled || !IsEffectivelyVisible) return;
            if (TopLevel.GetTopLevel(this) is Window { IsActive: true }) Sound.Play(Cue.Shimmer);
            _sweep.Play(TimeSpan.FromSeconds(1), t => { _progress = t.TotalSeconds; InvalidateVisual(); }, () =>
            {
                _progress = 0;
                InvalidateVisual();
            });
        };
        AttachedToVisualTree += (_, _) => _timer.Start();
        DetachedFromVisualTree += (_, _) => { _timer.Stop(); _sweep.Stop(); _progress = 0; };
    }

    public override void Render(DrawingContext context)
    {
        if (_progress <= 0 || !Motion.IsEnabled) return;
        var x = (Bounds.Width + 360) * _progress - 100;
        for (var i = 1; i <= 5; i++)
            context.DrawLine(new Pen(Palette.Brush(Colors.White, 0.026 * Motion.Energy), i * 14),
                new Point(x, 0), new Point(x - 170, Bounds.Height));
    }
}
