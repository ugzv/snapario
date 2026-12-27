using SkiaSharp;
using Snapario.Core;

namespace Snapario.Core.Tests;

public class IconsTests
{
    /// <summary>An icon without a drawing would only fail once its menu or button is opened.</summary>
    [Fact]
    public void EveryIconIsDrawnInsideItsSquareAtEverySize()
    {
        foreach (var (glyph, bold) in Enum.GetValues<Glyph>().Select(g => (g, false)).Concat(Icons.Bolder.Select(g => (g, true))))
            foreach (var pixels in new[] { 12.0, 16, 20, 24, 25, 28, 30, 32, 35, 36, 40, 48, 50 })
            {
                var bounds = Icons.Shape(glyph, pixels, bold).Bounds;
                Assert.False(bounds.IsEmpty, $"{glyph} at {pixels} is empty");
                Assert.True(bounds.Left >= -0.5 && bounds.Top >= -0.5 && bounds.Right <= pixels + 0.5 && bounds.Bottom <= pixels + 0.5,
                    $"{glyph} at {pixels} reaches out of its square: {bounds}");
            }
    }

    /// <summary>A line that falls between two pixels is grey and twice as wide, which is what made the old icons look off.</summary>
    [Theory]
    [InlineData(12, 3)]
    [InlineData(16, 3)]
    [InlineData(20, 3)]
    [InlineData(24, 6)]
    [InlineData(28, 6)]
    [InlineData(40, 9)]
    public void AStraightLineFillsWholePixels(int pixels, int solid)
    {
        using var bitmap = new SKBitmap(pixels, pixels);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        Icons.Draw(canvas, Glyph.Window, pixels / 2.0, pixels / 2.0, pixels, SKColors.Black);
        var middle = Enumerable.Range(0, pixels).Select(y => (int)bitmap.GetPixel(pixels / 2, y).Red).ToList();
        // The top edge, the line under it and the bottom edge, each solid and with no grey beside it.
        Assert.Equal(solid, middle.Count(level => level < 40));
        Assert.Equal(pixels - solid, middle.Count(level => level > 215));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(25)]
    [InlineData(30)]
    [InlineData(35)]
    [InlineData(40)]
    public void ABoldLineFillsWholePixels(int pixels)
    {
        using var bitmap = new SKBitmap(pixels, pixels);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        Icons.Draw(canvas, Glyph.Window, pixels / 2.0, pixels / 2.0, pixels, SKColors.Black, bold: true);
        // Its edges and the end of its solid top, down the middle: nothing between black and white.
        Assert.DoesNotContain(Enumerable.Range(0, pixels), y => bitmap.GetPixel(pixels / 2, y).Red is > 40 and < 215);
    }
}
