using SkiaSharp;

namespace Snapario.Core.Tests;

public class BackdropTests
{
    [Fact]
    public void AdaptiveTakesItsHueFromThePictureAndIgnoresTransparentPixels()
    {
        byte[] blue = [50, 165, 255, 255];
        byte[] black = [10, 10, 10, 255];
        var bluePage = Enumerable.Repeat(blue, 25).SelectMany(p => p).ToArray();
        Assert.InRange(new AdaptivePalette(bluePage, 5).Hue, 0.5, 0.68);
        byte[] orange = [175, 70, 5, 255];
        Assert.True(new AdaptivePalette([.. orange, .. new byte[] { 0, 0, 0, 0 }, .. black, .. orange], 2).Hue < 0.16);
    }

    /// <summary>What shows of a backdrop, with how far down each colour sits, 0 to 1.</summary>
    static List<(Tint Tint, double Light, double Y)> Shown(Backdrop backdrop, double flow)
    {
        const int side = 24;
        var layers = backdrop.Layers(side, flow).Select(layer =>
        {
            SKPath? path = null;
            if (layer.Outline is { } points)
            {
                // Scaled up, since Skia holds a path's points as single precision numbers.
                path = new SKPath();
                path.AddPoly(points.Select(p => new SKPoint((float)(p.X * 1000), (float)(p.Y * 1000))).ToArray());
            }
            return (layer.Pixels, Path: path);
        }).ToList();
        var shown = new List<(Tint, double, double)>();
        for (var at = 0; at < side * side; at++)
        {
            double x = (at % side + 0.5) / side, y = (at / side + 0.5) / side;
            var top = layers.LastOrDefault(l => l.Path?.Contains((float)(x * 1000), (float)(y * 1000)) ?? true);
            if (top.Pixels is null) continue;
            double red = top.Pixels[at * 4] / 65535.0, green = top.Pixels[at * 4 + 1] / 65535.0, blue = top.Pixels[at * 4 + 2] / 65535.0;
            shown.Add((Tint.FromRgb(red, green, blue),
                Math.Sqrt(0.2126 * red * red + 0.7152 * green * green + 0.0722 * blue * blue), y));
        }
        foreach (var layer in layers) layer.Path?.Dispose();
        return shown;
    }

    /// <summary><paramref name="color"/> and <paramref name="other"/> by turns, pixel by pixel, or <paramref name="color"/> in the middle of <paramref name="other"/>.</summary>
    static AdaptivePalette Subject(byte[] color, byte[] other, bool busy)
    {
        const int side = 16;
        var pixels = new List<byte>();
        for (var i = 0; i < side * side; i++)
        {
            int x = i % side, y = i / side;
            var useColor = busy ? (x + y) % 2 == 0 : x is >= 5 and <= 10 && y is >= 5 and <= 10;
            pixels.AddRange(useColor ? color : other);
        }
        return new AdaptivePalette(pixels.ToArray(), side);
    }

    static readonly byte[] White = [255, 255, 255, 255];
    static readonly byte[] Ink = [16, 18, 24, 255];

    public static TheoryData<bool, int> Rooms
    {
        get
        {
            var data = new TheoryData<bool, int>();
            foreach (var deep in new[] { false, true })
                foreach (var room in new[] { 0, 1, Backdrop.MostSheets }) data.Add(deep, room);
            return data;
        }
    }

    /// Orange captures used to get brown edges, yellow ones khaki and white ones a smear of near black.
    [Theory]
    [MemberData(nameof(Rooms))]
    public void BackdropsStayColourfulAndBrightForEveryHue(bool deep, int room)
    {
        for (var step = 0; step < 18; step++)
        {
            var rgb = Tint.Linear(new Tint(0.7, 0.1, step / 18.0).Shown.Lab);
            var color = Enumerable.Range(0, 3).Select(i => (byte)(255 * Math.Pow(Math.Min(1, Math.Max(0, rgb[i])), 1 / 2.2))).Append((byte)255).ToArray();
            foreach (var palette in new[] { Subject(color, White, false), Subject(color, Ink, false), Subject(color, White, true) })
            {
                foreach (var flow in new[] { 0, 0.5, 1 })
                {
                    foreach (var (tint, light, y) in Shown(new Backdrop(palette, deep, room), flow))
                    {
                        // Studio may go as deep as Ember and Tide do, and no deeper.
                        Assert.True(tint.Chroma > 0.02 && tint.Lightness > (deep ? 0.28 : 0.4));
                        var fromYellow = tint.Hue - 0.3;
                        if (Math.Abs(fromYellow - fromYellow.Rounded()) < 0.03) Assert.True(tint.Lightness > 0.65);
                        // Under the picture the footer's dark type needs this much light, or the app
                        // fades the colours to white there.
                        if (!deep && flow <= 0.5 && y > 0.9) Assert.True(light > 0.67);
                    }
                }
            }
        }
    }

    /// A photo used to compete with as much contrast and as many folds as an empty page gets.
    [Fact]
    public void TheBackdropQuietensAsThePictureGetsBusier()
    {
        byte[] blue = [40, 110, 220, 255];
        AdaptivePalette page = Subject(blue, White, false), photo = Subject(blue, White, true);
        Assert.True(page.Busyness < 0.2 && photo.Busyness > 0.8);
        double Spread(AdaptivePalette palette)
        {
            var lights = Shown(new Backdrop(palette), 0.5).Select(s => s.Tint.Lightness).ToList();
            return lights.Max() - lights.Min();
        }
        Assert.True(Spread(photo) < Spread(page) * 0.75);
        var sheets = new Backdrop(photo).Layers(4, 0.5).Length - 1;
        Assert.InRange(sheets, 1, Backdrop.MostSheets - 1);
    }

    /// Strong colours side by side are busy even when each of them is flat.
    [Fact]
    public void AMixOfFlatColoursCountsAsBusy()
    {
        byte[][] colors = [[230, 46, 46, 255], [46, 200, 46, 255], [46, 46, 230, 255], [240, 200, 30, 255]];
        var chart = new AdaptivePalette(Enumerable.Range(0, 16 * 16).SelectMany(i => colors[i % 16 / 4]).ToArray(), 16);
        var flat = new AdaptivePalette(Enumerable.Repeat(colors[2], 16 * 16).SelectMany(p => p).ToArray(), 16);
        Assert.True(chart.Busyness > 0.8 && flat.Busyness == 0);
    }

    [Fact]
    public void ADarkPictureGetsDeeperColoursThanALightOne()
    {
        byte[] blue = [40, 110, 220, 255];
        double Darkest(byte[] page) => Shown(new Backdrop(Subject(blue, page, false)), 0.5).Select(s => s.Tint.Lightness).Min();
        Assert.True(Darkest(Ink) < Darkest(White) - 0.05);
    }

    /// Sheets that miss the canvas leave a flat blend, and the same ones for all look like a stock picture.
    [Fact]
    public void EveryPictureGetsItsOwnSheetsAcrossTheEdges()
    {
        for (var count = 1; count <= Backdrop.MostSheets; count++)
        {
            var seen = new List<Point[]>();
            foreach (var color in new byte[][] { [230, 46, 46, 255], [46, 230, 46, 255], [46, 46, 230, 255] })
            {
                foreach (var left in new[] { true, false })
                {
                    var picture = new List<byte>();
                    for (var pixel = 0; pixel < 16 * 16; pixel++)
                    {
                        bool isTop = pixel / 16 < 6, isLeft = pixel % 16 < 8;
                        picture.AddRange(isTop && isLeft == left ? color : White);
                    }
                    var backdrop = new Backdrop(new AdaptivePalette(picture.ToArray(), 16), room: count);
                    var sheets = backdrop.Layers(4, 0.5).Select(l => l.Outline).Where(o => o is not null).Select(o => o!).ToList();
                    Assert.Equal(count, sheets.Count);
                    foreach (var sheet in sheets)
                        Assert.Contains(sheet, p => p.X is >= 0 and <= 1 && p.Y is >= 0 and <= 1);
                    Assert.DoesNotContain(seen, other => other.SequenceEqual(sheets[0]));
                    seen.Add(sheets[0]);
                }
            }
        }
        Assert.Single(new Backdrop(new uint[] { 0xffffff, 0 }).Layers(4, 0.5));
    }

    /// Folds round a button are noise in a thin margin, and a dialog without them looks flat.
    [Fact]
    public void SheetsComeWithTheRoomRoundThePicture()
    {
        int Count(double width, double height)
        {
            var canvas = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive).LayoutFor(new Size(width, height))!.Value.Size;
            return Backdrop.SheetCount(Math.Min(canvas.Width, canvas.Height));
        }
        Assert.Equal(0, Count(216, 72));
        Assert.Equal(0, Count(1500, 96));
        Assert.InRange(Count(640, 360), 1, Backdrop.MostSheets - 1);
        Assert.Equal(Backdrop.MostSheets, Count(1300, 900));
        Assert.Equal(0, Count(12, 8));
    }

    [Fact]
    public void AdaptiveKeepsPurpleCardsPurpleAndVariesTheFrameWithCoverage()
    {
        byte[] yellow = [255, 195, 30, 255];
        byte[] purple = [104, 96, 246, 255];
        byte[] paper = [235, 239, 255, 255];
        AdaptivePalette Frame(int count)
        {
            var pixels = Enumerable.Repeat(purple, count).Concat(Enumerable.Repeat(paper, 100 - count)).SelectMany(p => p).ToArray();
            return new AdaptivePalette(pixels, 10, yellow);
        }
        AdaptivePalette card = Frame(12), banner = Frame(84);
        Assert.True(card.Hue is >= 0.63 and <= 0.72 && banner.Hue is >= 0.63 and <= 0.72);
        Assert.True(card.Accent is >= 0.1 and <= 0.16);
        Assert.True(card.Intensity < banner.Intensity);
    }

    [Fact]
    public void AdaptiveRecognizesPaleCreamOnAnOtherwiseWhitePage()
    {
        byte[] white = [255, 255, 255, 255];
        byte[] cream = [255, 246, 232, 255];
        var card = new AdaptivePalette([.. cream, .. white, .. white, .. white], 2);
        Assert.InRange(card.Hue, 0.05, 0.13);
    }

    [Fact]
    public void AdaptiveTracksWhereTheColorSitsEvenWithTheSameSiteIcon()
    {
        byte[] teal = [20, 188, 180, 255];
        byte[] paper = [250, 250, 250, 255];
        var top = new AdaptivePalette([.. teal, .. teal, .. paper, .. paper], 2, teal);
        var bottom = new AdaptivePalette([.. paper, .. paper, .. teal, .. teal], 2, teal);
        Assert.True(top.Hue == bottom.Hue && top.Center.Y < bottom.Center.Y);
    }

    [Fact]
    public void DiscardedCornersCannotTurnACreamCardBlue()
    {
        byte[] white = [255, 255, 255, 255];
        byte[] cream = [255, 246, 232, 255];
        byte[] blue = [0, 100, 255, 255];
        var card = Enumerable.Repeat(white, 32 * 32).ToArray();
        for (var i = 320; i < 640; i++) card[i] = cream;
        var plain = new AdaptivePalette(card.SelectMany(p => p).ToArray(), 32);
        card[0] = blue;
        var rounded = new AdaptivePalette(card.SelectMany(p => p).ToArray(), 32);
        Assert.True(rounded.Hue == plain.Hue && rounded.Secondary == plain.Secondary);
    }

    [Fact]
    public void SparseBlueControlsDoNotMakeEveryNeutralPageBlue()
    {
        byte[] white = [255, 255, 255, 255];
        byte[] blue = [0, 100, 255, 255];
        byte[] amber = [255, 154, 50, 255];
        var paper = new AdaptivePalette(white, 1);
        Assert.False(paper.Hue is >= 0.5 and <= 0.7);
        var controls = Enumerable.Repeat(blue, 10).Append(amber).Concat(Enumerable.Repeat(white, 1589));
        var mixed = new AdaptivePalette(controls.SelectMany(p => p).ToArray(), 40);
        Assert.InRange(mixed.Hue, 0.5, 0.7);
        Assert.InRange(mixed.Secondary, 0.02, 0.15);
    }

    [Fact]
    public void ASiteColourLeadsOnlyWhereThePageHasNone()
    {
        var white = Enumerable.Repeat((byte)255, 16).ToArray();
        byte[] red = [255, 0, 0, 255];
        var plain = new AdaptivePalette(white, 2);
        var page = new AdaptivePalette(white, 2, red);
        Assert.True(page.Hue is < 0.05 or > 0.95);
        // A black or white logo has no colour to give.
        Assert.Equal(plain.Hue, new AdaptivePalette(white, 2, white).Hue);
        Assert.Equal(plain.Hue, new AdaptivePalette(white, 2, [0, 0, 0, 255]).Hue);
        // On a page with colour of its own, the site's stays an accent.
        byte[] blue = [0, 100, 255, 255];
        var card = new AdaptivePalette([.. blue, .. blue, .. blue, .. blue], 2, red);
        Assert.InRange(card.Hue, 0.5, 0.7);
        Assert.True(card.Accent is < 0.05 or > 0.95);
    }

    [Fact]
    public void ASmallPureColourBecomesTheAccent()
    {
        byte[] blue = [40, 120, 220, 255];
        // Ten suns on a blue card count; ten grey-yellow specks would not.
        AdaptivePalette Card(byte[] speck) =>
            new(Enumerable.Repeat(speck, 10).Concat(Enumerable.Repeat(blue, 1590)).SelectMany(p => p).ToArray(), 40);
        Assert.True(Card([255, 210, 63, 255]).Accent is >= 0.1 and <= 0.16);
        Assert.Null(Card([150, 150, 150, 255]).Accent);
    }
}
