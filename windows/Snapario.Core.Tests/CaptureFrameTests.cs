namespace Snapario.Core.Tests;

public class CaptureFrameTests
{
    static readonly Size Cell = new(200, 100);

    [Fact]
    public void SmartFramesPreserveMeasuredCornersAndLeavePicturesAndWritingClean()
    {
        var box = new ScreenBox(new Rect(0, 0, 732, 180), ScreenBox.Kinds.Surface);
        box.CornerRadius = 16;
        var card = CaptureFrame.Selection(box);
        Assert.Equal(CaptureFrame.Backgrounds.Adaptive, card.Background);
        Assert.Equal(32, card.Radius(360));
        box.Rect = new Rect(box.Rect.Origin, new Size(92, 32));
        var button = CaptureFrame.Selection(box);
        Assert.Equal(CaptureFrame.Backgrounds.Adaptive, button.Background);
        Assert.True(button.Inset(64) < card.Inset(360));
        foreach (var kind in new[] { ScreenBox.Kinds.Label, ScreenBox.Kinds.Content, ScreenBox.Kinds.Picture })
        {
            var frame = CaptureFrame.Selection(new ScreenBox(box.Rect, kind));
            Assert.Equal(CaptureFrame.Backgrounds.Clean, frame.Background);
            Assert.Equal(0, frame.Inset(64));
        }
    }

    [Fact]
    public void ExtraPaddingStopsEnlargingTheShadowOnSmallControls()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive);
        var small = frame.ShadowStyle(64, 16, () => 1)!.Value;
        var wide = frame.ShadowStyle(64, 32, () => 1)!.Value;
        var tight = frame.ShadowStyle(64, 4, () => 1)!.Value;
        Assert.True(wide.Blur == small.Blur && wide.Drop == small.Drop);
        Assert.True(tight.Blur < small.Blur && tight.Drop < small.Drop);
    }

    [Fact]
    public void BackgroundBrightnessOnlyChangesAutomaticShadowStrength()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Solid);
        double? Strength(double light) => frame.ShadowStyle(400, 36, () => light)?.Strength;
        var light = Strength(1)!.Value;
        var dark = Strength(0)!.Value;
        Assert.True(light < dark);
        frame.ShadowStrength = dark;
        Assert.Equal(dark, Strength(1));
        frame.ShadowStrength = 0;
        Assert.Null(Strength(0));
    }

    [Fact]
    public void AutomaticFooterCannotSwallowASmallCrop()
    {
        var frame = new CaptureFrame();
        var small = new Size(256, 86);
        Assert.False(frame.IncludesStrip(small, 98, true));
        Assert.True(frame.IncludesStrip(new Size(1464, 360), 132, true));
        frame.Footer = false;
        Assert.False(frame.IncludesStrip(new Size(1464, 360), 132, true));
        frame.Footer = true;
        Assert.True(frame.IncludesStrip(small, 98, false));
    }

    [Fact]
    public void FixedCanvasFitsTheEntireImageAndFooterWithoutChangingTheAspectRatio()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio);
        (CaptureFrame.Canvases Canvas, double Ratio)[] formats =
        [
            (CaptureFrame.Canvases.Square, 1.0), (CaptureFrame.Canvases.Portrait, 0.8),
            (CaptureFrame.Canvases.Story, 9.0 / 16), (CaptureFrame.Canvases.Wide, 16.0 / 9),
        ];
        foreach (var (canvas, ratio) in formats)
        {
            frame.Canvas = canvas;
            foreach (var source in new[] { new Size(720, 190), new Size(320, 1400) })
            {
                var plan = frame.LayoutFor(source, 56)!.Value;
                Assert.True(Math.Abs(plan.Size.Width / plan.Size.Height - ratio) < 0.00001);
                Assert.True(new Rect(Point.Zero, plan.Size).Contains(plan.Picture));
                Assert.True(plan.Picture.MinY >= 56);
                Assert.True(Math.Abs(plan.Picture.Width / plan.Picture.Height - source.Width / source.Height) < 0.00001);
            }
        }
        frame.Canvas = CaptureFrame.Canvases.Custom;
        frame.CustomSize = new Size(1080, 720);
        Assert.Equal(frame.CustomSize, frame.LayoutFor(Cell)?.Size);
        frame.CustomSize = new Size(0, -42);
        Assert.Null(frame.LayoutFor(Cell));
        frame.CustomSize = new Size(99999, 99999);
        Assert.Null(frame.LayoutFor(Cell));
    }

    /// <summary>Failure: a fixed shape stretches the picture by a hair or lays it between pixels, which blurs its words.</summary>
    [Fact]
    public void AFixedShapeKeepsEveryPixelOfThePicture()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive);
        foreach (var canvas in Enum.GetValues<CaptureFrame.Canvases>().Where(c => c != CaptureFrame.Canvases.Custom))
        {
            frame.Canvas = canvas;
            foreach (var source in new[] { new Size(1601, 1003), new Size(2400, 1500), new Size(333, 1400) })
            {
                foreach (var footer in new[] { 0.0, 57, 140 })
                {
                    var plan = frame.LayoutFor(source, footer)!.Value;
                    Assert.Equal(source, new Size(plan.Picture.Width, plan.Picture.Height));
                    Assert.True(double.IsInteger(plan.Picture.MinX) && double.IsInteger(plan.Picture.MinY));
                    Assert.True(plan.Picture.MinY >= footer && new Rect(Point.Zero, plan.Size).Contains(plan.Picture));
                }
            }
        }
        // Too large for the canvas at its largest, so here it has to give.
        frame.Canvas = CaptureFrame.Canvases.Wide;
        var large = frame.LayoutFor(new Size(7000, 4000), 140)!.Value;
        Assert.True(large.Size.Width <= CaptureFrame.MaximumSide && large.Picture.Width < 7000);
    }

    [Fact]
    public void ApplyingOneDesignAcrossASetKeepsEachPicturesCornerMeasurements()
    {
        var card = new ScreenBox(new Rect(0, 0, 520, 160), ScreenBox.Kinds.Surface);
        card.CornerRadius = 16;
        var frame = CaptureFrame.Selection(card);
        var design = new CaptureFrame(CaptureFrame.Backgrounds.Tide);
        design.Canvas = CaptureFrame.Canvases.Portrait;
        Assert.Equal(16, design.Applying(frame).Radius(160));
        Assert.Equal(0, design.Applying(null).Radius(160));
    }

    /// Failure: the one-click button sticks on a background, or lands on one that is not offered.
    [Fact]
    public void SteppingThroughBackgroundsVisitsEachDrawnOneAndComesRound()
    {
        foreach (var start in Enum.GetValues<CaptureFrame.Backgrounds>())
        {
            var frame = new CaptureFrame(start);
            var seen = new List<CaptureFrame.Backgrounds>();
            for (var i = 0; i < CaptureFrame.Looks.Length - 2; i++)
            {
                frame = frame.Next;
                seen.Add(frame.Background);
            }
            var expected = CaptureFrame.Looks.Except([CaptureFrame.Backgrounds.Clean, CaptureFrame.Backgrounds.Desktop]).ToHashSet();
            Assert.True(seen.ToHashSet().SetEquals(expected), $"from {start}");
        }
    }

    /// Failure: changing the background loses the shape.
    [Fact]
    public void AnotherBackgroundKeepsTheDesign()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Custom);
        frame.Wallpaper = Guid.NewGuid();
        (frame.Canvas, frame.InsetShare, frame.Footer, frame.Watermark) = (CaptureFrame.Canvases.Square, 0.2, false, Guid.NewGuid());
        var expected = frame;
        (expected.Background, expected.Wallpaper) = (CaptureFrame.Backgrounds.Ember, null);
        Assert.Equal(expected, frame.On(CaptureFrame.Backgrounds.Ember));
    }

    /// Failure: a capture saved with a choice that is gone cannot be read, and leaves the shelf.
    [Fact]
    public void ASavedFrameWithRemovedChoicesIsStillRead()
    {
        const string saved = """{"background":"sunset","padding":"regular","shadow":true,"device":false,"tone":"natural","cornerShare":0.1,"rounding":0.2}""";
        var frame = Json.Read<CaptureFrame>(saved);
        Assert.Equal(CaptureFrame.Backgrounds.Adaptive, frame.Background);
        Assert.Equal(0.2, frame.Rounding);
    }

    /// Version 0.1.123 drops a whole item when one of these is missing. Its agent server can still be
    /// running after an update.
    [Fact]
    public void AnEarlierVersionCanReadASavedFrame()
    {
        using var saved = System.Text.Json.JsonDocument.Parse(Json.Write(new CaptureFrame(CaptureFrame.Backgrounds.Studio)));
        var root = saved.RootElement;
        Assert.True(root.TryGetProperty("padding", out var padding) && padding.GetString() == "regular"
            && root.TryGetProperty("shadow", out var shadow) && shadow.ValueKind == System.Text.Json.JsonValueKind.True
            && root.TryGetProperty("cornerShare", out var corner) && corner.ValueKind == System.Text.Json.JsonValueKind.Number);
    }

    [Fact]
    public void FooterDropsTheWholeCreditBeforeTakingSpaceFromTheMetadata()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Adaptive);
        var exact = frame.FooterLayout(300, 100, 230, 70);
        Assert.True(exact.ShowCredit && exact.Inset == 0);
        var narrow = frame.FooterLayout(299, 100, 230, 70);
        var hidden = frame.FooterLayout(299, 100, 230, 0);
        Assert.True(!narrow.ShowCredit && !hidden.ShowCredit && narrow.Inset == hidden.Inset);
        var longTitle = frame.FooterLayout(600, 450, 230, 70);
        Assert.True(longTitle.ShowCredit && longTitle.Inset == 75);
        var plain = new CaptureFrame(CaptureFrame.Backgrounds.Solid).FooterLayout(600, 450, 230, 70);
        Assert.True(plain.ShowCredit && plain.Inset == 0);
    }

    /// A saved choice keeps the name the Mac writes, whatever the serializer's own rule for names is.
    [Fact]
    public void SavedChoicesKeepTheirMacNames()
    {
        var frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio);
        frame.Canvas = CaptureFrame.Canvases.Square;
        frame.Position = CaptureFrame.Positions.TopLeft;
        var text = Json.Write(frame);
        Assert.Contains("\"background\":\"studio\"", text);
        Assert.Contains("\"canvas\":\"1:1\"", text);
        Assert.Contains("\"position\":\"Top left\"", text);
        Assert.Equal(frame, Json.Read<CaptureFrame>(text));
    }
}
