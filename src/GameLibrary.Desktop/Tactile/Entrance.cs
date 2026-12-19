using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.VisualTree;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

/// <summary>Lets the parts of a surface arrive one after another. Playing it again finishes the last time first.</summary>
internal sealed class Entrance(Visual owner)
{
    private const double Each = 0.34;
    private readonly Timeline _timeline = new(owner);
    private Control[] _parts = [];

    public bool IsPlaying => _timeline.IsPlaying;

    public void Play(IEnumerable<Control> parts, Vector from, double delay = 0, double step = 0.04)
    {
        Finish();
        if (!Motion.IsEnabled)
            return;
        _parts = [.. parts.Where(part => part.IsVisible)];
        _timeline.Play(TimeSpan.FromSeconds(delay + step * _parts.Length + Each), elapsed =>
        {
            for (var index = 0; index < _parts.Length; index++)
            {
                var here = Motion.Ease.Ease(Math.Clamp((elapsed.TotalSeconds - delay - step * index) / Each, 0, 1));
                _parts[index].Opacity = here;
                _parts[index].RenderTransform = new TranslateTransform(from.X * (1 - here), from.Y * (1 - here));
            }
        }, Finish);
    }

    public void Finish()
    {
        _timeline.Stop();
        foreach (var part in _parts)
            (part.Opacity, part.RenderTransform) = (1, null);
        _parts = [];
    }
}

/// <summary>Small, whole movements any control can be given as it is built.</summary>
internal static class Arrivals
{
    /// <summary>Springs into place from a little way off whenever it comes on screen.</summary>
    public static T ArrivesFrom<T>(this T control, Vector from, double size = 0.9) where T : Control
    {
        var transform = new MatrixTransform();
        var spring = new Spring(Feel.Playful, 1);
        var driver = new SpringDriver(control, () =>
        {
            var away = 1 - spring.Value;
            control.Opacity = Math.Clamp(spring.Value * 2, 0, 1);
            transform.Matrix = Matrix.CreateScale(1 - away * (1 - size), 1 - away * (1 - size)) * Matrix.CreateTranslation(from * away);
        }, spring);
        control.RenderTransform = transform;
        control.AttachedToVisualTree += (_, _) =>
        {
            if (Motion.IsEnabled)
            {
                spring.Jump(0);
                spring.Target = 1;
                control.Opacity = 0;
            }
            driver.Wake();
        };
        return control;
    }

    /// <summary>Gives a hop when a value it shows changes, so a count that moved is noticed.</summary>
    public static T HopsWith<T>(this T control, AvaloniaProperty property) where T : Control
    {
        var transform = new ScaleTransform();
        var spring = new Spring(Feel.Playful, 1);
        var driver = new SpringDriver(control, () => (transform.ScaleX, transform.ScaleY) = (spring.Value, spring.Value), spring);
        control.RenderTransform = transform;
        control.PropertyChanged += (_, e) =>
        {
            if (e.Property != property || !control.IsLoaded || !Motion.IsEnabled)
                return;
            spring.Kick(6 - spring.Velocity);
            driver.Wake();
        };
        return control;
    }
}

/// <summary>A new page comes from the side of the sidebar it lies on: from below when it is further down, from above when it is not.</summary>
internal sealed class PageArrival(Func<int> direction) : IPageTransition
{
    private const double Distance = 34;
    private static readonly TimeSpan Length = TimeSpan.FromSeconds(0.42);

    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested || (to ?? from) is not { } owner)
            return;
        var side = direction();
        var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeline = new Timeline(owner);
        if (to is not null)
            to.IsVisible = true;
        await using (cancellationToken.Register(() => finished.TrySetResult()))
        {
            timeline.Play(Length, elapsed =>
            {
                var time = elapsed.TotalSeconds;
                if (from is not null)
                    from.Opacity = Math.Max(0, 1 - time / 0.08);
                if (to is null)
                    return;
                to.Opacity = Math.Clamp(time / 0.16, 0, 1);
                to.RenderTransform = new TranslateTransform(0, side * Distance * Math.Exp(-10 * time) * Math.Cos(12 * time));
            }, () => finished.TrySetResult());
            await finished.Task;
        }

        timeline.Stop();
        if (to is not null)
            (to.Opacity, to.RenderTransform) = (1, null);
        if (from is null)
            return;
        from.Opacity = 1;
        if (!cancellationToken.IsCancellationRequested)
            from.IsVisible = false;
    }
}
