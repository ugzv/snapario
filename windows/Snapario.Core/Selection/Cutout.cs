using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// Finds the subject of a capture, a card or a photo with round corners, and takes the page round
/// it away.
/// </summary>
public partial record struct CaptureFrame
{
    /// <summary>
    /// Selections retain the source coordinates for notes. Exports crop to the
    /// same matte before sizing the frame and placing the shadow.
    /// </summary>
    public readonly (PixelImage Image, double Radius)? SelectionCutout(PixelImage image) =>
        Cutout(image, exporting: false) is { } cut ? (cut.Image, cut.Radius) : null;

    public readonly (PixelImage Image, Rect Rect)? ExportCutout(PixelImage image) =>
        Cutout(image, exporting: true) is { } cut ? (cut.Image, cut.Rect) : null;

    /// <summary>The pixels of a picture to change, which is what a CGContext holds in the Mac app.</summary>
    sealed class PixelCanvas(PixelImage image)
    {
        public int Width { get; } = image.Width;
        public int Height { get; } = image.Height;
        public Pixel[] Pixels { get; set; } = Pixel.Unpack(image);

        public PixelImage MakeImage() => Pixel.Pack(Pixels, Width, Height);

        /// <summary>
        /// Clears what is outside the rounded box (counted from the top left), blended along its curve.
        /// The share of each edge pixel that lies inside is counted by sampling, so the four corners are mirror
        /// images of one another, as CoreGraphics clips them.
        /// </summary>
        public void ClearOutside(Rect box, double radius) => Pixels = KeepInside(Pixels, Width, Height, box, radius);

        /// <summary>Clears everything but these boxes, which must not overlap.</summary>
        public void ClearOutside(IEnumerable<Rect> boxes)
        {
            using var source = MakeImage().ToSkImage();
            var result = PixelImage.Draw(Width, Height, canvas =>
            {
                canvas.DrawImage(source, 0, 0);
                using var path = new SKPath { FillType = SKPathFillType.EvenOdd };
                path.AddRect(new SKRect(0, 0, Width, Height));
                foreach (var box in boxes) path.AddRect(new SKRect((float)box.MinX, (float)box.MinY, (float)box.MaxX, (float)box.MaxY));
                canvas.ClipPath(path, SKClipOperation.Intersect, antialias: true);
                canvas.Clear(SKColors.Transparent);
            });
            Pixels = Pixel.Unpack(result);
        }
    }

    /// <summary>The pixels with each one kept in proportion to how much of it lies inside a rounded box.</summary>
    internal static Pixel[] KeepInside(Pixel[] pixels, int width, int height, Rect box, double radius)
    {
        var result = new Pixel[pixels.Length];
        const int steps = 16;
        var round = Math.Min(radius, Math.Min(box.Width, box.Height) / 2);
        bool inside(double x, double y)
        {
            if (x < box.MinX || x >= box.MaxX || y < box.MinY || y >= box.MaxY) return false;
            var dx = Math.Max(Math.Max(box.MinX + round - x, x - (box.MaxX - round)), 0);
            var dy = Math.Max(Math.Max(box.MinY + round - y, y - (box.MaxY - round)), 0);
            return dx * dx + dy * dy <= round * round;
        }
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var overlap = new Rect(x, y, 1, 1).Intersection(box);
                if (overlap.IsNull || overlap.Width <= 0 || overlap.Height <= 0) continue;
                // Whole pixels away from the box's edges and corners are kept or lost whole.
                var cornerReach = Math.Ceiling(round);
                var nearEdge = x < box.MinX + cornerReach && y < box.MinY + cornerReach
                    || x + 1 > box.MaxX - cornerReach && y < box.MinY + cornerReach
                    || x < box.MinX + cornerReach && y + 1 > box.MaxY - cornerReach
                    || x + 1 > box.MaxX - cornerReach && y + 1 > box.MaxY - cornerReach;
                double share;
                if (!nearEdge || round <= 0) share = overlap.Width * overlap.Height;
                else
                {
                    var count = 0;
                    for (var b = 0; b < steps; b++)
                    {
                        for (var a = 0; a < steps; a++)
                        {
                            if (inside(x + (a + 0.5) / steps, y + (b + 0.5) / steps)) count += 1;
                        }
                    }
                    share = (double)count / (steps * steps);
                }
                if (share >= 1) { result[y * width + x] = pixels[y * width + x]; continue; }
                var p = pixels[y * width + x];
                result[y * width + x] = Pixel.Rounded((float)(p.R * share), (float)(p.G * share), (float)(p.B * share), (float)(p.A * share));
            }
        }
        return result;
    }

    readonly (PixelImage Image, Rect Rect, double Radius)? Cutout(PixelImage image, bool exporting)
    {
        // The page round the corners is never part of the picture, on any background.
        if (Rounding != null || Math.Min(image.Width, image.Height) < 16) return null;
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var selection = exporting ? null : CopyPixels(image);
        var source = exporting ? image : selection!.MakeImage();
        if (FittedCutout(source, exporting) is { } fitted) return fitted;
        switch (SubjectMask.OutlineIn(source))
        {
            case SubjectMask.Outline.Soft(var mask, var fit):
                {
                    var context = selection ?? CopyPixels(source);
                    var pixels = context.Pixels;
                    if (pixels[0].A != 255) return null;
                    if (fit.Radius > 0)
                    {
                        context.ClearOutside(fit.Rect, fit.Radius);
                    }
                    else
                    {
                        mask.Apply(pixels);
                    }
                    var result = context.MakeImage();
                    var area = exporting ? fit.Rect : bounds;
                    return result.Cropping(area) is { } cropped ? (cropped, area, fit.Radius) : null;
                }
            case SubjectMask.Outline.Uncertain:
                return null;
        }
        if (Card.Find(source, exporting) is not { Count: > 0 } cards)
        {
            if (AvatarCutout(source) is { } avatar) return (avatar, bounds, 0);
            if (OutlineCutout(source, exporting) is { } outlined) return outlined;
            if (!exporting || PhotoEdges.Find(source) is not PhotoEdges edges) return null;
            return edges.Cut(source) is { } cut ? (cut, edges.Rect, edges.Radius) : null;
        }
        var first = cards[0];
        if (selection != null)
        {
            return Isolate(first, selection) is var (isolated, round) ? (isolated, bounds, round) : null;
        }
        if (cards.Count > 1) return GridCutout(image, cards);
        if (image.Cropping(first.Rect) is not { } crop) return null;
        if (first.Radius == 0) return (crop, first.Rect, 0);
        var copy = CopyPixels(crop);
        var copied = copy.Pixels;
        var rect = new Rect(Point.Zero, first.Rect.Size);
        var rim = RimColor(copied, crop.Width, rect, allowPair: true);
        if (!(copied[0].A == 255 || copied[0].A == 0)) return null;
        if (Hairline.Find(copied, crop.Width, rect, first.Radius, Hairline.Cut(first.Rect, bounds)) is Hairline line)
        {
            var inner = line.Inner(rect);
            line.ClearCorners(copied, crop.Width, inner);
            return copy.MakeImage().Cropping(inner) is { } photo ? (photo, inner.Offset(first.Rect.MinX, first.Rect.MinY), line.Radius) : null;
        }
        if (rim is { } edge && CompleteBorder(copy, edge, first.Radius, first.Rect, bounds) is { } fixedImage)
        {
            return (fixedImage, first.Rect, first.Radius);
        }
        if (copied[0].A == 255)
        {
            ClearCorners(copied, crop.Width, rect, first.Radius, rim);
        }
        return (copy.MakeImage(), first.Rect, first.Radius);
    }

    /// <summary>A box that is measured with certainty, which the ways below only come near to.</summary>
    static (PixelImage Image, Rect Rect, double Radius)? FittedCutout(PixelImage image, bool exporting)
    {
        var context = CopyPixels(image);
        var pixels = context.Pixels;
        var grid = new PixelGrid(context.Width, context.Height, pixels);
        var bounds = new Rect(0, 0, grid.Width, grid.Height);
        foreach (var i in new[] { 0, grid.Width - 1, grid.Width * (grid.Height - 1), grid.Width * grid.Height - 1 })
            if (pixels[i].A != 255) return null;
        if (FittedBox.Find(grid) is not { } box) return null;
        // A thin line round a photo goes with the page.
        if (box.Wide > 0 && Hairline.Find(pixels, grid.Width, box.Rect.Integral().Intersection(bounds), box.Radii.Max(),
                                          Hairline.Cut(box.Rect, bounds)) != null) return null;
        // A margin someone dragged is theirs until the picture is shared.
        if (!exporting && !box.Rect.Inset(-2, -2).Contains(bounds)) return null;
        return box.Cut(grid, whole: !exporting) is { } cut ? (cut.Image, cut.Rect, box.Radii.Max()) : null;
    }

    /// <summary>On a page of more than one colour, as a wallpaper, only the thing's own outline can be followed.</summary>
    static (PixelImage Image, Rect Rect, double Radius)? OutlineCutout(PixelImage image, bool exporting)
    {
        var context = CopyPixels(image);
        var pixels = context.Pixels;
        var grid = new PixelGrid(context.Width, context.Height, pixels);
        var bounds = new Rect(0, 0, grid.Width, grid.Height);
        foreach (var i in new[] { 0, grid.Width - 1, grid.Width * (grid.Height - 1), grid.Width * grid.Height - 1 })
            if (pixels[i].A != 255) return null;
        Rect rect;
        var box = RoundedOutline.Find(grid);
        if (box is not { Miss: < 0.004 } && FillOutline.Find(grid) is { } shape)
        {
            // Not a circle's corners, or a tail: the edge is followed as it is.
            shape.Apply(pixels);
            rect = shape.Rect;
        }
        else if (box is { } found)
        {
            found.Clear(grid);
            rect = found.Rect;
        }
        else return null;
        var radius = box?.Radii.Max() ?? 0;
        // A margin someone dragged is theirs until the picture is shared.
        if (!exporting && !rect.Inset(-2, -2).Contains(bounds)) return null;
        var result = context.MakeImage();
        if (!exporting) return (result, bounds, radius);
        return result.Cropping(rect) is { } cropped ? (cropped, rect, radius) : null;
    }

    static (PixelImage Image, double Radius)? Isolate(Card fit, PixelCanvas context)
    {
        var pixels = context.Pixels;
        if (pixels[0].A != 255) return null;
        int w = context.Width, h = context.Height;
        var line = Hairline.Find(pixels, w, fit.Rect, fit.Radius, Hairline.Cut(fit.Rect, new Rect(0, 0, w, h)));
        var card = line?.Inner(fit.Rect) ?? fit.Rect;
        int left = (int)card.MinX, right = (int)card.MaxX;
        int top = (int)card.MinY, bottom = (int)card.MaxY;
        if (left > 0 || top > 0 || right < w || bottom < h)
        {
            for (var y = 0; y < h; y++)
            {
                if (y < top || y >= bottom)
                {
                    Array.Clear(pixels, y * w, w);
                }
                else
                {
                    Array.Clear(pixels, y * w, left);
                    Array.Clear(pixels, y * w + right, w - right);
                }
            }
        }
        if (line is { } thin)
        {
            thin.ClearCorners(pixels, w, card);
            return (context.MakeImage(), thin.Radius);
        }
        var rim = RimColor(pixels, w, fit.Rect);
        ClearCorners(pixels, w, fit.Rect, fit.Radius, rim);
        return (context.MakeImage(), fit.Radius);
    }

    /// <summary>
    /// A status badge breaks the circular outline. Keep both pieces by
    /// clearing only solid page pixels reachable from the outside.
    /// </summary>
    public readonly PixelImage? AvatarCutout(PixelImage image)
    {
        int w = image.Width, h = image.Height;
        if (!(Rounding == null && w >= 32 && w <= 512 && Math.Abs(w - h) <= w / 10)) return null;
        var context = CopyPixels(image);
        var pixels = context.Pixels;
        var page = pixels[0];
        if (page.A != 255) return null;
        for (var i = 0; i < w; i++)
        {
            if (pixels[i] != page || pixels[(h - 1) * w + i] != page) return null;
        }
        for (var i = 0; i < h; i++)
        {
            if (pixels[i * w] != page || pixels[i * w + w - 1] != page) return null;
        }

        // Fit a circle to the middle row and column. Only one quadrant can
        // depart from that outline, where the badge overlaps the portrait.
        static (int First, int Last)? span(int length, Func<int, bool> inside)
        {
            int? first = null, last = null;
            for (var i = 0; i < length; i++) if (inside(i)) { first = i; break; }
            for (var i = length - 1; i >= 0; i--) if (inside(i)) { last = i; break; }
            return first is int f && last is int l ? (f, l) : null;
        }
        if (span(w, i => pixels[h / 2 * w + i] != page) is not { } row
            || span(h, i => pixels[i * w + w / 2] != page) is not { } column) return null;
        int rowCount = row.Last - row.First + 1, columnCount = column.Last - column.First + 1;
        if (!(rowCount > w * 3 / 4 && columnCount > h * 3 / 4 && Math.Abs(rowCount - columnCount) <= 2)) return null;
        int cx = (row.First + row.Last) / 2, cy = (column.First + column.Last) / 2;
        var diagonal = (int)(rowCount / Math.Sqrt(8.0)).Rounded();
        if (Math.Min(Math.Min(cx, cy), Math.Min(w - 1 - cx, h - 1 - cy)) < diagonal + 2) return null;
        var quadrants = new[] { 1, -1 }.SelectMany(x => new[] { x * w + 1, x * w - 1 }).ToArray();
        var matches = quadrants.Count(step =>
        {
            var start = cy * w + cx;
            return pixels[start + step * (diagonal - 2)] != page && pixels[start + step * (diagonal + 2)] == page;
        });
        if (matches < 3) return null;
        var mask = new SubjectMask(w, h);
        mask.RemoveExterior(i => pixels[i] == page);
        mask.Apply(pixels);
        return context.MakeImage();
    }

    static (PixelImage Image, Rect Rect, double Radius)? GridCutout(PixelImage image, List<Card> cards)
    {
        var bounds = cards.Aggregate(Rect.Null, (all, card) => all.Union(card.Rect));
        if (image.Cropping(bounds) is not { } crop) return null;
        var context = CopyPixels(crop);
        var pixels = context.Pixels;
        var inside = new List<Rect>();
        foreach (var card in cards)
        {
            var rect = card.Rect.Offset(-bounds.MinX, -bounds.MinY);
            var rim = RimColor(pixels, crop.Width, rect);
            ClearCorners(pixels, crop.Width, rect, card.Radius, rim);
            inside.Add(rect);
        }
        // Clear only the gutters. Matching colors inside a photo stay opaque.
        context.ClearOutside(inside);
        return (context.MakeImage(), bounds, 0);
    }

    /// <summary>
    /// A tight drag can stop partway through a thin outline. Extend only
    /// the missing strips outside the capture, never paint over the photo.
    /// </summary>
    static PixelImage? CompleteBorder(PixelCanvas image, Pixel rim, double radius, Rect crop, Rect bounds)
    {
        var pixels = image.Pixels;
        int w = image.Width, h = image.Height;
        var skip = (int)Math.Ceiling(radius) + 2;
        if (!(Math.Min(w, h) > 4 * skip)) return null;
        int thickness(int length, Func<int, int, int> offset)
        {
            for (var d = 0; d <= 4; d++)
            {
                for (var i = skip; i < length - skip; i++)
                {
                    if (pixels[offset(i, d)] != rim) return d;
                }
            }
            return 5;
        }
        var top = thickness(w, (a, b) => b * w + a);
        var bottom = thickness(w, (a, b) => (h - 1 - b) * w + a);
        var left = thickness(h, (a, b) => a * w + b);
        var right = thickness(h, (a, b) => a * w + w - 1 - b);
        var full = Math.Max(Math.Max(top, bottom), Math.Max(left, right));
        if (!(full >= 1 && full <= 4 && Math.Min(Math.Min(top, bottom), Math.Min(left, right)) < full
            && (top == full || crop.MinY == bounds.MinY) && (bottom == full || crop.MaxY == bounds.MaxY)
            && (left == full || crop.MinX == bounds.MinX) && (right == full || crop.MaxX == bounds.MaxX))) return null;
        var missingRows = top == 0 && bottom == 0 && left == full && right == full;
        var missingColumns = left == 0 && right == 0 && top == full && bottom == full;
        var intactCorner = Math.Max(top, bottom) == full && Math.Max(left, right) == full
            && new[] { top, bottom, left, right }.Count(v => v > 0) >= 3;
        if (!(intactCorner || missingRows || missingColumns)) return null;
        int extraX = 2 * full - left - right, extraY = 2 * full - top - bottom;
        int width = w + extraX, height = h + extraY;
        var output = new Pixel[width * height];
        // Mirror the intact border. If two opposite edges are missing, the
        // other half of the same curve is across the diagonal.
        var page = pixels[0];
        Pixel edge(int x, int y)
        {
            int dx = Math.Min(x, width - x - 1), dy = Math.Min(y, height - y - 1);
            if (!(Math.Max(dx, dy) < skip + full)) return rim;
            Pixel sample;
            if (missingRows)
            {
                sample = dx < full ? page : pixels[(dx - full) * w + dy];
            }
            else if (missingColumns)
            {
                sample = dy < full ? page : pixels[dx * w + dy - full];
            }
            else
            {
                int sx = left == full ? dx : w - dx - 1, sy = top == full ? dy : h - dy - 1;
                sample = pixels[sy * w + sx];
            }
            if (page.A == 0)
            {
                var share = sample.A / 255f;
                return Pixel.Rounded(rim.R * share, rim.G * share, rim.B * share, rim.A * share);
            }
            return sample == page || Unblend(sample, page, rim).A < 255 ? sample : rim;
        }
        int x0 = full - left, y0 = full - top;
        for (var y = 0; y < height; y++)
        {
            if (y < y0 || y >= y0 + h)
            {
                for (var x = 0; x < width; x++) output[y * width + x] = edge(x, y);
            }
            else
            {
                Array.Copy(pixels, (y - y0) * w, output, y * width + x0, w);
                for (var x = 0; x < x0; x++) output[y * width + x] = edge(x, y);
                for (var x = x0 + w; x < width; x++) output[y * width + x] = edge(x, y);
            }
        }
        // Recover alpha after filling the outline, so pale photo pixels
        // touching the drag boundary cannot be mistaken for page tint.
        var restored = radius + (double)(extraX + extraY) / 2;
        if (page.A == 255)
        {
            ClearCorners(output, width, new Rect(0, 0, width, height), restored, rim);
        }
        return Pixel.Pack(output, width, height);
    }

    /// <summary>A crop can still have the backing store and stride of the entire display. A copy does not.</summary>
    static PixelCanvas CopyPixels(PixelImage image) => new(image);

    static Pixel? RimColor(Pixel[] pixels, int w, Rect rect, bool allowPair = false)
    {
        int left = (int)rect.MinX, right = (int)rect.MaxX;
        int top = (int)rect.MinY, bottom = (int)rect.MaxY;
        var page = pixels[top * w + left];
        // A thin solid rim can look like a blend of the page and a dark
        // photo. Use the rim itself as the reference when three sides agree.
        int midX = (int)rect.MidX, midY = (int)rect.MidY;
        Pixel[] sides = [pixels[top * w + midX], pixels[(bottom - 1) * w + midX], pixels[midY * w + left], pixels[midY * w + right - 1]];
        foreach (var color in sides)
        {
            if (color.A == 255 && color != page && sides.Count(s => s == color) >= 3) return color;
        }
        if (!allowPair) return null;
        foreach (var i in new[] { 0, 2 })
        {
            if (sides[i] == sides[i + 1] && sides[i].A == 255 && sides[i] != page)
            {
                var inside = i == 0 ? pixels[(top + 4) * w + midX] : pixels[midY * w + left + 4];
                if (inside != sides[i]) return sides[i];
            }
        }
        return null;
    }

    static void ClearCorners(Pixel[] pixels, int w, Rect rect, double radius, Pixel? rim)
    {
        int left = (int)rect.MinX, right = (int)rect.MaxX;
        int top = (int)rect.MinY, bottom = (int)rect.MaxY;
        var page = pixels[top * w + left];
        // Approach from the nearer side of each arc. At the top of a curve
        // many pixels in one row are blended, but only one or two per column.
        var reach = Math.Min((int)Math.Ceiling(radius) + 2, Math.Min(right - left, bottom - top) / 2);
        foreach (var (x, dx) in new[] { (left, 1), (right - 1, -1) })
        {
            foreach (var (y, dy) in new[] { (top, w), (bottom - 1, -w) })
            {
                var corner = y * w + x;
                for (var d = 0; d < reach; d++)
                {
                    foreach (var (along, inward) in new[] { (dx, dy), (dy, dx) })
                    {
                        // Past the edge, the page's colour is the card's own.
                        byte covered = 0;
                        for (var i = 0; i <= d; i++)
                        {
                            // Well inside the curve, the page's colour is the card's own too.
                            double a = radius - d - 0.5, b = radius - i - 0.5;
                            if (!(a <= 0 || b <= 0 ? i < 2 : double.Hypot(a, b) > radius * 0.9 - 3)) break;
                            var j = corner + d * along + i * inward;
                            if (pixels[j] == page && covered == 0) { pixels[j] = Pixel.Zero; continue; }
                            if (pixels[j].A != 255) break;
                            var next = rim ?? pixels[j + dx + dy];
                            var recovered = Unblend(pixels[j], page, next);
                            if (recovered == pixels[j] || recovered.A < covered && rim != null) break;
                            pixels[j] = recovered;
                            covered = recovered.A;
                        }
                    }
                }
            }
        }
    }

    /// <summary>Recover coverage only when the edge is a blend of the page and its neighbour.</summary>
    static Pixel Unblend(Pixel pixel, Pixel page, Pixel next)
    {
        if (pixel.A != 255 || next.A != 255) return pixel;
        float dr = next.R - page.R, dg = next.G - page.G, db = next.B - page.B, da = next.A - page.A;
        float er = pixel.R - page.R, eg = pixel.G - page.G, eb = pixel.B - page.B, ea = pixel.A - page.A;
        var length = dr * dr + dg * dg + db * db + da * da;
        if (!(length > 100)) return pixel;
        var alpha = (er * dr + eg * dg + eb * db + ea * da) / length;
        float rr = er - dr * alpha, rg = eg - dg * alpha, rb = eb - db * alpha, ra = ea - da * alpha;
        if (!(alpha > 0 && alpha < 1 && rr * rr + rg * rg + rb * rb + ra * ra < 12)) return pixel;
        return Pixel.Rounded(next.R * alpha, next.G * alpha, next.B * alpha, next.A * alpha);
    }

    /// <summary>
    /// Check only the triangles around the proposed arcs, in the covered copy.
    /// Each corner can have its own tint, but no text, lines or cutouts.
    /// </summary>
    internal static bool HasPlainCorners(PixelImage image, double radius)
    {
        var side = (int)Math.Ceiling(radius) + 1;
        if (side > image.Width || side > image.Height) return false;
        var p = image.Pixels;
        foreach (var left in new[] { 0, image.Width - side })
        {
            foreach (var top in new[] { 0, image.Height - side })
            {
                int Index(int x, int y) =>
                    ((top + (top == 0 ? y : side - 1 - y)) * image.Width + left + (left == 0 ? x : side - 1 - x)) * 4;
                var b = Index(0, 0);
                for (var y = 0; y < side; y++)
                {
                    for (var x = 0; x < side - y; x++)
                    {
                        var i = Index(x, y);
                        if (p[i + 3] != 255 || Math.Abs(p[i] - p[b]) > 5 || Math.Abs(p[i + 1] - p[b + 1]) > 5
                            || Math.Abs(p[i + 2] - p[b + 2]) > 5) return false;
                    }
                }
            }
        }
        return true;
    }
}
