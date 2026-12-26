using SkiaSharp;

namespace Snapario.Core;

/// <summary>What the picture sits on.</summary>
public sealed partial class FramedPicture
{
    /// <summary>
    /// The swatches and the full renderer share the same colors, crops and curves. A swatch stands
    /// for a large picture, so it shows every fold. Counted from the top left, in the units <paramref name="context"/> draws in.
    /// </summary>
    public static void Background(CaptureFrame frame, SKCanvas context, Rect canvas, PixelImage? wallpaper,
        PixelImage? subject, CaptureStrip.SourceIcon? source = null, double footer = 0, bool swatch = false)
    {
        if (frame.Background is CaptureFrame.Backgrounds.Transparent or CaptureFrame.Backgrounds.Clean)
        {
            using var clear = new SKPaint { BlendMode = SKBlendMode.Clear };
            context.DrawRect(Ink.Box(canvas), clear);
            return;
        }
        if (frame.Background is CaptureFrame.Backgrounds.Desktop or CaptureFrame.Backgrounds.Custom && wallpaper is not null)
        {
            if (frame.Background == CaptureFrame.Backgrounds.Custom && HasAlpha(wallpaper))
                Fill(context, canvas, Ink.Hex(0xfaf8f6));
            var picture = wallpaper;
            if (frame.Blur is double blur and > 0)
            {
                var scale = Math.Min(1, 1500.0 / Math.Max(wallpaper.Width, wallpaper.Height));
                var small = scale < 1
                    ? wallpaper.Resized(Math.Max(1, (int)(wallpaper.Width * scale).Rounded()), Math.Max(1, (int)(wallpaper.Height * scale).Rounded()), Quality.High)
                    : wallpaper;
                picture = Scaling.Blurred(small, blur * Math.Min(small.Width, small.Height));
            }
            var fill = Math.Max(canvas.Width / picture.Width, canvas.Height / picture.Height);
            double width = picture.Width * fill, height = picture.Height * fill;
            using var image = picture.ToSkImage();
            using var paint = new SKPaint { IsAntialias = true };
            context.DrawImage(image, new SKRect((float)((canvas.Width - width) / 2), (float)((canvas.Height - height) / 2),
                (float)((canvas.Width - width) / 2 + width), (float)((canvas.Height - height) / 2 + height)), PixelImage.Sampling(Quality.High), paint);
        }
        else if (frame.Background == CaptureFrame.Backgrounds.Solid)
        {
            Fill(context, canvas, Ink.Hex(frame.Color ?? 0xff632d));
        }
        else if (Ramp(frame.Background) is { } ramp)
        {
            Smoothly(context, canvas, fine =>
            {
                Paint(new Backdrop(ramp), 0.5, fine, canvas);
                Waves(frame.Background, ramp, fine, canvas);
            });
        }
        else
        {
            const int side = 96;
            var sample = subject is null ? [] : Scaling.Bytes(subject, side, side);
            var icon = source?.Site == true ? Scaling.Bytes(source.Image, side, side) : null;
            var palette = new AdaptivePalette(sample, side, icon ?? []);
            var room = swatch ? Backdrop.MostSheets : Backdrop.SheetCount(Math.Min(canvas.Width, canvas.Height));
            Smoothly(context, canvas, fine =>
                Paint(new Backdrop(palette, deep: frame.Background == CaptureFrame.Backgrounds.Studio, room: room),
                    frame.PatternStrength ?? CaptureFrame.DefaultPatternStrength, fine, canvas));
        }
    }

    /// <summary>True when any part of the picture is see-through, as a picture that carries an alpha channel may be.</summary>
    static bool HasAlpha(PixelImage image)
    {
        for (var i = 3; i < image.Pixels.Length; i += 4) if (image.Pixels[i] != 255) return true;
        return false;
    }

    static void Fill(SKCanvas context, Rect canvas, SKColor color)
    {
        using var paint = new SKPaint { Color = color, Style = SKPaintStyle.Fill };
        context.DrawRect(Ink.Box(canvas), paint);
    }

    /// <summary>The colours of a named background, from its top left corner to its bottom right.</summary>
    static uint[]? Ramp(CaptureFrame.Backgrounds style) => style switch
    {
        CaptureFrame.Backgrounds.Ember => [0xffdc9e, 0xff7b3b, 0xc23436, 0x4a1853],
        CaptureFrame.Backgrounds.Tide => [0x9fe5dc, 0x27aab2, 0x13507a, 0x181844],
        CaptureFrame.Backgrounds.Summit => [0xffdebe, 0xc3b3f2, 0x7972ca, 0x34375e],
        _ => null,
    };

    /// <summary>Draws a blend in finer shades than the picture's, and then in the picture's own, so it shows no steps.</summary>
    static void Smoothly(SKCanvas context, Rect canvas, Action<SKCanvas> draw)
    {
        var place = SKRectI.Ceiling(context.TotalMatrix.MapRect(Ink.Box(canvas)), outwards: true);
        using var fine = SKSurface.Create(Fine(place.Width, place.Height));
        if (fine is null)
        {
            draw(context);
            return;
        }
        fine.Canvas.Translate(-place.Left, -place.Top);
        fine.Canvas.Concat(context.TotalMatrix);
        draw(fine.Canvas);
        using var pixels = fine.PeekPixels();
        using var blend = Dithered(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(pixels.GetPixelSpan()), place.Width, place.Height).ToSkImage();
        context.Save();
        // Pixel on pixel, or the pattern would blur.
        context.ResetMatrix();
        context.DrawImage(blend, place.Left, place.Top);
        context.Restore();
    }

    /// <summary>A canvas with 256 steps between each two shades a screen shows, for blends.</summary>
    static SKImageInfo Fine(int width, int height) => new(width, height, SKColorType.Rgba16161616, SKAlphaType.Premul);

    /// <summary>How far a shade must be on its way to the next one to be shown as that, in 65536ths.</summary>
    static readonly uint[] Turns = new uint[] { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }.Select(turn => (turn * 2 + 1) * 2048).ToArray();

    /// <summary>
    /// Fine pixels as ordinary ones. A shade between two is shown as both by turns, in a pattern of four
    /// by four too faint to see. It hides the steps of a blend as random grain does, but repeats, so a
    /// PNG of it stays small.
    /// </summary>
    internal static PixelImage Dithered(ReadOnlySpan<ushort> fine, int width, int height)
    {
        var bytes = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var row = y * width * 4;
            for (var i = 0; i < width * 4; i++)
            {
                // 65535 is 255 whole shades, each of them 257.
                var shade = fine[row + i] * 255u;
                bytes[row + i] = (byte)Math.Min(255, (shade + (shade >> 16) + Turns[(y & 3) << 2 | i >> 2 & 3]) >> 16);
            }
        }
        return new PixelImage(width, height, bytes);
    }

    /// <summary>Work out the colours small, since they only change slowly, and scale them up.</summary>
    static void Paint(Backdrop backdrop, double flow, SKCanvas context, Rect canvas)
    {
        const int side = 192;
        context.Save();
        foreach (var layer in backdrop.Layers(side, flow))
        {
            using var field = SKImage.FromPixelCopy(Fine(side, side), System.Runtime.InteropServices.MemoryMarshal.AsBytes<ushort>(layer.Pixels));
            context.Save();
            if (layer.Outline is { } outline)
            {
                using var path = new SKPath();
                path.AddPoly(outline.Select(p => new SKPoint((float)(canvas.MinX + p.X * canvas.Width), (float)(canvas.MinY + p.Y * canvas.Height))).ToArray(), close: true);
                context.ClipPath(path, SKClipOperation.Intersect, antialias: true);
            }
            using var paint = new SKPaint { IsAntialias = true };
            context.DrawImage(field, Ink.Box(canvas), PixelImage.Sampling(Quality.High), paint);
            context.Restore();
        }
        context.Restore();
    }

    /// <summary>Ribbons in the background's own colours, each bright along its crest and clear below.</summary>
    static void Waves(CaptureFrame.Backgrounds style, uint[] ramp, SKCanvas context, Rect rect)
    {
        context.Save();
        context.Scale((float)rect.Width, (float)rect.Height);
        for (var layer = 0; layer < 4; layer++)
        {
            var t = layer * 0.12;
            context.Save();
            // The ribbons are laid out from the bottom left; the picture counts from the top.
            static float Up(double y) => (float)(1 - y);
            using var path = new SKPath();
            path.MoveTo(0, Up(0));
            path.LineTo(0, Up(0.58 - t));
            if (style == CaptureFrame.Backgrounds.Summit)
            {
                foreach (var (x, y) in new[] { (0.24, 0.77 - t), (0.48, 0.38 - t), (0.82, 0.86 - t), (1.0, 0.6 - t) }) path.LineTo((float)x, Up(y));
            }
            else
            {
                path.CubicTo(0.27f, Up((style == CaptureFrame.Backgrounds.Tide ? 1.1 : -0.3) - t), 0.7f, Up(0.08 + t), 1, Up(0.95 - t * 1.7));
            }
            path.LineTo(1, Up(0));
            path.Close();
            context.ClipPath(path, SKClipOperation.Intersect, antialias: true);
            var crest = Ink.Hex(ramp[Math.Min(layer, ramp.Length - 1)]);
            using var shader = SKShader.CreateLinearGradient(new SKPoint(0.5f, Up(0.95 - t)), new SKPoint(0.5f, Up(0.2 - t)),
                [crest.Faded(0.6), crest.Faded(0.12)], null, SKShaderTileMode.Clamp);
            using var paint = new SKPaint { Shader = shader };
            context.DrawPaint(paint);
            context.Restore();
        }
        context.Restore();
    }
}
