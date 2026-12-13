using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Controls;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

/// <summary>
/// Carries a cover from where it was clicked to where it is going, above the page. The control it lands on is hidden
/// until then and always shown again, even when the flight is cut short.
/// </summary>
internal sealed class FlightLayer : Control
{
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(0.36);
    private static readonly ConditionalWeakTable<TopLevel, FlightLayer> Layers = [];

    private readonly Timeline _timeline;
    private Action? _finish;
    private CoverPicture? _picture;
    private Rect _from;
    private Rect _to;
    private double _progress;

    public FlightLayer()
    {
        IsHitTestVisible = false;
        _timeline = new Timeline(this);
    }

    public bool IsFlying => _timeline.IsPlaying;

    /// <summary>How many covers have set off.</summary>
    public int Flown { get; private set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (TopLevel.GetTopLevel(this) is { } top)
            Layers.AddOrUpdate(top, this);
    }

    /// <summary>Flies a cover to another. Returns false when it cannot be seen to, so the caller can do something simpler.</summary>
    public static bool Fly(CoverView from, CoverView to, Control landing, Action landed)
    {
        if (!Motion.IsEnabled || TopLevel.GetTopLevel(from) is not { } top || !Layers.TryGetValue(top, out var layer)
            || layer.AreaOf(from) is not { } start || layer.AreaOf(to) is not { } end)
            return false;
        layer.Fly(from.Picture, start, end, landing, landed);
        return true;
    }

    private Rect? AreaOf(Visual visual)
        => visual.Bounds is { Width: > 0, Height: > 0 } bounds
            && visual.TranslatePoint(default, this) is { } topLeft
            && visual.TranslatePoint(new Point(bounds.Width, bounds.Height), this) is { } bottomRight
            ? new Rect(topLeft, bottomRight)
            : null;

    private void Fly(CoverPicture picture, Rect from, Rect to, Control landing, Action landed)
    {
        Finish();
        Flown++;
        (_picture, _from, _to) = (picture, from, to);
        landing.Opacity = 0;
        _finish = () => landing.Opacity = 1;
        _timeline.Play(Length, elapsed =>
        {
            // Off the mark at once, because a click deserves an answer in the next frame, then easing in to land.
            _progress = 1 - Math.Pow(1 - elapsed / Length, 2.6);
            InvalidateVisual();
        }, () =>
        {
            Finish();
            landed();
        });
    }

    /// <summary>Ends a flight where it is and shows what it was going to.</summary>
    private void Finish()
    {
        _timeline.Stop();
        _finish?.Invoke();
        (_finish, _picture) = (null, null);
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (_picture is not { } picture)
            return;
        var height = Math.Sin(_progress * Math.PI);
        var size = new Size(_from.Width + (_to.Width - _from.Width) * _progress, _from.Height + (_to.Height - _from.Height) * _progress);
        var centre = _from.Center + (_to.Center - _from.Center) * _progress - new Vector(0, 46 * height);
        var lean = Math.Clamp((_to.Center.X - _from.Center.X) / 60, -14, 14) * height;
        var face = new Rect(new Point(-size.Width / 2, -size.Height / 2), size);
        using var place = context.PushTransform(
            Matrix.CreateScale(1 + 0.1 * height, 1 + 0.1 * height)
            * new Rotate3DTransform(0, lean, lean / 4, 0, 0, 0, 900).Value
            * Matrix.CreateTranslation(centre.X, centre.Y));
        context.DrawRectangle(Brushes.Transparent, null, new RoundedRect(face, Radius.Medium), Shadows.Dialog);
        using var clip = context.PushClip(new RoundedRect(face, Radius.Medium));
        picture.Draw(context, face);
    }
}
