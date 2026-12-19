using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using GameLibrary.Desktop.Design;
using GameLibrary.Desktop.Markup;

namespace GameLibrary.Desktop.Tactile;

internal static class MenuFeedback
{
    public static void Dress(ContextMenu menu)
    {
        menu.Padding = new Thickness(5);
        menu.Background = Palette.Brush(Palette.Surface);
        menu.BorderBrush = Palette.Brush(Palette.Accent, 0.55);
        menu.BorderThickness = new Thickness(1);
        menu.CornerRadius = Radius.Medium;
        Decorate(menu.Items.OfType<MenuItem>());
    }

    private static void Decorate(IEnumerable<MenuItem> items)
    {
        var index = 0;
        foreach (var item in items)
        {
            var order = index++;
            var caption = item.Header?.ToString() ?? string.Empty;
            var label = Ui.Text(caption);
            var slide = new TranslateTransform();
            var pop = new ScaleTransform();
            var x = new Spring(Feel.Snappy);
            var scale = new Spring(Feel.Playful, 1);
            var driver = new SpringDriver(label, () =>
            {
                slide.X = x.Value;
                pop.ScaleX = Math.Clamp(scale.Value, 0.88, 1.10);
                pop.ScaleY = Math.Clamp(1 + (scale.Value - 1) * 0.42, 0.94, 1.06);
            }, x, scale);
            label.RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative);
            label.RenderTransform = new TransformGroup { Children = { pop, slide } };
            label.Margin = new Thickness(2, 3, 14, 3);
            item.Header = label;
            item.Labelled(caption);
            item.CornerRadius = Radius.Small;
            item.MinHeight = 34;
            item.Margin = new Thickness(2, 1);
            item.Loaded += (_, _) =>
            {
                if (!Motion.IsEnabled) return;
                x.Jump(-Math.Min(10, 3 + order) * Motion.Energy);
                x.Target = 0;
                driver.Wake();
            };

            void Highlight(bool on)
            {
                label.Foreground = Palette.Brush(on ? Palette.AccentHover : Palette.Text);
                if (!Motion.IsEnabled) return;
                x.Target = on ? 5 : 0;
                scale.Target = on ? 1.035 : 1;
                if (on) scale.Kick(1.5);
                driver.Wake();
            }

            item.PointerEntered += (_, _) => Highlight(true);
            item.PointerExited += (_, _) => Highlight(false);
            item.GotFocus += (_, _) => Highlight(true);
            item.LostFocus += (_, _) => Highlight(false);
            item.AddHandler(InputElement.PointerPressedEvent, (_, _) =>
            {
                if (!Motion.IsEnabled) return;
                scale.Kick(-5);
                driver.Wake();
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
            item.Click += (_, e) =>
            {
                if (e.Source != item) return;
                Sound.Play(Cue.Snap);
                ButtonSounds.Play(caption);
            };
            Decorate(item.Items.OfType<MenuItem>());
        }
    }
}
