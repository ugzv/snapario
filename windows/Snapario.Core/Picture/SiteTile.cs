using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// How to show a site's icon as an app tile. On its own, a clay star on a peach background or a black
/// cat on a dark one is hard to see. On a plate it reads the same on any background. A finished icon
/// fills the tile, and what was cut from its corners gets the colour of its rim. As SiteTile on the Mac.
/// </summary>
/// <param name="Plate">The plate's colour, 0 to 1.</param>
/// <param name="Ink">What to paint the whole mark with. Null keeps its own colours.</param>
/// <param name="Mark">Where the mark is in the icon, in shares of its side from the top left.</param>
/// <param name="Share">The mark's longer side as a share of the tile. A thin mark gets more room than a solid one.</param>
internal sealed record SiteTile(SiteTile.Color Plate, SiteTile.Color? Ink, Rect Mark, double Share)
{
    internal readonly record struct Color(double R, double G, double B)
    {
        public double Light => 0.299 * R + 0.587 * G + 0.114 * B;
        public double Chroma => Math.Max(R, Math.Max(G, B)) - Math.Min(R, Math.Min(G, B));
        public Color Mixed(Color with, double part) =>
            new(R + (with.R - R) * part, G + (with.G - G) * part, B + (with.B - B) * part);
        public SKColor Skia => Snapario.Core.Ink.Srgb(R, G, B);
    }

    /// <summary>The side of the picture <see cref="Of(byte[])"/> reads.</summary>
    internal const int Side = 64;
    static readonly Color white = new(1, 1, 1), black = new(0.13, 0.135, 0.155);

    /// <summary>True for an icon that goes to the edge of its picture, so it can be drawn pixel for pixel.</summary>
    public bool IsWhole => Share == 1 && Mark == new Rect(0, 0, 1, 1);

    public static SiteTile? Of(PixelImage icon) =>
        Of(PixelImage.Draw(Side, Side, canvas => icon.DrawCrisp(canvas, Fitted(icon, new SKRect(0, 0, Side, Side)))).Pixels);

    /// <summary><paramref name="pixels"/> is the icon at <see cref="Side"/>, RGBA with alpha multiplied in. Null when nothing is on it.</summary>
    internal static SiteTile? Of(byte[] pixels)
    {
        if (pixels.Length != Side * Side * 4) return null;
        var solid = Enumerable.Range(0, Side * Side).Select(at => pixels[at * 4 + 3] > 100).ToArray();
        var seen = Enumerable.Range(0, solid.Length).Where(at => solid[at]).ToArray();
        if (seen.Length == 0) return null;
        int top = seen[0] / Side, bottom = seen[^1] / Side, left = seen.Min(at => at % Side), right = seen.Max(at => at % Side);
        int width = right - left + 1, height = bottom - top + 1;
        const double unit = 1.0 / Side;
        var mark = new Rect(left * unit, top * unit, width * unit, height * unit);
        Color ColorAt(int at)
        {
            double alpha = pixels[at * 4 + 3];
            return new(pixels[at * 4] / alpha, pixels[at * 4 + 1] / alpha, pixels[at * 4 + 2] / alpha);
        }
        if (IsFinished(solid, left, top, width, height, seen.Length))
        {
            // A little inside the edge, which is mixed with what the icon stood on.
            bool Inside(int at, int reach)
            {
                int x = at % Side, y = at / Side;
                return x - reach >= left && x + reach <= right && y - reach >= top && y + reach <= bottom
                    && solid[at - reach] && solid[at + reach] && solid[at - reach * Side] && solid[at + reach * Side];
            }
            var rim = seen.Where(at => Inside(at, 1) && !Inside(at, 4)).Select(ColorAt).ToArray();
            // A mark may run up to the edge of its white plate, so a fifth of white is enough.
            if (rim.Count(c => Math.Min(c.R, Math.Min(c.G, c.B)) > 0.94) * 5 >= rim.Length) return new(white, null, mark, 1);
            double Middle(Func<Color, double> part) => rim.Select(part).Order().ElementAt(rim.Length / 2);
            return new(new(Middle(c => c.R), Middle(c => c.G), Middle(c => c.B)), null, mark, 1);
        }

        var colors = seen.Select(ColorAt).ToArray();
        double Part(Func<Color, bool> matches) => (double)colors.Count(matches) / colors.Length;
        var vivid = colors.Where(c => c.Chroma >= 0.15).ToArray();
        var average = vivid.Length == 0 ? default : new Color(vivid.Average(c => c.R), vivid.Average(c => c.G), vivid.Average(c => c.B));
        var close = vivid.Count(c => Math.Max(Math.Abs(c.R - average.R), Math.Max(Math.Abs(c.G - average.G), Math.Abs(c.B - average.B))) < 0.2);
        Color plate;
        Color? ink;
        // One colour: the mark goes white on it, or dark when it is too bright for white.
        if (vivid.Length >= colors.Length * 0.95 && close >= vivid.Length * 0.9)
            (plate, ink) = (average, average.Light > 0.69 ? average.Mixed(default, 0.82) : white);
        else if (Part(c => c.Chroma < 0.15 && c.Light < 0.45) >= 0.9) (plate, ink) = (black, white);
        // Several colours stay as they are, on what they stand out from.
        else (plate, ink) = (Part(c => c.Light > 0.78) >= 0.85 ? black : average.Chroma > 0.3 ? white.Mixed(average, 0.1) : white, null);

        double wide = Math.Max(width, height), cover = seen.Length / (wide * wide);
        var ideal = 0.66 * Math.Pow(0.5 / Math.Max(cover, 0.16), 0.28);
        // Its far corners stay clear of the tile's rounded ones.
        double midX = (left + right) / 2.0, midY = (top + bottom) / 2.0;
        var far = seen.Max(at => double.Hypot(at % Side - midX, at / Side - midY));
        return new(plate, ink, mark, Math.Clamp(Math.Min(ideal, 0.9 / Math.Max(far / (wide / 2), 0.75)), 0.56, 0.78));
    }

    /// <summary>One solid piece with four straight sides, or a disc.</summary>
    static bool IsFinished(bool[] solid, int left, int top, int width, int height, int count)
    {
        if (Math.Min(width, height) * 100 < Math.Max(width, height) * 86) return false;
        double radius = Math.Max(width, height) / 2.0, midX = left + (width - 1) / 2.0, midY = top + (height - 1) / 2.0;
        int both = 0, either = 0;
        for (var at = 0; at < solid.Length; at++)
        {
            var disc = double.Hypot(at % Side - midX, at / Side - midY) <= radius;
            if (disc && solid[at]) both++;
            if (disc || solid[at]) either++;
        }
        if (both * 100 >= either * 93) return true;
        const int inset = 2;
        if (count * 10 < width * height * 8) return false;
        for (var x = left + width / 4; x < left + width - width / 4; x++)
            if (!solid[(top + inset) * Side + x] || !solid[(top + height - 1 - inset) * Side + x]) return false;
        for (var y = top + height / 4; y < top + height - height / 4; y++)
            if (!solid[y * Side + left + inset] || !solid[y * Side + left + width - 1 - inset]) return false;
        return true;
    }

    /// <summary>The smooth corners of an app icon, which start to bend earlier than a circle's and have no point where they begin.</summary>
    static SKPath Outline(SKRect square)
    {
        var path = new SKPath();
        double radius = square.Width * 0.44, flat = square.Width / 2 - radius;
        const int steps = 16;
        for (var corner = 0; corner < 4; corner++)
        {
            for (var step = 0; step <= steps; step++)
            {
                var angle = (double)step / steps * Math.PI / 2;
                double x = flat + radius * Math.Sqrt(Math.Max(0, Math.Cos(angle))), y = flat + radius * Math.Sqrt(Math.Max(0, Math.Sin(angle)));
                var (dx, dy) = corner switch { 0 => (x, y), 1 => (-y, x), 2 => (-x, -y), _ => (y, -x) };
                var point = new SKPoint((float)(square.MidX + dx), (float)(square.MidY + dy));
                if (path.IsEmpty) path.MoveTo(point); else path.LineTo(point);
            }
        }
        path.Close();
        return path;
    }

    static SKRect Fitted(PixelImage icon, SKRect rect)
    {
        var scale = Math.Min(rect.Width / icon.Width, rect.Height / icon.Height);
        return SKRect.Create(rect.MidX - icon.Width * scale / 2, rect.MidY - icon.Height * scale / 2, icon.Width * scale, icon.Height * scale);
    }

    /// <summary>
    /// Draws a site icon as an app tile, with light from above and a fine edge that keeps a white one
    /// apart from a white page.
    /// </summary>
    public static void Draw(PixelImage icon, SiteTile? tile, SKCanvas canvas, SKRect rect)
    {
        canvas.Save();
        using var shape = Outline(rect);
        canvas.ClipPath(shape, SKClipOperation.Intersect, antialias: true);
        if (tile is null) icon.DrawCrisp(canvas, Fitted(icon, rect));
        else
        {
            using var plate = new SKPaint { Color = tile.Plate.Skia };
            canvas.DrawRect(rect, plate);
            // The whole icon's side, so that its mark comes out at the tile's share and in the middle.
            var side = (float)(rect.Width * tile.Share / Math.Max(tile.Mark.Width, tile.Mark.Height));
            var whole = SKRect.Create(rect.MidX - (float)tile.Mark.MidX * side, rect.MidY - (float)tile.Mark.MidY * side, side, side);
            canvas.SaveLayer();
            icon.DrawCrisp(canvas, Fitted(icon, whole));
            if (tile.Ink is { } ink)
            {
                using var paint = new SKPaint { Color = ink.Skia, BlendMode = SKBlendMode.SrcIn };
                canvas.DrawRect(rect, paint);
            }
            canvas.Restore();
        }
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, rect.Top), new SKPoint(0, rect.Bottom),
            [Snapario.Core.Ink.Gray(1, 0.13), Snapario.Core.Ink.Gray(1, 0), Snapario.Core.Ink.Gray(0, 0), Snapario.Core.Ink.Gray(0, 0.07)],
            [0, 0.5f, 0.5f, 1], SKShaderTileMode.Clamp);
        using var light = new SKPaint { Shader = shader };
        canvas.DrawRect(rect, light);
        // Half of each line is outside the clip.
        var line = Math.Max(1, rect.Width / 66);
        foreach (var (gray, alpha, width) in new[] { (1.0, 0.14, line * 4), (0.0, 0.16, line * 2) })
        {
            using var edge = new SKPaint { Color = Snapario.Core.Ink.Gray(gray, alpha), IsStroke = true, StrokeWidth = width, IsAntialias = true };
            canvas.DrawPath(shape, edge);
        }
        canvas.Restore();
    }
}
