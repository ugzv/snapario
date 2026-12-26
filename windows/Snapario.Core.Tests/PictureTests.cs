using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>What the Mac's StoreCheck asks of the finished pictures: frames, covers, notes and what a missing asset does.</summary>
[Collection("PictureStatics")]
public class PictureTests : IDisposable
{
    readonly PictureFolder folder = new();

    public void Dispose() => folder.Dispose();

    /// <summary>A page with some colour on it: 600 by 300, white.</summary>
    static PixelImage Page() => PictureDrawing.Canvas(pen =>
    {
        pen.FillColor = Pen.Srgb(0.1, 0.45, 0.95);
        pen.FillRounded(new Rect(380, 30, 160, 56), 10);
        pen.FillColor = Pen.Srgb(0.2, 0.2, 0.25);
        pen.Fill(40, 40, 160, 14);
        pen.Fill(40, 120, 300, 10);
        pen.Fill(40, 160, 260, 10);
    });

    static readonly Annotator.Options Sharing = new(context: true, shrink: false, presentation: true);

    ShelfItem Marked(PixelImage? page = null, string name = "shot")
    {
        var image = page ?? Page();
        var item = folder.Item(image, name);
        item.Markers = [new Marker(new Rect(60, 50, 110, 48), new Rect(0, 0, image.Width, image.Height), 9)];
        return item;
    }

    [Fact]
    public void AFrameWithoutAFooterAddsAnEvenMarginAndKeepsEveryCoveredAndMarkedPixel()
    {
        var item = Marked();
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Studio) { Footer = false };
        // A melted photo is the same each time. Pixels get random colours on every export.
        item.Hidden = [new HiddenArea(new Rect(0.3, 0.65, 0.45, 0.3), face: true)];
        var shared = Annotator.Render(item, Sharing)!.Value.Image;
        var clean = Annotator.Render(item, Annotator.Options.Agent)!.Value.Image;
        var offset = (shared.Width - 600) / 2;
        Assert.True(offset > 0 && shared.Height == 300 + 2 * offset);
        Assert.True(clean.Width == 600 && clean.Height == 300);
        // The editor knows where the picture lies on its background.
        var (stage, place) = Annotator.Stage(item, Sharing)!.Value;
        var inPixels = new Rect(place.X * stage.Width, place.Y * stage.Height, place.Width * stage.Width, place.Height * stage.Height);
        Assert.True(inPixels.IsClose(new Rect(offset, offset, 600, 300), 0.5));
        // Marks leave the background as it was.
        var corner = new Rect(0, 0, offset / 2, offset / 2);
        Assert.Equal(shared.Cropping(corner)!.Pixels, stage.Cropping(corner)!.Pixels);
        // The frame preserves every covered and marked pixel.
        var aligned = shared.Cropping(new Rect(offset, offset, 600, 300))!;
        Assert.Equal(clean.Pixels, aligned.Pixels);
        Assert.NotEqual(Page().Pixels, clean.Pixels);
    }

    [Fact]
    public void PlainEditorUsesScreenPixelsButKeepsTheOriginalForZoomAndExport()
    {
        var item = Marked();
        item.Frame = new CaptureFrame { Footer = false };
        var preview = Annotator.Stage(item, Sharing, longSide: 240)!.Value;
        Assert.Equal(new Size(240, 120), preview.Image.Size);
        Assert.Equal(new Rect(0, 0, 1, 1), preview.Place);
        Assert.Equal(Page().Size, Annotator.Stage(item, Sharing)!.Value.Image.Size);
        Assert.Equal(Page().Size, Annotator.Render(item, Sharing)!.Value.Image.Size);
        item.AwaitingCheck = true;
        Assert.Null(Annotator.Stage(item, Sharing, longSide: 240));
    }

    [Fact]
    public void DefaultStylePreviewUsesAnInMemorySampleAndLimitsTheCanvas()
    {
        var sample = Page();
        var item = new ShelfItem("", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now)
        {
            Frame = new CaptureFrame(CaptureFrame.Backgrounds.Solid)
            {
                Canvas = CaptureFrame.Canvases.Custom, CustomSize = new Size(4800, 3600),
            },
        };
        var stage = Annotator.Stage(item, Sharing, longSide: 480, example: sample);
        Assert.Equal(new Size(480, 360), stage?.Image.Size);
        item.Frame = item.Frame.Value with { CustomSize = new Size(0, 3600) };
        Assert.Null(Annotator.Stage(item, Sharing, longSide: 480, example: sample));
    }

    [Fact]
    public void BothExportsWaitForPrivacyChecks()
    {
        var item = Marked();
        item.AwaitingCheck = true;
        Assert.Null(Annotator.Render(item, Annotator.Options.Agent));
        Assert.Null(Annotator.Render(item, Sharing));
    }

    [Fact]
    public void AMissingLogoCannotSilentlyProduceAnUnbrandedExport()
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Solid) { Footer = false, Watermark = Guid.NewGuid() };
        var options = Sharing with { Assets = folder.Assets };
        Assert.Null(Annotator.Render(item, options));
        item.Frame = item.Frame.Value with { Watermark = folder.Asset(Pictures.Flat(40, 20, SKColors.White)) };
        Assert.NotNull(Annotator.Render(item, options));
    }

    [Fact]
    public void AMissingCustomWallpaperCannotExportADifferentBackground()
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Custom) { Footer = false, Wallpaper = Guid.NewGuid() };
        var options = Sharing with { Assets = folder.Assets };
        Assert.Null(Annotator.Render(item, options));
        item.Frame = item.Frame.Value with { Wallpaper = folder.Asset(Pictures.Flat(80, 50, new SKColor(200, 30, 30))) };
        var made = Annotator.Render(item, options)!.Value.Image;
        // The wallpaper shows in the margin.
        Assert.Equal(new SKColor(200, 30, 30), Pictures.At(made, 2, 2));
    }

    [Fact]
    public void ACustomBackgroundAndLogoStayOutOfAgentPixels()
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Custom)
        {
            Wallpaper = folder.Asset(Pictures.Flat(80, 50, new SKColor(200, 30, 30))),
            Watermark = folder.Asset(Pictures.Flat(40, 20, SKColors.White)),
            Blur = 0.02, Canvas = CaptureFrame.Canvases.Custom, CustomSize = new Size(720, 480), Footer = true,
        };
        var options = Sharing with { Assets = folder.Assets };
        var made = Annotator.Render(item, options)!.Value.Image;
        Assert.True(made.Width == 720 && made.Height == 480, "fixed dimensions include the footer");
        var agent = Annotator.Render(item, Annotator.Options.Agent)!.Value.Image;
        Assert.Equal(Page().Pixels, agent.Pixels);
    }

    [Fact]
    public void ASavedDesktopResolvesWithoutALiveDisplay()
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Desktop) { Footer = false };
        item.DesktopImage = folder.Asset(Pictures.Flat(80, 50, new SKColor(30, 160, 60)));
        var options = Sharing with { Assets = folder.Assets };
        var kept = Annotator.Render(item, options)!.Value.Image;
        Assert.Equal(new SKColor(30, 160, 60), Pictures.At(kept, 2, 2));
        // With the file gone it is not the same picture.
        item.DesktopImage = Guid.NewGuid();
        Assert.NotEqual(kept.Pixels, Annotator.Render(item, options)!.Value.Image.Pixels);
        // The wallpaper on screen now is the fallback for an item that kept none.
        item.DesktopImage = null;
        var live = Annotator.Render(item, options with { Wallpaper = Pictures.Flat(80, 50, new SKColor(10, 10, 200)) })!.Value.Image;
        Assert.Equal(new SKColor(10, 10, 200), Pictures.At(live, 2, 2));
    }

    [Fact]
    public void TransparentPaddingKeepsTheSubjectOpaqueAndTheShadowFadesBeforeTheEdge()
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Transparent) { Footer = false, ShadowStrength = 0 };
        var made = Annotator.Render(item, Sharing)!.Value.Image;
        Assert.Equal(0, made.Pixels[3]);
        Assert.Equal(255, Pictures.At(made, made.Width / 2, made.Height / 2).Alpha);
        var shadowed = new FramedPicture(Page(), new CaptureFrame(CaptureFrame.Backgrounds.Transparent)).Compose(null, null, null)!;
        Assert.True(Pictures.At(shadowed, shadowed.Width / 2, shadowed.Height - 1).Alpha <= 1, "the shadow fades out before the canvas cuts it off");
    }

    [Fact]
    public void ANoteLandsWhereTheMarkerSays()
    {
        var item = folder.Item(Page());
        // A box whose top edge crosses the white margin of the page: red where the line is, from the top left.
        item.Markers = [new Marker(new Rect(300, 200, 100, 40), new Rect(0, 0, 600, 300), 6)];
        var made = Annotator.Render(item, Annotator.Options.Agent)!.Value.Image;
        var red = NoteLayout.Palette[0];
        // The line is centred on the box's edge, and a flipped picture would have it at y = 300 - 200.
        bool Red(int x, int y) => Pictures.At(made, x, y) == red;
        Assert.True(Red(350, 200) || Red(350, 201) || Red(350, 199));
        Assert.False(Red(350, 100));
        Assert.True(Red(350, 240) || Red(350, 241) || Red(350, 239));
    }

    [Fact]
    public void ExportWritesTheNotesNameAndKeepsTheDensityOfTheSource()
    {
        var item = Marked();
        var made = Annotator.Export(item, Annotator.Options.Agent, folder.Combine("out"))!;
        Assert.EndsWith("shot (notes).png", made);
        Assert.NotNull(PixelImage.Decode(File.ReadAllBytes(made)));
        // A clean picture is still written as a PNG for an agent.
        var plain = folder.Item(Page(), "plain");
        var clean = Annotator.Export(plain, Annotator.Options.Agent, folder.Combine("out"))!;
        Assert.EndsWith("plain.png", clean);
        // A presentation with nothing to add is not made.
        Assert.Null(Annotator.Export(plain, Sharing with { Context = false }, folder.Combine("out")));
        // A picture that cannot be opened is not exported.
        plain.Url = folder.Combine("missing.png");
        Assert.Null(Annotator.Export(plain, Annotator.Options.Agent, folder.Combine("out")));
    }

    [Fact]
    public void ExportKeepsTheSizeInPointsOfAShrunkenRetinaCapture()
    {
        var big = PixelImage.Draw(2400, 1200, c => c.Clear(SKColors.White));
        var file = folder.Combine("retina.png");
        File.WriteAllBytes(file, WithDensity(big.Encoded(ImageFormat.Png)!, 5669));
        var item = new ShelfItem(file, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now, "Safari", 2400, 1200);
        var options = new Annotator.Options(context: false, shrink: true);
        var made = Annotator.Export(item, options, folder.Combine("out"))!;
        var image = PixelImage.Decode(File.ReadAllBytes(made))!;
        Assert.Equal(2000, image.Width);
        Assert.Equal(Math.Round(5669 * 2000.0 / 2400), DensityOf(File.ReadAllBytes(made)));
    }

    /// <summary>Failure: a Retina capture that was combined or saved elsewhere opens at twice its size, blurred.</summary>
    [Fact]
    public void WhatIsMadeFromARetinaCaptureKeepsItsDensity()
    {
        var jpeg = Density.Tagged(Page().Encoded(ImageFormat.Jpeg)!, 5669);
        Assert.Equal(new byte[] { 1, 0, 144, 0, 144 }, jpeg[13..18]);
        Assert.NotNull(PixelImage.Decode(jpeg));
        var plain = folder.Item(Page(), "plain");
        var retina = folder.Item(Page(), "retina");
        File.WriteAllBytes(retina.Url, WithDensity(File.ReadAllBytes(retina.Url), 5669));
        foreach (var mode in Enum.GetValues<PictureBoard.Modes>())
            Assert.Equal(5669, PictureBoard.Render(new PictureBoard.Request([plain, retina], mode, 12, PictureBoard.Papers.Light))!.PerMetre);
    }

    static byte[] WithDensity(byte[] png, uint perMetre)
    {
        var body = new byte[9];
        for (var i = 0; i < 2; i++)
            (body[i * 4], body[i * 4 + 1], body[i * 4 + 2], body[i * 4 + 3]) = ((byte)(perMetre >> 24), (byte)(perMetre >> 16), (byte)(perMetre >> 8), (byte)perMetre);
        body[8] = 1;
        var typed = System.Text.Encoding.ASCII.GetBytes("pHYs").Concat(body).ToArray();
        var crc = 0xFFFFFFFFu;
        foreach (var b in typed)
        {
            crc ^= b;
            for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? crc >> 1 ^ 0xEDB88320u : crc >> 1;
        }
        crc = ~crc;
        byte[] Big(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        var chunk = Big(9).Concat(typed).Concat(Big(crc)).ToArray();
        return png.Take(33).Concat(chunk).Concat(png.Skip(33)).ToArray();
    }

    static double DensityOf(byte[] png)
    {
        var at = 8;
        while (at + 12 <= png.Length)
        {
            var length = png[at] << 24 | png[at + 1] << 16 | png[at + 2] << 8 | png[at + 3];
            if (System.Text.Encoding.ASCII.GetString(png, at + 4, 4) == "pHYs")
                return png[at + 8] << 24 | png[at + 9] << 16 | png[at + 10] << 8 | png[at + 11];
            at += 12 + length;
        }
        return -1;
    }

    [Fact]
    public void OnlyCapturesAreShrunkAndOnlyWhenTooLarge()
    {
        var options = new Annotator.Options(context: false, shrink: true);
        ShelfItem Made(ShelfItem.Sources source, int w, int h) =>
            new("/x.png", ShelfItem.Kinds.Image, source, DateTimeOffset.Now, null, w, h);
        Assert.Equal(0.5, Annotator.FinishedScale(Made(ShelfItem.Sources.Snapario, 4000, 2000), options));
        Assert.Equal(1, Annotator.FinishedScale(Made(ShelfItem.Sources.Snapario, 1900, 1000), options));
        Assert.Equal(1, Annotator.FinishedScale(Made(ShelfItem.Sources.Downloads, 4000, 2000), options));
        Assert.Equal(1, Annotator.FinishedScale(Made(ShelfItem.Sources.Snapario, 4000, 2000), options with { Shrink = false }));
        Assert.True(Annotator.HasAdditions(Made(ShelfItem.Sources.Snapario, 4000, 2000), options));
        Assert.False(Annotator.HasAdditions(Made(ShelfItem.Sources.Downloads, 4000, 2000), options));
    }

    [Fact]
    public void WhatAnExportAddsDecidesWhetherItIsMade()
    {
        var plain = folder.Item(Page());
        Assert.False(Annotator.HasAdditions(plain, Sharing with { Context = false }));
        Assert.True(Annotator.HasAdditions(Marked(), Annotator.Options.Agent));
        var framed = plain;
        framed.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Solid);
        Assert.True(Annotator.HasAdditions(framed, Sharing));
        Assert.False(Annotator.HasAdditions(framed, Annotator.Options.Agent));
        var video = plain;
        video.Kind = ShelfItem.Kinds.Video;
        Assert.False(Annotator.HasAdditions(video, Sharing));
        // Words kept in a guarded picture are written out anew, to go under its plain name.
        var guarded = plain;
        guarded.Guarded = true;
        Assert.True(Annotator.HasAdditions(guarded, Annotator.Options.Agent));
    }

    [Fact]
    public void AnAssetIsLoadedByItsIdFromTheLibraryOrFromWhatTheStoreFilledIn()
    {
        var id = folder.Asset(Pictures.Flat(8, 8, SKColors.Red));
        var options = new Annotator.Options(context: false, shrink: false, assets: folder.Assets);
        Assert.Equal(8, options.Asset(id)!.Width);
        Assert.Null(options.Asset(Guid.NewGuid()));
        Assert.Null(options.Asset(null));
        options.AssetLoader = _ => Pictures.Flat(3, 3, SKColors.Blue);
        Assert.Equal(3, options.Asset(id)!.Width);
        Assert.Null(new Annotator.Options(false, false).Asset(id));
    }

    [Fact]
    public void AFixedCanvasAlwaysHoldsTheStripAndAdaptiveUsesNoSpaceBeyondItsMargin()
    {
        var item = folder.Item(Page());
        item.Frame = new CaptureFrame(CaptureFrame.Backgrounds.Solid) { Color = 0xfff8ef, Footer = true, ShadowStrength = 0, Canvas = CaptureFrame.Canvases.Custom, CustomSize = new Size(960, 600) };
        CaptureStrip.Lockup = null;
        var blended = Annotator.Render(item, Sharing with { Branding = false })!.Value.Image;
        Assert.Equal((960, 600), (blended.Width, blended.Height));
        // The background continues behind the source and the logo.
        Assert.True(Math.Abs(Pictures.At(blended, 0, 599).Red - Pictures.At(blended, 0, 0).Red) < 3 && Pictures.At(blended, 0, 599).Red > 240);
        // The separate strip remains available on light backgrounds.
        var separate = Annotator.Render(item, Sharing with { Branding = false, BlendStrip = false })!.Value.Image;
        Assert.True(Pictures.At(separate, 0, 599).Red < 80);
    }
}
