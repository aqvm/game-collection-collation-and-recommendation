using Avalonia;
using Avalonia.Controls;

namespace GameLibrary.Desktop.Shell;

/// <summary>
/// Chooses an opening size that fits the screen. A window taller than the screen is centred with its title
/// bar above the top edge, where it can be neither seen nor dragged.
/// </summary>
internal static class WindowFit
{
    private static readonly Size Preferred = new(1440, 900);
    private static readonly Size Minimum = new(1080, 680);

    /// <summary>Room for the title bar and borders, which are not part of a window's width and height, and a small gap around them.</summary>
    private static readonly Size Surround = new(40, 64);

    /// <param name="workingArea">The screen without its taskbar, in physical pixels.</param>
    /// <param name="scaling">The screen's display scale, for example 1.25.</param>
    public static (Size Opening, Size Minimum) For(PixelSize workingArea, double scaling)
    {
        var available = workingArea.ToSize(scaling);
        var room = new Size(Math.Max(0, available.Width - Surround.Width), Math.Max(0, available.Height - Surround.Height));
        return (Preferred.Constrain(room), Minimum.Constrain(room));
    }

    public static void Apply(Window window)
    {
        var screen = window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
        var (opening, minimum) = screen is null ? (Preferred, Minimum) : For(screen.WorkingArea.Size, screen.Scaling);
        (window.MinWidth, window.MinHeight) = (minimum.Width, minimum.Height);
        (window.Width, window.Height) = (opening.Width, opening.Height);
    }
}
