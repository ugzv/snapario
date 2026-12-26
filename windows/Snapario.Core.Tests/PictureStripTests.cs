using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>Things that change what is on the strip under a framed picture. They set what the app fills in, so they run one at a time.</summary>
[Collection("PictureStatics")]
public class PictureStripTests : IDisposable
{
    readonly PictureFolder folder = new();
    readonly IAppIcons? apps = CaptureStrip.SourceIcon.Apps;
    readonly Func<bool, PixelImage?>? lockup = CaptureStrip.Lockup;

    sealed class GreenApp : IAppIcons
    {
        public PixelImage? Icon(string appId) => Pictures.Flat(64, 64, new SKColor(0, 200, 0));
    }

    public PictureStripTests()
    {
        CaptureStrip.SourceIcon.Apps = new GreenApp();
        CaptureStrip.Lockup = null;
    }

    public void Dispose()
    {
        (CaptureStrip.SourceIcon.Apps, CaptureStrip.Lockup) = (apps, lockup);
        folder.Dispose();
    }

    static PixelImage Page() => PictureDrawing.Canvas(pen =>
    {
        pen.FillColor = Pen.Srgb(0.2, 0.2, 0.25);
        pen.Fill(40, 40, 160, 14);
    });

    /// <summary>A 32 pixel icon, magenta with single black dots, as the Mac check draws it.</summary>
    static readonly int[] DotPositions = [6, 8, 10, 12, 14, 16, 18, 20, 22, 24];

    static PixelImage Favicon() => PictureDrawing.Canvas(_ => { }) is var _ ? PixelImage.Draw(32, 32, c =>
    {
        c.Clear(new SKColor(255, 0, 255));
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        foreach (var n in DotPositions) c.DrawRect(n, n, 1, 1, paint);
    }) : null!;

    ShelfItem Item(string? host = "example.test")
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Solid)
        {
            Color = 0xfff8ef, Footer = true, ShadowStrength = 0,
            Canvas = CaptureFrame.Canvases.Custom, CustomSize = new Size(960, 600),
        };
        item.SourceHost = host;
        item.SourceBundleID = "com.apple.Safari";
        item.PageURL = host is null ? null : $"https://{host}/";
        return item;
    }

    Annotator.Options Options(string? projects = null) =>
        new(context: true, shrink: false, presentation: true, branding: false, blendStrip: true,
            favicons: folder.Combine("Favicons"), projects: projects is null ? [] : [projects]);

    static bool Magenta(PixelImage image, int x, int y)
    {
        var c = Pictures.At(image, x, y);
        return c.Red > 230 && c.Green < 30 && c.Blue > 230;
    }

    static bool Any(PixelImage image, Func<int, int, bool> test)
    {
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (test(x, y)) return true;
        return false;
    }

    void SaveFavicon(string host = "example.test")
    {
        Directory.CreateDirectory(folder.Combine("Favicons"));
        Assert.True(Favicon().WritePng(folder.Combine("Favicons", host)));
    }

    [Fact]
    public void AnUnsupportedIconDoesNotHideTheNextOneOrSendRequestsOffSite()
    {
        var root = new Uri("https://snapario.com/");
        var page = """
            <link rel="icon" href="/assets/favicon.svg?v=123" type="image/svg+xml">
            <link rel="icon" href="//other.com/favicon.png">
            <link rel="icon" href="http://snapario.com/insecure.png">
            <link rel="icon" href="https://127.0.0.1/icon">
            <link href = '/assets/icon-180.png?v=2' rel = 'apple-touch-icon'>
            <link href="/fallback.ico" rel="shortcut icon">
            """;
        Assert.Equal(["/assets/icon-180.png?v=2", "/fallback.ico"], SiteIcon.Links(root, page).Select(u => u.PathAndQuery));
        // The small icon would be stretched and blurry under a shared picture.
        var sizes = """
            <link rel="icon" sizes="16x16 32x32" href="/small.png">
            <link rel="apple-touch-icon" href="/touch.png">
            <link rel=icon sizes=96x96 href=/96.png>
            <link rel="icon" href="/192.png" sizes="192x192">
            """;
        Assert.Equal(["/192.png", "/96.png", "/touch.png", "/small.png"], SiteIcon.Links(root, sizes).Select(u => u.PathAndQuery));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("project.localhost")]
    [InlineData("printer.local")]
    [InlineData("files.private")]
    [InlineData("hr.intranet")]
    [InlineData("private.test")]
    [InlineData("intranet")]
    [InlineData("192.168.3.2")]
    [InlineData("::1")]
    [InlineData("alice@github.com")]
    [InlineData("github.com/other")]
    public void LocalAndInvalidHostsNeverRequestIcons(string host) =>
        Assert.False(SiteIcon.CanFetch(host));

    [Theory]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("fd00::1")]
    [InlineData("192.168.1.1")]
    [InlineData("172.16.0.1")]
    [InlineData("10.0.0.1")]
    [InlineData("169.254.0.1")]
    public void InternalAddressesAreSkippedEvenForPublicNames(string address) =>
        Assert.False(SiteIcon.Public(System.Net.IPAddress.Parse(address)));

    [Theory]
    [InlineData(CaptureFrame.Backgrounds.Adaptive, false)]
    [InlineData(CaptureFrame.Backgrounds.Clean, true)]
    [InlineData(CaptureFrame.Backgrounds.Transparent, true)]
    public void ASeparateInfoStripTakesItsColorFromTheCaptureInsteadOfAddingABlackBar(CaptureFrame.Backgrounds background, bool blend)
    {
        SKColor Bottom(SKColor color)
        {
            var item = folder.Item(Pictures.Flat(480, 320, color));
            item.Frame = new CaptureFrame(background) { Footer = true };
            var path = Annotator.Export(item, Options() with { BlendStrip = blend }, folder.Combine("share"));
            var image = Upright.Image(path!)!;
            if (background == CaptureFrame.Backgrounds.Transparent)
                Assert.Equal(0, Pictures.At(image, 0, 0).Alpha);
            if (background == CaptureFrame.Backgrounds.Clean)
                Assert.Equal(color, Pictures.At(image, 0, 319));
            var bottom = Pictures.At(image, 0, image.Height - 1);
            Assert.Equal(255, bottom.Alpha);
            Assert.True(bottom.Red + bottom.Green + bottom.Blue > 3 * 180, $"Dark strip on {background}: {bottom}");
            return bottom;
        }

        Assert.NotEqual(Bottom(SKColors.Coral), Bottom(SKColors.RoyalBlue));
    }

    [Fact]
    public void ACachedFaviconReplacesTheAppInExportedPixelsAndABrokenOneFallsBack()
    {
        var item = Item();
        var browser = Annotator.Render(item, Options())!.Value.Image;
        Assert.True(Any(browser, (x, y) => Pictures.At(browser, x, y) == new SKColor(0, 200, 0)), "the app's icon stands in first");
        SaveFavicon();
        var website = Annotator.Render(item, Options())!.Value.Image;
        Assert.True(Any(website, (x, y) => y > 300 && x < 140 && Magenta(website, x, y)));
        Assert.NotEqual(browser.Pixels, website.Pixels);
        // A broken file is not an icon.
        File.WriteAllBytes(folder.Combine("Favicons", "example.test"), []);
        Assert.Equal(browser.Pixels, Annotator.Render(item, Options())!.Value.Image.Pixels);
    }

    [Fact]
    public void APrivateSiteUsesTheIconFromItsExactLocalProjectAndASiblingCannot()
    {
        var item = Item();
        var browser = Annotator.Render(item, Options())!.Value.Image;
        var root = folder.Combine("Projects");
        Directory.CreateDirectory(Path.Combine(root, "example.test", "frontend", "public"));
        Assert.True(Favicon().WritePng(Path.Combine(root, "example.test", "frontend", "public", "app-icon-192.png")));
        var project = Annotator.Render(item, Options(root))!.Value.Image;
        Assert.True(Any(project, (x, y) => y > 300 && x < 140 && Magenta(project, x, y)));
        item.SourceHost = "other.example.test";
        Assert.Equal(browser.Pixels, Annotator.Render(item, Options(root))!.Value.Image.Pixels);
    }

    [Fact]
    public void AFaviconKeepsItsOnePixelDetailsOnACompactExport()
    {
        var item = Item();
        item.Frame = item.Frame!.Value with { CustomSize = new Size(416, 202) };
        SaveFavicon();
        var page = Annotator.Render(item, Options())!.Value.Image;
        var dots = 0;
        for (var y = 1; y < page.Height - 1; y++)
        {
            for (var x = 1; x < page.Width - 1; x++)
            {
                // The tile's light changes each colour a little.
                if (Pictures.At(page, x, y) is { Red: < 45, Green: < 45, Blue: < 45 }
                    && Magenta(page, x - 1, y) && Magenta(page, x + 1, y) && Magenta(page, x, y - 1) && Magenta(page, x, y + 1)) dots++;
            }
        }
        Assert.Equal(DotPositions.Length, dots);
    }

    [Fact]
    public void AFooterThatFitsTheMarginAddsNoHeightAndSitsCentredInIt()
    {
        var original = Page();
        var spacious = new CaptureFrame(CaptureFrame.Backgrounds.Solid) { InsetShare = 0.4 };
        var plan = spacious.LayoutFor(new Size(original.Width, original.Height))!.Value;
        var icon = CaptureStrip.SourceIcon.Create(null, Favicon());
        var strip = new CaptureStrip(["Sample", "10:13"], icon, spacious, plan.Size.Width, 22, true, plan.Gap);
        var page = new FramedPicture(original, spacious).Compose(null, null, strip)!;
        var band = (int)(plan.Gap + strip.Height);
        var rows = Enumerable.Range(0, band).Where(row => Enumerable.Range(0, page.Width).Any(x => Magenta(page, x, page.Height - 1 - row))).ToList();
        Assert.NotEmpty(rows);
        var above = band - 1 - rows.Last();
        Assert.True(strip.Height == 0 && page.Height == (int)plan.Size.Height && Math.Abs(above - rows.First()) <= 2);
    }

    [Fact]
    public void ANarrowCaptureNeverGetsAThirdRowForTheCredit()
    {
        CaptureStrip.Lockup = _ => Pictures.Flat(298, 50, new SKColor(255, 100, 30));
        var narrow = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive);
        string[] details = ["Title", string.Concat(Enumerable.Repeat("1234567890", 8))];
        double Height(bool branding) => new CaptureStrip(details, null, narrow, 250, 20, branding, 20).Height;
        Assert.Equal(Height(false), Height(true));
    }

    [Theory]
    [InlineData(0xfff8efu)]
    [InlineData(0x18202du)]
    public void TheCreditFollowsTheTimeOnTheSameLine(uint color)
    {
        CaptureStrip.Lockup = _ => Pictures.Flat(298, 50, new SKColor(240, 100, 40));
        var item = Item(host: null);
        item.SourceBundleID = null;
        item.Frame = item.Frame!.Value with { Color = color };
        var signed = Annotator.Render(item, Options() with { Branding = true })!.Value.Image;
        var plain = Annotator.Render(item, Options())!.Value.Image;
        Assert.Equal((plain.Width, plain.Height), (signed.Width, signed.Height));
        int minX = int.MaxValue, maxX = -1, minY = int.MaxValue, maxY = -1;
        int textEnd = -1, textTop = int.MaxValue, textBottom = -1;
        // The footer starts under the picture, wherever the canvas puts it.
        var below = Enumerable.Range(300, 300).FirstOrDefault(y => Pictures.At(plain, 480, y) == Pictures.At(plain, 0, 0), 510);
        for (var y = below; y < plain.Height; y++)
        {
            for (var x = 0; x < plain.Width; x++)
            {
                if (Pictures.At(signed, x, y) != Pictures.At(plain, x, y)) { minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y); maxY = Math.Max(maxY, y); }
                if (Pictures.At(plain, x, y) != Pictures.At(plain, 0, y)) { textTop = Math.Min(textTop, y); textBottom = Math.Max(textBottom, y); }
            }
        }
        Assert.True(maxX >= 0, "a credit was drawn");
        // On the second line, after the details, and nothing else moved.
        var middle = (textTop + textBottom) / 2.0;
        Assert.True((minY + maxY) / 2.0 > middle && (minY + maxY) / 2.0 <= textBottom);
        for (var y = Math.Max(textTop, (int)middle); y <= textBottom; y++)
            for (var x = 0; x < plain.Width; x++)
                if (Pictures.At(plain, x, y) != Pictures.At(plain, 0, y)) textEnd = Math.Max(textEnd, x);
        Assert.True(minX > textEnd && minX - textEnd <= maxY - minY + 1);
    }

    /// <summary>Failure: a mark disappears into the background it is shown on, or a finished icon loses its colours.</summary>
    [Fact]
    public void EveryIconBecomesATileItsMarkStandsOutOn()
    {
        const int side = SiteTile.Side;
        SiteTile? Tile(Func<double, double, SKColor?> draw)
        {
            var pixels = new byte[side * side * 4];
            for (var at = 0; at < side * side; at++)
                if (draw(at % side - 31.5, at / side - 31.5) is { } c)
                    (pixels[at * 4], pixels[at * 4 + 1], pixels[at * 4 + 2], pixels[at * 4 + 3]) = (c.Red, c.Green, c.Blue, 255);
            return SiteTile.Of(pixels);
        }
        var clay = new SKColor(204, 102, 51);
        var white = new SiteTile.Color(1, 1, 1);
        static bool Cross(double x, double y) => Math.Min(Math.Abs(x), Math.Abs(y)) < 5 && Math.Max(Math.Abs(x), Math.Abs(y)) < 20;

        var mark = Tile((x, y) => Cross(x, y) ? clay : null)!;
        Assert.Equal(0.8, mark.Plate.R, 2);
        Assert.Equal(0.2, mark.Plate.B, 2);
        Assert.Equal(white, mark.Ink);
        Assert.Equal(0.5, mark.Mark.MidX, 2);
        // White would not show on yellow.
        Assert.True(Tile((x, y) => Cross(x, y) ? new SKColor(255, 230, 25) : null)!.Ink!.Value.R < 0.3);
        var black = Tile((x, y) => Cross(x, y) ? SKColors.Black : null)!;
        Assert.True(black.Plate.Light < 0.2 && black.Ink == white);
        var colorful = Tile((x, y) => Cross(x, y) ? x < 0 ? clay : new SKColor(25, 76, 230) : null)!;
        Assert.True(colorful.Plate.Light > 0.9 && colorful.Ink is null);
        Assert.True(Tile((x, y) => Cross(x, y) ? SKColors.White : null)!.Plate.Light < 0.2);

        Assert.True(Tile((_, _) => clay)!.IsWhole);
        // A finished disc fills the tile, in the colour of its rim.
        var disc = Tile((x, y) => double.Hypot(x, y) < 24 ? double.Hypot(x, y) < 8 ? SKColors.White : clay : null)!;
        Assert.Equal(0.8, disc.Plate.R, 2);
        Assert.True(disc.Ink is null && disc.Share == 1 && disc.Mark.Width < 0.8);
        Assert.Null(Tile((_, _) => null));
    }
}
