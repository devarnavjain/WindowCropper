using WindowCropper.Models;
using Xunit;

namespace WindowCropper.Tests;

public class CropRectTests
{
    [Fact]
    public void FromScreenSelection_ValidOverlap_ComputesRelativeCrop()
    {
        var window = new PixelRect(100, 200, 1100, 900); // 1000 x 700
        var selection = new PixelRect(250, 350, 650, 700); // 400 x 350

        CropRect? crop = CropRect.FromScreenSelection(selection, window);

        Assert.NotNull(crop);
        Assert.Equal(new CropRect(150, 150, 400, 350), crop.Value);
    }

    [Fact]
    public void FromScreenSelection_SelectionExceedsWindow_ClipsToWindow()
    {
        var window = new PixelRect(100, 100, 500, 400); // 400 x 300
        var selection = new PixelRect(0, 50, 600, 450);

        CropRect? crop = CropRect.FromScreenSelection(selection, window);

        Assert.NotNull(crop);
        Assert.Equal(new CropRect(0, 0, 400, 300), crop.Value);
    }

    [Fact]
    public void FromScreenSelection_TooSmallOverlap_ReturnsNull()
    {
        var window = new PixelRect(100, 100, 500, 400);
        var selection = new PixelRect(120, 120, 130, 130); // 10 x 10 < 16

        CropRect? crop = CropRect.FromScreenSelection(selection, window);

        Assert.Null(crop);
    }

    [Fact]
    public void Resize_TopLeftAndBottomRight_RespectsWindowBoundsAndMinSize()
    {
        var crop = new CropRect(100, 100, 200, 200);

        // Shrink from left past minimum size (48)
        CropRect shrunk = crop.Resize(ResizeEdge.Left, dx: 500, dy: 0, windowWidth: 800, windowHeight: 600);
        Assert.Equal(48, shrunk.Width);
        Assert.Equal(300, shrunk.Right);

        // Expand right & bottom past window bounds
        CropRect expanded = crop.Resize(ResizeEdge.BottomRight, dx: 900, dy: 900, windowWidth: 800, windowHeight: 600);
        Assert.Equal(100, expanded.X);
        Assert.Equal(100, expanded.Y);
        Assert.Equal(800, expanded.Right);
        Assert.Equal(600, expanded.Bottom);
    }

    [Fact]
    public void ComputeHudBounds_ReturnsExpectedOuterAndInnerCutout()
    {
        var cropScreen = new PixelRect(200, 200, 600, 500); // 400 x 300
        var (outer, innerLocal) = CropRect.ComputeHudBounds(cropScreen, borderThickness: 6, topBarHeight: 28);

        Assert.Equal(new PixelRect(194, 166, 606, 506), outer);
        Assert.Equal(new PixelRect(6, 34, 406, 334), innerLocal);
    }
}
