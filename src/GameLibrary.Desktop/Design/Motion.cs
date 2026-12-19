using System.Runtime.InteropServices;
using Avalonia.Animation.Easings;
using GameLibrary.Application.Ports;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// Motion is a courtesy, never a requirement. Everything that moves runs on <see cref="Spring"/>s or a
/// <see cref="Timeline"/>, both of which honour "reduce motion" (the Windows setting or the app's own) by
/// arriving at once, including on controls that are already on screen.
/// </summary>
internal static partial class Motion
{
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
