using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using GameLibrary.Application.Ports;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// Motion is a courtesy, never a requirement. Every transition in the app is attached through
/// <see cref="Animate{T}"/>, so honouring "reduce motion" (the Windows setting or the app's own) removes
/// all of them at once, including on controls that are already on screen.
/// </summary>
internal static partial class Motion
{
    public static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(120);
    public static readonly TimeSpan Standard = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan Gentle = TimeSpan.FromMilliseconds(320);
    public static readonly Easing Ease = new CubicEaseOut();

    private static MotionPreference _preference = MotionPreference.System;

    public static event Action? Changed;

    public static JuiceLevel Level { get; private set; } = JuiceLevel.Standard;
    public static bool Wild => IsEnabled && Level >= JuiceLevel.Unrestrained;
    public static bool Deranged => IsEnabled && Level == JuiceLevel.Deranged;
    public static double Energy => Deranged ? 3 : Wild ? 1.65 : 1;

    public static void Configure(AppSettings settings)
    {
        Level = settings.Juice;
        Preference = settings.Motion;
        Sound.Configure(settings);
    }

    public static bool IsEnabled { get; private set; } = SystemAllowsAnimation();

    public static MotionPreference Preference
    {
        get => _preference;
        set
        {
            _preference = value;
            var enabled = Level != JuiceLevel.Reduced && value switch
            {
                MotionPreference.Full => true,
                MotionPreference.Reduced => false,
                _ => SystemAllowsAnimation(),
            };
            if (enabled == IsEnabled)
                return;
            IsEnabled = enabled;
            Changed?.Invoke();
        }
    }

    /// <summary>Attaches transitions that follow the motion preference for as long as the control is on screen.</summary>
    public static T Animate<T>(this T control, Func<Transitions> transitions) where T : Visual
    {
        void Apply() => control.Transitions = IsEnabled ? transitions() : null;

        control.AttachedToVisualTree += (_, _) => { Apply(); Changed += Apply; };
        control.DetachedFromVisualTree += (_, _) => Changed -= Apply;
        return control;
    }

    public static DoubleTransition Double(AvaloniaProperty<double> property, TimeSpan? duration = null)
        => new() { Property = property, Duration = duration ?? Standard, Easing = Ease };

    public static BrushTransition Brush(AvaloniaProperty property, TimeSpan? duration = null)
        => new() { Property = property, Duration = duration ?? Quick, Easing = Ease };

    public static BoxShadowsTransition Shadow(AvaloniaProperty property, TimeSpan? duration = null)
        => new() { Property = property, Duration = duration ?? Standard, Easing = Ease };

    public static TransformOperationsTransition Transform(TimeSpan? duration = null)
        => new() { Property = Visual.RenderTransformProperty, Duration = duration ?? Standard, Easing = Ease };

    private static bool SystemAllowsAnimation()
    {
        if (!OperatingSystem.IsWindows())
            return true;
        const uint GetClientAreaAnimation = 0x1042;
        return !SystemParametersInfo(GetClientAreaAnimation, 0, out var enabled, 0) || enabled;
    }

    [LibraryImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SystemParametersInfo(uint action, uint parameter, [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);
}
