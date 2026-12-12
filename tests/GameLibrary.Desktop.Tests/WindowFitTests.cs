using Avalonia;
using GameLibrary.Desktop.Shell;

namespace GameLibrary.Desktop.Tests;

public sealed class WindowFitTests
{
    private const double TitleBar = 32;

    [Theory]
    [InlineData(1920, 1020, 1.25)] // A 1080p screen at 125%, where the title bar used to open off screen.
    [InlineData(1920, 1008, 1.5)]
    [InlineData(1366, 720, 1)]
    [InlineData(2560, 1392, 1)]
    public void The_window_and_its_title_bar_fit_the_screen(int width, int height, double scaling)
    {
        var (opening, minimum) = WindowFit.For(new PixelSize(width, height), scaling);

        Assert.True((opening.Height + TitleBar) * scaling <= height);
        Assert.True(opening.Width * scaling <= width);
        Assert.True(minimum.Height <= opening.Height && minimum.Width <= opening.Width, "A larger minimum would push the window back off screen.");
    }

    [Fact]
    public void A_roomy_screen_gets_the_preferred_size()
        => Assert.Equal(new Size(1440, 900), WindowFit.For(new PixelSize(1920, 1032), 1).Opening);
}
