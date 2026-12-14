using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Imaging;
using GameLibrary.Domain;

namespace GameLibrary.Desktop.Controls;

/// <summary>Sizes its child to a fixed width-to-height ratio, filling the available width.</summary>
internal sealed class AspectBox : Decorator
{
    public static readonly StyledProperty<double> RatioProperty = AvaloniaProperty.Register<AspectBox, double>(nameof(Ratio), 460d / 215d);

    static AspectBox() => AffectsMeasure<AspectBox>(RatioProperty);

    public double Ratio
    {
        get => GetValue(RatioProperty);
        set => SetValue(RatioProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 240 : availableSize.Width;
        var size = new Size(width, width / Ratio);
        Child?.Measure(size);
        return size;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = new Size(finalSize.Width, finalSize.Width / Ratio);
        Child?.Arrange(new Rect(size));
        return size;
    }
}

/// <summary>What a cover looks like at this moment, to be drawn somewhere else.</summary>
internal sealed record CoverPicture(IImage? Image, IBrush? Background)
{
    public void Draw(DrawingContext context, Rect area)
    {
        if (Background is not null)
            context.DrawRectangle(Background, null, area);
        if (Image is not { Size: { Width: > 0, Height: > 0 } size } image)
            return;
        // Fills the area and crops what does not fit, as the cover itself does.
        var scale = Math.Max(area.Width / size.Width, area.Height / size.Height);
        var shown = new Size(area.Width / scale, area.Height / scale);
        context.DrawImage(image, new Rect(new Point((size.Width - shown.Width) / 2, (size.Height - shown.Height) / 2), shown), area);
    }
}

/// <summary>
/// A game's cover. Until (or unless) the image is available it shows the title's initials over a gradient
/// tinted by the cover's colour, so a missing cover still looks deliberate. The image fades in when ready.
/// </summary>
internal sealed class CoverView : Border
{
    public static readonly StyledProperty<string?> SourceProperty = AvaloniaProperty.Register<CoverView, string?>(nameof(Source));
    public static readonly StyledProperty<string?> TitleProperty = AvaloniaProperty.Register<CoverView, string?>(nameof(Title));
    public static readonly StyledProperty<uint?> AccentProperty = AvaloniaProperty.Register<CoverView, uint?>(nameof(Accent));
    public static readonly StyledProperty<GameId?> GameProperty = AvaloniaProperty.Register<CoverView, GameId?>(nameof(Game));
    public static readonly StyledProperty<double> MonogramSizeProperty = AvaloniaProperty.Register<CoverView, double>(nameof(MonogramSize), 30);

    /// <summary>Raised with the colour drawn from a cover that had none recorded, so it can be remembered.</summary>
    public static event Action<GameId, Color>? AccentDiscovered;

    private readonly Image _image;
    private readonly TextBlock _monogram;
    private int _generation;
    private Timeline? _flip;
    private GameId? _placeholder;

    public CoverView()
    {
        ClipToBounds = true;
        _monogram = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = FontWeight.Bold,
            Foreground = Palette.Brush(Colors.White, 0.9),
            LetterSpacing = 1,
        };
        _image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        _image.Animate(() => [Motion.Double(OpacityProperty, Motion.Gentle)]);
        Child = new Panel { Children = { _monogram, _image } };
        Paint();
    }

    public string? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public uint? Accent
    {
        get => GetValue(AccentProperty);
        set => SetValue(AccentProperty, value);
    }

    /// <summary>The game shown, so a newly drawn accent can be remembered against it.</summary>
    public GameId? Game
    {
        get => GetValue(GameProperty);
        set => SetValue(GameProperty, value);
    }

    public double MonogramSize
    {
        get => GetValue(MonogramSizeProperty);
        set => SetValue(MonogramSizeProperty, value);
    }

    internal bool IsFlipping => _flip?.IsPlaying == true;

    public CoverPicture Picture => new(_image.Source, Background);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
            _ = LoadAsync(Source);
        else if (change.Property == GameProperty && string.IsNullOrEmpty(Source))
            _placeholder = Game;
        else if (change.Property == TitleProperty || change.Property == AccentProperty || change.Property == MonogramSizeProperty)
            Paint();
    }

    private void Paint()
    {
        var accent = Accent is { } argb ? Color.FromUInt32(argb) : FromTitle(Title);
        var hsv = accent.ToHsv();
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(HsvColor.ToRgb(hsv.H, Math.Min(hsv.S, 0.6), 0.42), 0),
                new GradientStop(HsvColor.ToRgb((hsv.H + 24) % 360, Math.Min(hsv.S, 0.55), 0.2), 1),
            },
        };
        _monogram.FontSize = MonogramSize;
        _monogram.Text = Monogram(Title);
    }

    private async Task LoadAsync(string? source)
    {
        var generation = ++_generation;
        _flip?.Stop();
        _image.IsVisible = true;
        _image.RenderTransform = null;
        _monogram.RenderTransform = null;
        _monogram.Opacity = 1;
        _image.Opacity = 0;
        _image.Source = null;
        if (string.IsNullOrEmpty(source))
        {
            _placeholder = Game;
            return;
        }
        var discover = IsLoaded && Bounds.Width > 0 && Game == _placeholder && Game.HasValue;
        _placeholder = null;

        var cover = await CoverImages.LoadAsync(source);
        if (generation != _generation || cover is null)
            return;

        _image.Source = cover.Bitmap;
        _image.Opacity = 1;
        if (discover && Motion.IsEnabled && IsLoaded)
        {
            Sound.Play(Cue.Flip);
            var turn = new ScaleTransform();
            _monogram.RenderTransform = _image.RenderTransform = turn;
            (_flip ??= new Timeline(this)).Play(TimeSpan.FromMilliseconds(470), elapsed =>
            {
                var x = Math.Cos(Math.PI * elapsed.TotalMilliseconds / 470);
                turn.ScaleX = Math.Abs(x);
                _monogram.Opacity = x > 0 ? 1 : 0;
                _image.IsVisible = x <= 0;
            }, () =>
            {
                _image.IsVisible = true;
                _image.RenderTransform = _monogram.RenderTransform = null;
                _monogram.Opacity = 0;
            });
        }
        if (Accent is null)
        {
            SetCurrentValue(AccentProperty, cover.Accent.ToUInt32());
            if (Game is { } game)
                AccentDiscovered?.Invoke(game, cover.Accent);
        }
    }

    internal static string Monogram(string? title) => string.Concat((title ?? string.Empty)
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(word => char.IsLetterOrDigit(word[0]))
        .Take(2)
        .Select(word => char.ToUpperInvariant(word[0])));

    /// <summary>A stable, pleasant hue derived from the title, for games without a cover colour.</summary>
    internal static Color FromTitle(string? title)
    {
        var hash = 17u;
        foreach (var character in title ?? string.Empty)
            hash = unchecked(hash * 31 + character);
        return HsvColor.ToRgb(hash % 360, 0.5, 0.75);
    }
}
