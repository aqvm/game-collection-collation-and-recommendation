using Avalonia.Controls;
using Avalonia.Media;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// A small set of hand-drawn icons on a 24-unit grid. Rings and cut-outs rely on the even-odd fill rule,
/// which is the default for path mini-language geometry.
/// </summary>
internal static class Icons
{
    public static readonly Geometry Bell = Geometry.Parse("M2 18 L5 14 V10 Q5 4 10.5 3 V1 H13.5 V3 Q19 4 19 10 V14 L22 18 Z M6 16 H18 L17 14 V10 Q17 5 12 5 Q7 5 7 10 V14 Z M9 20 H15 Q14.5 23 12 23 Q9.5 23 9 20 Z");
    public static readonly Geometry Library = Geometry.Parse("M4 3h6a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z M14 3h6a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1h-6a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1z M4 13h6a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1v-6a1 1 0 0 1 1-1z M14 13h6a1 1 0 0 1 1 1v6a1 1 0 0 1-1 1h-6a1 1 0 0 1-1-1v-6a1 1 0 0 1 1-1z");

    public static readonly Geometry Moon = Geometry.Parse("M20.5 14.6A8.8 8.8 0 0 1 9.4 3.5 8.8 8.8 0 1 0 20.5 14.6z");

    public static readonly Geometry Backlog = Geometry.Parse("M3 5h3v3H3z M8.5 5.5h12.5v2H8.5z M3 10.5h3v3H3z M8.5 11h12.5v2H8.5z M3 16h3v3H3z M8.5 16.5h12.5v2H8.5z");

    public static readonly Geometry Duplicates = Geometry.Parse("M9 2h11a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2H9a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2z M9 4v11h11V4z M2 9a2 2 0 0 1 2-2h1v2H4v11h11v-1h2v1a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2z");

    public static readonly Geometry Connections = Geometry.Parse("M6 8.5a3.5 3.5 0 1 1 0 7a3.5 3.5 0 1 1 0-7z M18 2.5a3.5 3.5 0 1 1 0 7a3.5 3.5 0 1 1 0-7z M18 14.5a3.5 3.5 0 1 1 0 7a3.5 3.5 0 1 1 0-7z M8.7 10.4l6.6-3.4.9 1.8-6.6 3.4z M9.6 12.8l6.6 3.4-.9 1.8-6.6-3.4z");

    public static readonly Geometry Settings = Geometry.Parse("M3 6h4v2H3z M13 6h8v2h-8z M8 4h4v6H8z M3 16h10v2H3z M19 16h2v2h-2z M14 14h4v6h-4z");

    public static readonly Geometry Search = Geometry.Parse("M10.5 3a7.5 7.5 0 1 1 0 15a7.5 7.5 0 1 1 0-15z M10.5 5a5.5 5.5 0 1 0 0 11a5.5 5.5 0 1 0 0-11z M15.6 14.2l5.6 5.6-1.4 1.4-5.6-5.6z");

    public static readonly Geometry Close = Geometry.Parse("M5.6 7l1.4-1.4 5 5 5-5 1.4 1.4-5 5 5 5-1.4 1.4-5-5-5 5-1.4-1.4 5-5z");

    public static readonly Geometry Check = Geometry.Parse("M9.5 15.6l-4.1-4.1L4 12.9l5.5 5.5L20.5 7.4 19.1 6z");

    public static readonly Geometry Pin = Geometry.Parse("M15.5 2.5l6 6-1.4 1.4-1-1-3.6 3.6.4 4.4-1.6 1.6-3.5-3.5-5.4 5.4-1.4-1.4 5.4-5.4-3.5-3.5 1.6-1.6 4.4.4 3.6-3.6-1-1z");

    public static readonly Geometry Undo = Geometry.Parse("M12.5 8c-2.65 0-5.05.99-6.9 2.6L2 7v9h9l-3.62-3.62c1.39-1.16 3.16-1.88 5.12-1.88 3.54 0 6.55 2.31 7.6 5.5l2.37-.78C21.08 11.03 17.15 8 12.5 8z");

    public static readonly Geometry Sync = Geometry.Parse("M17.65 6.35A7.96 7.96 0 0 0 12 4a8 8 0 1 0 7.73 10h-2.08A6 6 0 1 1 12 6c1.66 0 3.14.69 4.22 1.78L13 11h7V4z");

    public static readonly Geometry Plus = Geometry.Parse("M11 5h2v6h6v2h-6v6h-2v-6H5v-2h6z");

    public static readonly Geometry More = Geometry.Parse("M5 10a2 2 0 1 1 0 4a2 2 0 1 1 0-4z M12 10a2 2 0 1 1 0 4a2 2 0 1 1 0-4z M19 10a2 2 0 1 1 0 4a2 2 0 1 1 0-4z");

    public static readonly Geometry ChevronRight = Geometry.Parse("M9.3 6.7l1.4-1.4 6.7 6.7-6.7 6.7-1.4-1.4 5.3-5.3z");

    public static readonly Geometry ChevronDown = Geometry.Parse("M6.7 8.6L5.3 10l6.7 6.7 6.7-6.7-1.4-1.4-5.3 5.3z");

    public static readonly Geometry ArrowUp = Geometry.Parse("M11 20V7.8l-5.6 5.6L4 12l8-8 8 8-1.4 1.4L13 7.8V20z");

    public static readonly Geometry ArrowDown = Geometry.Parse("M13 4v12.2l5.6-5.6L20 12l-8 8-8-8 1.4-1.4 5.6 5.6V4z");

    public static readonly Geometry Grip = Geometry.Parse("M8 4.5a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3z M16 4.5a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3z M8 10.5a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3z M16 10.5a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3z M8 16.5a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3z M16 16.5a1.5 1.5 0 1 1 0 3a1.5 1.5 0 1 1 0-3z");

    public static readonly Geometry Star = Geometry.Parse("M12 2.5l2.9 6.1 6.6.8-4.9 4.6 1.3 6.6L12 17.3l-5.9 3.3 1.3-6.6-4.9-4.6 6.6-.8z");

    public static readonly Geometry Clock = Geometry.Parse("M12 2a10 10 0 1 1 0 20a10 10 0 1 1 0-20z M12 4a8 8 0 1 0 0 16a8 8 0 1 0 0-16z M11 7h2v4.6l3.2 3.2-1.4 1.4-3.8-3.8z");

    public static readonly Geometry Archive = Geometry.Parse("M3 3h18v5H3z M4 9h16v12H4z M9 11v2h6v-2z");

    public static readonly Geometry Sparkle = Geometry.Parse("M12 2l2.1 5.9L20 10l-5.9 2.1L12 18l-2.1-5.9L4 10l5.9-2.1z M19 15l.9 2.1L22 18l-2.1.9L19 21l-.9-2.1L16 18l2.1-.9z");

    public static readonly Geometry Tag = Geometry.Parse("M3 3h9l9.4 9.4a1.5 1.5 0 0 1 0 2.1l-6.9 6.9a1.5 1.5 0 0 1-2.1 0L3 12z M7.5 5.5a2 2 0 1 0 0 4a2 2 0 1 0 0-4z");

    public static readonly Geometry Merge = Geometry.Parse("M6 3h2v4.6l4 4 4-4V3h2v5.4l-5 5V21h-2v-7.6l-5-5z");

    public static readonly Geometry Split = Geometry.Parse("M11 3h2v7.6l5 5V21h-2v-4.6l-4-4-4 4V21H6v-5.4l5-5z");

    public static readonly Geometry Link = Geometry.Parse("M10.6 13.4a1 1 0 0 1 0-1.4l3.5-3.5a1 1 0 0 1 1.4 1.4l-3.5 3.5a1 1 0 0 1-1.4 0z M7.1 11.3l-1.8 1.8a3.5 3.5 0 0 0 5 5l1.8-1.8 1.4 1.4-1.8 1.8a5.5 5.5 0 0 1-7.8-7.8l1.8-1.8z M16.9 12.7l1.8-1.8a3.5 3.5 0 0 0-5-5l-1.8 1.8-1.4-1.4 1.8-1.8a5.5 5.5 0 0 1 7.8 7.8l-1.8 1.8z");

    public static readonly Geometry Warning = Geometry.Parse("M12 2.5L1.5 21h21z M11 9h2v6h-2z M11 16.5h2v2h-2z");

    public static readonly Geometry Info = Geometry.Parse("M12 2a10 10 0 1 1 0 20a10 10 0 1 1 0-20z M11 10.5v6.5h2v-6.5z M11 7v2h2V7z");

    public static readonly Geometry Folder = Geometry.Parse("M3 5a2 2 0 0 1 2-2h5l2 2h7a2 2 0 0 1 2 2v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z M5 9v9h14V9z");

    public static readonly Geometry Upload = Geometry.Parse("M11 16V7.8L7.4 11.4 6 10l6-6 6 6-1.4 1.4L13 7.8V16z M4 18h16v2H4z");

    public static readonly Geometry Trophy = Geometry.Parse("M7 3h10v2h4v3a4 4 0 0 1-4 4h-.3A5 5 0 0 1 13 15v3h3v2H8v-2h3v-3a5 5 0 0 1-3.7-3H7a4 4 0 0 1-4-4V5h4z M5 7v1a2 2 0 0 0 2 2V7z M17 7v3a2 2 0 0 0 2-2V7z");

    public static readonly Geometry Shuffle = Geometry.Parse("M10.6 9.2L5.4 4 4 5.4l5.2 5.2z M14.5 4l2 2L4 18.6 5.4 20 18 7.5l2 2V4z M14.8 13.4l-1.4 1.4 3.1 3.1-2 2.1H20v-5.5l-2 2z");

    public static readonly Geometry Play = Geometry.Parse("M7 4.5v15l12.5-7.5z");

    public static readonly Geometry Pause = Geometry.Parse("M6 5h4v14H6z M14 5h4v14h-4z");

    /// <summary>Two rings that meet in the middle: a game that never ends.</summary>
    public static readonly Geometry Endless = Geometry.Parse("M7.5 7.5a4.5 4.5 0 1 1 0 9a4.5 4.5 0 1 1 0-9z M7.5 9.6a2.4 2.4 0 1 0 0 4.8a2.4 2.4 0 1 0 0-4.8z M16.5 7.5a4.5 4.5 0 1 1 0 9a4.5 4.5 0 1 1 0-9z M16.5 9.6a2.4 2.4 0 1 0 0 4.8a2.4 2.4 0 1 0 0-4.8z");

    public static readonly Geometry Home = Geometry.Parse("M12 3l10 9h-3v9h-5v-6h-4v6H5v-9H2z");

    public static readonly Geometry Charts = Geometry.Parse("M4 13h4v8H4z M10 3h4v18h-4z M16 9h4v12h-4z");

    public static readonly Geometry Activity = Geometry.Parse("M3 12h4l3-8 4 16 3-8h4v2h-2.6L14 22 10 6l-1.6 6.6L7.6 14H3z");

    /// <summary>A sized, coloured icon control.</summary>
    public static PathIcon Glyph(Geometry data, double size = 16, IBrush? brush = null)
    {
        var icon = new PathIcon { Data = data, Width = size, Height = size };
        if (brush is not null)
            icon.Foreground = brush;
        return icon;
    }
}
