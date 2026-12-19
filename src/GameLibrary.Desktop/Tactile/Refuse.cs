using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Tactile;

/// <summary>
/// The answer "no" has a body too. Something refused shakes its head: a quick side-to-side that dies away, with a
/// short low "uh-uh". Text styled <c>refusal</c> does it whenever it starts to say something, so a form that turns
/// down what was typed says so the moment it happens, wherever its message sits. With motion reduced only the sound
/// and the message remain.
/// </summary>
internal static class Refuse
{
    private const double Length = 0.48;
    private static readonly ConditionalWeakTable<Control, Shaker> Shakers = [];
    private static bool _installed;

    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((text, e) =>
        {
            if (!text.Classes.Contains("refusal") || string.IsNullOrEmpty(e.NewValue as string) || Equals(e.OldValue, e.NewValue)) return;
            Sound.Play(Cue.Refuse);
            Shell.Announcer.Say(text, (string)e.NewValue!, urgent: true);
            // The message usually sits in the form it is about, so the form shakes with it.
            Shake(text.Parent as Control ?? text);
        });
    }

    /// <summary>
    /// Shakes a control's drawing from side to side. Its place for clicks does not move. A transform the control
    /// already has, from its theme or its own motion, keeps working underneath and is given back afterwards.
    /// </summary>
    public static void Shake(Control control, double strength = 1)
    {
        if (!Motion.IsEnabled) return;
        Shakers.GetValue(control, owner => new Shaker(owner)).Start(strength);
    }

    /// <summary>Whether a control is shaking now, for tests.</summary>
    internal static bool IsShaking(Control control) => Shakers.TryGetValue(control, out var shaker) && shaker.Running;

    private sealed class Shaker(Control owner)
    {
        private readonly TranslateTransform _shift = new();
        private TransformGroup? _group;
        private ITransform? _before;
        private bool _wasLocal;
        private long _start;
        private double _strength;
        public bool Running { get; private set; }

        public void Start(double strength)
        {
            _start = Environment.TickCount64;
            _strength = strength;
            if (Running) return;
            Running = true;
            _wasLocal = owner.IsSet(Visual.RenderTransformProperty);
            _before = owner.RenderTransform;
            _group = new TransformGroup();
            if (_before is Transform underneath) _group.Children.Add(underneath);
            _group.Children.Add(_shift);
            owner.RenderTransform = _group;
            TopLevel.GetTopLevel(owner)?.RequestAnimationFrame(Frame);
            // Frames stop while a window is minimised, so the clock alone also ends it.
            Avalonia.Threading.DispatcherTimer.RunOnce(() => Frame(default), TimeSpan.FromSeconds(Length + 0.3));
        }

        private void Frame(TimeSpan _)
        {
            if (!Running) return;
            var t = (Environment.TickCount64 - _start) / 1000.0;
            if (t >= Length || !Motion.IsEnabled || TopLevel.GetTopLevel(owner) is not { } top)
            {
                Finish();
                return;
            }
            var amplitude = Math.Min(16, 7 * _strength * Math.Sqrt(Motion.Energy));
            _shift.X = amplitude * Math.Exp(-t * 7.5) * Math.Sin(t * Math.Tau * 8.5);
            top.RequestAnimationFrame(Frame);
        }

        private void Finish()
        {
            Running = false;
            _shift.X = 0;
            // Give back what was there, unless something else has replaced the transform meanwhile.
            if (owner.RenderTransform == _group)
            {
                if (_group is not null) _group.Children.Clear();
                if (_wasLocal) owner.RenderTransform = _before;
                else owner.ClearValue(Visual.RenderTransformProperty);
            }
            _group = null;
            _before = null;
        }
    }
}
