using SkiaSharp;

namespace Snapario.Core.Tests;

public class TallPictureTests
{
    /// <summary>A line of text on the seam must be whole in one of the two stretches.</summary>
    [Fact]
    public void StretchesCoverEverythingAndOverlap()
    {
        Assert.Equal([(0, 900)], TallPicture.Stretches(900, 1500, 150));
        var found = TallPicture.Stretches(4000, 1500, 150);
        Assert.True(found[0].From == 0 && found[^1].To == 4000);
        for (var i = 1; i < found.Count; i++) Assert.Equal(150, found[i - 1].To - found[i].From);
    }

    [Fact]
    public void PartsAreCutBetweenLines()
    {
        // Lines 30 rows high, 14 apart.
        var lines = Enumerable.Range(0, (2960 - 10 + 43) / 44).Select(i => (From: 10 + i * 44, To: 10 + i * 44 + 30)).ToList();
        var image = PixelImage.Draw(300, 3000, canvas =>
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black };
            foreach (var line in lines) canvas.DrawRect(SKRect.Create(20, line.From, 200, 30), paint);
        });
        var parts = TallPicture.Parts(image, 700);
        Assert.True(parts[0].From == 0 && parts[^1].To == 3000);
        Assert.All(parts, part => Assert.True(part.To - part.From <= 700));
        for (var i = 1; i < parts.Count; i++) Assert.Equal(parts[i - 1].To, parts[i].From);
        foreach (var cut in parts.SkipLast(1).Select(part => part.To))
            Assert.DoesNotContain(lines, line => cut >= line.From && cut < line.To);
    }
}
