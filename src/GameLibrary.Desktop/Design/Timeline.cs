using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// A scripted moment of a fixed length, for the few places where something is shown to a person rather than handled by
/// them. It always ends, even when the window stops drawing, so nothing that waits for it can get stuck.
/// </summary>
internal sealed class Timeline(Visual owner)
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(0.5);
    private int _generation;

    public bool IsPlaying { get; private set; }

    /// <summary>
    /// Calls <paramref name="frame"/> with the time so far, then <paramref name="done"/> once. Playing again replaces
    /// what was playing. With motion reduced it only waits: no frame is drawn in between.
    /// </summary>
    public void Play(TimeSpan length, Action<TimeSpan> frame, Action done)
    {
        var generation = ++_generation;
        TimeSpan? start = null;
        IsPlaying = true;

        void Finish()
        {
            if (generation != _generation || !IsPlaying)
                return;
            IsPlaying = false;
            done();
        }

        void OnFrame(TimeSpan now)
        {
            if (generation != _generation || !IsPlaying || TopLevel.GetTopLevel(owner) is not { } top)
                return;
            var elapsed = now - (start ??= now);
            if (!Motion.IsEnabled || elapsed >= length)
            {
                Finish();
                return;
            }
            frame(elapsed);
            top.RequestAnimationFrame(OnFrame);
        }

        if (!Motion.IsEnabled)
        {
            DispatcherTimer.RunOnce(Finish, length);
            return;
        }
        frame(TimeSpan.Zero);
        TopLevel.GetTopLevel(owner)?.RequestAnimationFrame(OnFrame);
        // Frames stop while a window is minimised, so the clock alone also ends it.
        DispatcherTimer.RunOnce(Finish, length + Grace);
    }

    /// <summary>Ends it without calling anything.</summary>
    public void Stop()
    {
        _generation++;
        IsPlaying = false;
    }
}
