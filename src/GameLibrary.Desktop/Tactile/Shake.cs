using Avalonia;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

internal sealed class Shake
{
    private Point? _last;
    private Vector _direction;
    private long _at;

    public void Reset() => (_last, _direction, _at) = (null, default, 0);

    public void Track(Visual source, Point point)
    {
        var now = Environment.TickCount64;
        Vector delta = point - (_last ?? point);
        if (_last is not null && delta.Length < 15) return;
        if (now - _at < 220 && delta.X * _direction.X + delta.Y * _direction.Y < -150)
        {
            SparkLayer.At(source, point, Motion.Wild ? Impact.Grand : Impact.Firm, Palette.AccentHover);
            Sound.Play(Cue.Shake);
        }
        (_last, _direction, _at) = (point, delta, now);
    }
}
