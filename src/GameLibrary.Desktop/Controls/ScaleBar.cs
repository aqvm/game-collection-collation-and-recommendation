using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GameLibrary.Desktop.Design;

namespace GameLibrary.Desktop.Controls;

/// <summary>
/// A place between two poles. A sure value is a solid marker; a guess is a hollow one, so it never reads as
/// a fact; a person's correction is drawn in the accent colour, because it outranks every source.
/// </summary>
internal sealed class ScaleBar : Control
{
    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<ScaleBar, double>(nameof(Value), 0.5);
    public static readonly StyledProperty<bool> IsGuessProperty = AvaloniaProperty.Register<ScaleBar, bool>(nameof(IsGuess));
    public static readonly StyledProperty<bool> IsCorrectedProperty = AvaloniaProperty.Register<ScaleBar, bool>(nameof(IsCorrected));

    /// <summary>What the bar is about. A bar for the same thing starts where the last one stood, so a correction is seen to move it.</summary>
    public static readonly StyledProperty<object?> KeyProperty = AvaloniaProperty.Register<ScaleBar, object?>(nameof(Key));

    private const double Marker = 6;
    private const int Remembered = 24;
    private static readonly Dictionary<object, double> Stood = [];

    private readonly Spring _halo = new(Feel.Settling);
    private readonly Spring _at = new(Feel.Settling, 0.5);
    private readonly SpringDriver _driver;

    private static readonly IBrush Track = Palette.Brush(Palette.Hairline);
    private static readonly IPen Tick = new Pen(Palette.Brush(Palette.TextFaint, 0.6), 1);
    private static readonly IBrush Solid = Palette.Brush(Palette.Text);
    private static readonly IBrush Corrected = Palette.Brush(Palette.Accent);
    private static readonly IBrush Hollow = Palette.Brush(Palette.Surface);
    private static readonly IPen GuessRing = new Pen(Palette.Brush(Palette.TextFaint), 1.5, new DashStyle([2, 1.5], 0));
    private static readonly IPen Ring = new Pen(Palette.Brush(Palette.Surface), 2);

    static ScaleBar() => AffectsRender<ScaleBar>(ValueProperty, IsGuessProperty, IsCorrectedProperty);

    public ScaleBar() => _driver = new SpringDriver(this, InvalidateVisual, _at, _halo);

    public object? Key
    {
        get => GetValue(KeyProperty);
        set => SetValue(KeyProperty, value);
    }

    /// <summary>Where the marker is drawn, which is on its way to the value after a change.</summary>
    internal double Shown => _at.Value;

    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool IsGuess
    {
        get => GetValue(IsGuessProperty);
        set => SetValue(IsGuessProperty, value);
    }

    public bool IsCorrected
    {
        get => GetValue(IsCorrectedProperty);
        set => SetValue(IsCorrectedProperty, value);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Begin();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (TopLevel.GetTopLevel(this) is null)
            return;
        if (change.Property == KeyProperty)
            Begin();
        else if (change.Property == ValueProperty)
            Slide();
    }

    private void Begin()
    {
        _at.Jump(Key is { } key && Stood.TryGetValue(key, out var stood) ? stood : 0.5);
        Slide();
    }

    private void Slide()
    {
        if (Motion.IsEnabled && Key is { } previous && Stood.TryGetValue(previous, out var old) && old != Value)
            _halo.Kick(27 * Motion.Energy);
        _at.Target = Value;
        _driver.Wake();
        if (Key is not { } key)
            return;
        // Only what was on screen a moment ago matters, so the memory is small and simply starts again.
        if (Stood.Count >= Remembered && !Stood.ContainsKey(key))
            Stood.Clear();
        Stood[key] = Value;
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 160 : availableSize.Width, Marker * 2 + 2);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width - Marker * 2;
        if (width <= 0)
            return;
        var middle = Bounds.Height / 2;
        context.DrawRectangle(Track, null, new Rect(Marker, middle - 2, width, 4), 2, 2);
        context.DrawLine(Tick, new Point(Marker + width / 2, middle - 4), new Point(Marker + width / 2, middle + 4));

        var centre = new Point(Marker + width * Math.Clamp(_at.Value, 0, 1), middle);
        if (_halo.Value > 0 && Motion.IsEnabled)
        {
            var alpha = Math.Min(1, _halo.Value);
            context.DrawEllipse(Palette.Brush(Palette.AccentHover, alpha * 0.34), null, centre, Marker + alpha * 17, Marker + alpha * 9);
        }
        if (IsCorrected)
            context.DrawEllipse(Corrected, Ring, centre, Marker, Marker);
        else if (IsGuess)
            context.DrawEllipse(Hollow, GuessRing, centre, Marker - 1, Marker - 1);
        else
            context.DrawEllipse(Solid, Ring, centre, Marker, Marker);
    }
}
