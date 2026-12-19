using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace GameLibrary.Desktop.Design;

/// <summary>
/// The application theme: Fluent's dark variant retuned to the palette, then a handful of named style
/// classes. Views compose these classes rather than setting colours inline, so the look lives in one place.
/// </summary>
internal static class Theme
{
    public static FluentTheme Fluent()
    {
        var theme = new FluentTheme();
        theme.Palettes[ThemeVariant.Dark] = new ColorPaletteResources
        {
            Accent = Palette.Accent,
            RegionColor = Palette.Canvas,
            AltHigh = Palette.Ink,
            BaseHigh = Palette.Text,
            BaseMediumHigh = Palette.TextMuted,
            BaseMedium = Palette.TextFaint,
            ChromeMediumLow = Palette.Surface,
            ChromeMedium = Palette.Raised,
            ChromeLow = Palette.Surface,
            ChromeHigh = Palette.Overlay,
            ChromeAltLow = Palette.Text,
            ErrorText = Palette.Danger,
        };
        return theme;
    }

    public static Styles Styles() =>
    [
        Global(),
        Text(),
        Buttons(),
        Surfaces(),
        Inputs(),
    ];

    private static Styles Global() =>
    [
        new Style(x => x.OfType<Window>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Canvas)),
                new Setter(TemplatedControl.ForegroundProperty, Palette.Brush(Palette.Text)),
                new Setter(TemplatedControl.FontSizeProperty, TypeScale.Body),
            },
        },
        new Style(x => x.OfType<ScrollViewer>())
        {
            Setters = { new Setter(ScrollViewer.IsScrollChainingEnabledProperty, true) },
        },
        new Style(x => x.OfType<ToolTip>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Overlay)),
                new Setter(TemplatedControl.ForegroundProperty, Palette.Brush(Palette.Text)),
                new Setter(TemplatedControl.BorderBrushProperty, Palette.Brush(Palette.Hairline)),
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
            },
        },
    ];

    private static Styles Text() =>
    [
        TextClass("display", TypeScale.Display, FontWeight.Bold, Palette.Text, letterSpacing: -0.4),
        TextClass("title", TypeScale.Title, FontWeight.SemiBold, Palette.Text, letterSpacing: -0.2),
        TextClass("heading", TypeScale.Heading, FontWeight.SemiBold, Palette.Text),
        TextClass("body", TypeScale.Body, FontWeight.Normal, Palette.Text),
        TextClass("caption", TypeScale.Caption, FontWeight.Normal, Palette.TextMuted),
        TextClass("overline", TypeScale.Overline, FontWeight.SemiBold, Palette.TextFaint, letterSpacing: 0.8),
        new Style(x => x.OfType<TextBlock>().Class("muted")) { Setters = { new Setter(TextBlock.ForegroundProperty, Palette.Brush(Palette.TextMuted)) } },
        new Style(x => x.OfType<TextBlock>().Class("faint")) { Setters = { new Setter(TextBlock.ForegroundProperty, Palette.Brush(Palette.TextFaint)) } },
        new Style(x => x.OfType<TextBlock>().Class("strong")) { Setters = { new Setter(TextBlock.FontWeightProperty, FontWeight.SemiBold) } },
        new Style(x => x.OfType<TextBlock>().Class("danger")) { Setters = { new Setter(TextBlock.ForegroundProperty, Palette.Brush(Palette.Danger)) } },
        new Style(x => x.OfType<TextBlock>().Class("positive")) { Setters = { new Setter(TextBlock.ForegroundProperty, Palette.Brush(Palette.Positive)) } },
        new Style(x => x.OfType<TextBlock>().Class("wrap")) { Setters = { new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap) } },
        new Style(x => x.OfType<TextBlock>().Class("trim")) { Setters = { new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis) } },
    ];

    private static Style TextClass(string name, double size, FontWeight weight, Color color, double letterSpacing = 0) => new(x => x.OfType<TextBlock>().Class(name))
    {
        Setters =
        {
            new Setter(TextBlock.FontSizeProperty, size),
            new Setter(TextBlock.FontWeightProperty, weight),
            new Setter(TextBlock.ForegroundProperty, Palette.Brush(color)),
            new Setter(TextBlock.LetterSpacingProperty, letterSpacing),
        },
    };

    private static Styles Buttons()
    {
        var styles = new Styles
        {
            new Style(x => x.OfType<Button>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
                    new Setter(TemplatedControl.PaddingProperty, Space.Pad(14, 7)),
                    new Setter(TemplatedControl.FontWeightProperty, FontWeight.Medium),
                    new Setter(InputElement.CursorProperty, new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)),
                    new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Button>((_, names) => Pressable(names))),
                },
            },
            new Style(x => x.OfType<ToggleButton>())
            {
                Setters =
                {
                    new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<ToggleButton>((_, names) => Pressable(names))),
                    new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
                    new Setter(InputElement.CursorProperty, new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand)),
                },
            },
        };

        // Touch moves what is drawn. Fluent's own pressed shrink would move the place to press with it.
        styles.Add(Unmoved(x => x.OfType<Button>().Class(":pressed")));
        styles.Add(Unmoved(x => x.OfType<ToggleButton>().Class(":pressed")));

        AddButtonClass(styles, "primary", Palette.Accent, Palette.AccentHover, Palette.AccentPressed, Palette.AccentText);
        AddButtonClass(styles, "subtle", Palette.Raised, Palette.Overlay, Palette.Surface, Palette.Text);
        AddButtonClass(styles, "ghost", Colors.Transparent, Color.Parse("#14FFFFFF"), Color.Parse("#0CFFFFFF"), Palette.TextMuted, hoverForeground: Palette.Text);
        // Sits over cover art, so it carries its own dark backing to stay legible on any image.
        AddButtonClass(styles, "pane-close", Color.Parse("#B30B0D14"), Color.Parse("#E61A1D2A"), Color.Parse("#CC0B0D14"), Palette.Text);
        AddButtonClass(styles, "danger", Color.Parse("#26F87171"), Color.Parse("#40F87171"), Color.Parse("#1AF87171"), Palette.Danger);

        styles.Add(new Style(x => x.OfType<Button>().Class("icon"))
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, Space.All(7)),
                new Setter(Layoutable.MinWidthProperty, 32d),
                new Setter(Layoutable.MinHeightProperty, 32d),
            },
        });
        styles.Add(new Style(x => x.OfType<Button>().Class("small"))
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, Space.Pad(10, 4)),
                new Setter(TemplatedControl.FontSizeProperty, TypeScale.Caption),
            },
        });

        // Sits in a line of small text and reads as part of it, but can be pressed.
        AddButtonClass(styles, "link", Colors.Transparent, Colors.Transparent, Colors.Transparent, Palette.TextMuted, hoverForeground: Palette.AccentHover);
        styles.Add(new Style(x => x.OfType<Button>().Class("link"))
        {
            Setters =
            {
                new Setter(TemplatedControl.PaddingProperty, new Thickness(0)),
                new Setter(TemplatedControl.FontSizeProperty, TypeScale.Caption),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.Normal),
                new Setter(Layoutable.MinHeightProperty, 0d),
            },
        });

        // Chips: pill-shaped toggles for filters and lifecycle choices.
        styles.Add(new Style(x => x.OfType<ToggleButton>().Class("chip"))
        {
            Setters =
            {
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Pill),
                new Setter(TemplatedControl.PaddingProperty, Space.Pad(12, 5)),
                new Setter(TemplatedControl.FontSizeProperty, TypeScale.Caption),
                new Setter(TemplatedControl.FontWeightProperty, FontWeight.Medium),
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Surface)),
                new Setter(TemplatedControl.BorderBrushProperty, Palette.Brush(Palette.Hairline)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(1)),
                new Setter(TemplatedControl.ForegroundProperty, Palette.Brush(Palette.TextMuted)),
            },
        });
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("chip").Class(":pointerover"), Palette.Raised, Palette.Text, Palette.Hairline));
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("chip").Class(":checked"), Palette.AccentSoft, Palette.Text, Palette.Accent));
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("chip").Class(":checked").Class(":pointerover"), Color.Parse("#337C86FF"), Palette.Text, Palette.AccentHover));

        // Navigation items in the sidebar.
        styles.Add(new Style(x => x.OfType<ToggleButton>().Class("nav"))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Brushes.Transparent),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
                new Setter(TemplatedControl.ForegroundProperty, Palette.Brush(Palette.TextMuted)),
                new Setter(TemplatedControl.PaddingProperty, Space.Pad(12, 9)),
                new Setter(Layoutable.HorizontalAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(ContentControl.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch),
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
            },
        });
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("nav").Class(":pointerover"), Color.Parse("#0FFFFFFF"), Palette.Text, Colors.Transparent));
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("nav").Class(":checked"), Palette.Raised, Palette.Text, Colors.Transparent));
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("nav").Class(":checked").Class(":pointerover"), Palette.Overlay, Palette.Text, Colors.Transparent));
        styles.Add(Presenter(x => x.OfType<ToggleButton>().Class("nav").Class(":pressed"), Palette.Surface, Palette.Text, Colors.Transparent));
        return styles;
    }

    private static Style Unmoved(Func<Selector?, Selector> pressed) => new(pressed) { Setters = { new Setter(Visual.RenderTransformProperty, null) } };

    /// <summary>
    /// Fluent's button with a clear backing behind what is drawn. The backing keeps the button's full size under the
    /// pointer while the drawing dips, so a press near the edge still counts.
    /// </summary>
    private static Panel Pressable(INameScope names)
    {
        var presenter = new ContentPresenter { Name = "PART_ContentPresenter", RecognizesAccessKey = true };
        foreach (var (part, owner) in new (AvaloniaProperty Part, AvaloniaProperty Owner)[]
        {
            (ContentPresenter.BackgroundProperty, TemplatedControl.BackgroundProperty),
            (ContentPresenter.BorderBrushProperty, TemplatedControl.BorderBrushProperty),
            (ContentPresenter.BorderThicknessProperty, TemplatedControl.BorderThicknessProperty),
            (ContentPresenter.CornerRadiusProperty, TemplatedControl.CornerRadiusProperty),
            (ContentPresenter.PaddingProperty, TemplatedControl.PaddingProperty),
            (ContentPresenter.ContentProperty, ContentControl.ContentProperty),
            (ContentPresenter.ContentTemplateProperty, ContentControl.ContentTemplateProperty),
            (ContentPresenter.HorizontalContentAlignmentProperty, ContentControl.HorizontalContentAlignmentProperty),
            (ContentPresenter.VerticalContentAlignmentProperty, ContentControl.VerticalContentAlignmentProperty),
        })
            presenter.Bind(part, new TemplateBinding(owner));
        names.Register(presenter.Name, presenter);
        return new Panel { Background = Brushes.Transparent, Children = { presenter } };
    }

    private static void AddButtonClass(Styles styles, string name, Color rest, Color hover, Color pressed, Color foreground, Color? hoverForeground = null)
    {
        styles.Add(new Style(x => x.OfType<Button>().Class(name))
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(rest)),
                new Setter(TemplatedControl.ForegroundProperty, Palette.Brush(foreground)),
                new Setter(TemplatedControl.BorderThicknessProperty, new Thickness(0)),
            },
        });
        styles.Add(Presenter(x => x.OfType<Button>().Class(name).Class(":pointerover"), hover, hoverForeground ?? foreground, Colors.Transparent));
        styles.Add(Presenter(x => x.OfType<Button>().Class(name).Class(":pressed"), pressed, hoverForeground ?? foreground, Colors.Transparent));
        styles.Add(Presenter(x => x.OfType<Button>().Class(name).Class(":disabled"), rest, Palette.TextFaint, Colors.Transparent, opacity: 0.55));
    }

    /// <summary>Fluent draws button states on the template's content presenter, so state styles target it directly.</summary>
    private static Style Presenter(Func<Selector?, Selector> owner, Color background, Color foreground, Color border, double opacity = 1) =>
        new(x => owner(x).Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters =
            {
                new Setter(ContentPresenter.BackgroundProperty, Palette.Brush(background)),
                new Setter(ContentPresenter.ForegroundProperty, Palette.Brush(foreground)),
                new Setter(ContentPresenter.BorderBrushProperty, Palette.Brush(border)),
                new Setter(Visual.OpacityProperty, opacity),
            },
        };

    private static Styles Surfaces() =>
    [
        new Style(x => x.OfType<Border>().Class("card"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Palette.Brush(Palette.Surface)),
                new Setter(Border.BorderBrushProperty, Palette.Brush(Palette.Divider)),
                new Setter(Border.BorderThicknessProperty, new Thickness(1)),
                new Setter(Border.CornerRadiusProperty, Radius.Large),
                new Setter(Decorator.PaddingProperty, Space.All(Space.XL)),
            },
        },
        new Style(x => x.OfType<Border>().Class("well"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Palette.Brush(Palette.Raised)),
                new Setter(Border.CornerRadiusProperty, Radius.Medium),
                new Setter(Decorator.PaddingProperty, Space.All(Space.L)),
            },
        },
        new Style(x => x.OfType<Border>().Class("pill"))
        {
            Setters =
            {
                new Setter(Border.CornerRadiusProperty, Radius.Pill),
                new Setter(Decorator.PaddingProperty, Space.Pad(8, 2)),
            },
        },
        new Style(x => x.OfType<Border>().Class("divider"))
        {
            Setters =
            {
                new Setter(Border.BackgroundProperty, Palette.Brush(Palette.Divider)),
                new Setter(Layoutable.HeightProperty, 1d),
            },
        },
    ];

    private static Styles Inputs() =>
    [
        new Style(x => x.OfType<Slider>().Template().OfType<Thumb>())
        {
            Setters =
            {
                new Setter(TemplatedControl.TemplateProperty, new FuncControlTemplate<Thumb>((_, _) => new SliderDrop())),
                new Setter(Visual.ClipToBoundsProperty, false),
            },
        },
        new Style(x => x.OfType<TextBox>())
        {
            Setters =
            {
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Surface)),
                new Setter(TemplatedControl.BorderBrushProperty, Palette.Brush(Palette.Hairline)),
                new Setter(TemplatedControl.PaddingProperty, Space.Pad(10, 7)),
            },
        },
        new Style(x => x.OfType<AutoCompleteBox>())
        {
            Setters =
            {
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Surface)),
                new Setter(TemplatedControl.BorderBrushProperty, Palette.Brush(Palette.Hairline)),
            },
        },
        new Style(x => x.OfType<AutoCompleteBox>().Descendant().OfType<TextBox>())
        {
            Setters =
            {
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Surface)),
                new Setter(TemplatedControl.BorderBrushProperty, Palette.Brush(Palette.Hairline)),
            },
        },
        new Style(x => x.OfType<ComboBox>())
        {
            Setters =
            {
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Small),
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Surface)),
                new Setter(TemplatedControl.BorderBrushProperty, Palette.Brush(Palette.Hairline)),
            },
        },
        new Style(x => x.OfType<ProgressBar>())
        {
            Setters =
            {
                new Setter(TemplatedControl.ForegroundProperty, Palette.Brush(Palette.Accent)),
                new Setter(TemplatedControl.BackgroundProperty, Palette.Brush(Palette.Overlay)),
                new Setter(Layoutable.MinHeightProperty, 4d),
                new Setter(Layoutable.HeightProperty, 4d),
                new Setter(TemplatedControl.CornerRadiusProperty, Radius.Pill),
            },
        },
    ];
}
