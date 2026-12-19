using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// The visual vocabulary: a deep, quiet ink palette that lets cover art supply the colour, one indigo accent
/// for intent, and a distinct hue for each lifecycle state. Every surface and text colour is chosen for
/// at least WCAG AA contrast against the surfaces it sits on.
/// </summary>
internal static class Palette
{
    public static readonly Color Ink = Color.Parse("#0B0E13");
    public static readonly Color Canvas = Color.Parse("#10141B");
    public static readonly Color Surface = Color.Parse("#161B24");
    public static readonly Color Raised = Color.Parse("#1D2430");
    public static readonly Color Overlay = Color.Parse("#252E3D");
    public static readonly Color Hairline = Color.Parse("#1FFFFFFF");
    public static readonly Color Divider = Color.Parse("#14FFFFFF");

    public static readonly Color Text = Color.Parse("#F1F4F9");
    public static readonly Color TextMuted = Color.Parse("#AEB6C6");
    public static readonly Color TextFaint = Color.Parse("#848DA0");

    public static readonly Color Accent = Color.Parse("#7C86FF");
    public static readonly Color AccentHover = Color.Parse("#949DFF");
    public static readonly Color AccentPressed = Color.Parse("#6570F0");
    public static readonly Color AccentText = Color.Parse("#0B0E13");
    public static readonly Color AccentSoft = Color.Parse("#267C86FF");

    public static readonly Color Positive = Color.Parse("#4ADE80");
    public static readonly Color Warning = Color.Parse("#FBBF24");
    public static readonly Color Danger = Color.Parse("#F87171");

    public static Color For(LifecycleState state) => state switch
    {
        LifecycleState.Playing => Color.Parse("#4ADE80"),
        LifecycleState.Paused => Color.Parse("#FB923C"),
        LifecycleState.Unplayed => Color.Parse("#60A5FA"),
        LifecycleState.Done => Color.Parse("#F5C451"),
        LifecycleState.Abandoned => Color.Parse("#F87171"),
        LifecycleState.Endless => Color.Parse("#2DD4BF"),
        LifecycleState.Playtest => Color.Parse("#A3ADC2"),
        _ => Color.Parse("#848DA0"),
    };

    /// <summary>Halfway to white: a colour as light, rather than as paint.</summary>
    public static Color Lighter(Color color) => Color.FromRgb((byte)((color.R + 255) / 2), (byte)((color.G + 255) / 2), (byte)((color.B + 255) / 2));

    public static IImmutableSolidColorBrush Brush(Color color) => new ImmutableSolidColorBrush(color);

    public static IImmutableSolidColorBrush Brush(Color color, double opacity) => new ImmutableSolidColorBrush(color, opacity);
}

internal static class Space
{
    public const double XS = 4;
    public const double S = 8;
    public const double M = 12;
    public const double L = 16;
    public const double XL = 24;
    public const double XXL = 32;

    public static Thickness All(double value) => new(value);

    public static Thickness Pad(double horizontal, double vertical) => new(horizontal, vertical);
}

internal static class Radius
{
    public static readonly CornerRadius Small = new(6);
    public static readonly CornerRadius Medium = new(10);
    public static readonly CornerRadius Large = new(14);
    public static readonly CornerRadius Pill = new(999);
}

internal static class TypeScale
{
    public const double Display = 28;
    public const double Title = 20;
    public const double Heading = 15;
    public const double Body = 13.5;
    public const double Caption = 12;
    public const double Overline = 11;
}

internal static class Shadows
{
    public static readonly BoxShadows Card = BoxShadows.Parse("0 6 18 0 #59000000");
    public static readonly BoxShadows Lifted = BoxShadows.Parse("0 14 34 0 #80000000");
    public static readonly BoxShadows Dialog = BoxShadows.Parse("0 24 60 0 #A6000000");
}
