using SkiaSharp;

namespace Snapario.Core;

/// <summary>
/// The true outline of a thing that was picked: its edges, its corners and its border. A pick is
/// read from a coarse picture and can be a few pixels off, which shows as soon as a line is drawn
/// round it or it is covered.
/// </summary>
/// <param name="Rect">In pixels from the top left.</param>
/// <param name="Radii">At the top left, top right, bottom left and bottom right. 0 is square.</param>
/// <param name="Border">How wide its border is, and 0 without one.</param>
public sealed record ThingShape(Rect Rect, double[] Radii, double Border)
{
    public double Radius => Radii.Max();

    /// <summary>
    /// The box that <paramref name="rect"/> was meant for, or null when there is none that is certain.
    /// <paramref name="within"/> is how many pixels a side may be off.
    /// </summary>
    public static ThingShape? Find(Rect rect, PixelImage image, double within = 10)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        // Some page has to be seen round it, but not what is next to it.
        // The sides of a card can have been read only from where its corners end, so a large box is
        // looked for further out when it is not where it was said to be.
        double[] far = Math.Min(rect.Width, rect.Height) >= 120 && within >= 10 ? [20] : [];
        foreach (var reach in (double[])[10, 6, 3, .. far])
        {
            var near = reach > 10 ? 18 : within;
            var area = rect.Inset(-reach, -reach).Integral().Intersection(bounds);
            if (!(area.Width >= 14 && area.Height >= 14) || image.Cropping(area) is not { } crop) continue;
            var grid = new PixelGrid(crop.Width, crop.Height, Pixel.Unpack(crop));
            ThingShape? Shape(Rect box, double[] radii, double border)
            {
                var found = box.Offset(area.MinX, area.MinY);
                return bounds.Inset(-1, -1).Contains(found) ? new ThingShape(found, radii, border) : null;
            }
            if (FittedBox.Find(grid) is { } box && Shape(box.Rect, box.Radii, box.Wide) is { } fitted
                && fitted.Rect.IsClose(rect, Math.Min(near, reach + 1))) return fitted;
            // Beside a round button there can be more than the page: the edge of the bar it is in.
            if (reach < 10 && RoundedOutline.Find(grid) is { Miss: < 0.06 } outline && Shape(outline.Rect, outline.Radii, 0) is { } rounded
                && rounded.Rect.IsClose(rect, Math.Min(near, reach + 1))) return rounded;
        }
        return null;
    }

    /// <summary>
    /// As <see cref="Find"/>, and also for a button that <paramref name="rect"/> stops short of, or
    /// runs out of into the next one.
    /// </summary>
    public static ThingShape? Whole(Rect rect, PixelImage image, double within = 10)
    {
        if (Find(rect, image, within) is { } found) return found;
        if (OwnColor.Fit(rect, image) is not Rect whole) return null;
        return Find(whole, image, 4) ?? new ThingShape(whole, [0, 0, 0, 0], 0);
    }

    /// <summary>
    /// The boxes with the true edges and corners of the buttons, cards and photos among them. They
    /// are measured in <paramref name="size"/>. It leaves half of the PC free, for the picture that is
    /// taken meanwhile, and ends early once <paramref name="stopped"/> says nobody waits for it.
    /// </summary>
    public static List<ScreenBox> Sharpen(IReadOnlyList<ScreenBox> boxes, PixelImage image, Size size, Func<bool>? stopped = null)
    {
        var pixels = new Size(image.Width, image.Height);
        var across = pixels.Width / Math.Max(size.Width, 1);
        var sharp = boxes.ToArray();
        var half = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount / 2) };
        Parallel.For(0, sharp.Length, half, (index, loop) =>
        {
            if (stopped?.Invoke() == true)
            {
                loop.Stop();
                return;
            }
            var box = sharp[index];
            // An icon is not the ring or the button round it.
            if (box.IsWriting == true) return;
            var read = box.Rect.SharesOf(size).ScaledTo(pixels);
            if ((box.IsDetail ? Find(read, image, 2 * across) : Whole(read, image)) is not { } shape) return;
            sharp[index].Rect = shape.Rect.SharesOf(pixels).ScaledTo(size);
            sharp[index].CornerRadius = shape.Radius / across;
            sharp[index].IsExact = true;
        });
        return [.. sharp];
    }

    /// <summary>Whether the middle of a pixel is so far inside its edge.</summary>
    public bool Contains(int x, int y, double inset)
    {
        double px = x + 0.5, py = y + 0.5;
        bool right = px > Rect.MidX, low = py > Rect.MidY;
        var r = Radii[(right ? 1 : 0) + (low ? 2 : 0)];
        double a = right ? Rect.MaxX - px : px - Rect.MinX, b = low ? Rect.MaxY - py : py - Rect.MinY;
        return (a < r && b < r ? r - double.Hypot(r - a, r - b) : Math.Min(a, b)) >= inset;
    }

    /// <summary>Its outline, so far inside the edge.</summary>
    public SKPath Path(double inset = 0)
    {
        var box = Rect.Inset(inset, inset);
        var r = Radii.Select(radius => (float)Math.Min(Math.Max(0, radius - inset), Math.Min(box.Width, box.Height) / 2)).ToArray();
        var path = new SKPath();
        float left = (float)box.MinX, top = (float)box.MinY, right = (float)box.MaxX, bottom = (float)box.MaxY;
        float midX = (float)box.MidX, midY = (float)box.MidY;
        path.MoveTo(midX, top);
        path.ArcTo(new SKPoint(right, top), new SKPoint(right, midY), r[1]);
        path.ArcTo(new SKPoint(right, bottom), new SKPoint(midX, bottom), r[3]);
        path.ArcTo(new SKPoint(left, bottom), new SKPoint(left, midY), r[2]);
        path.ArcTo(new SKPoint(left, top), new SKPoint(midX, top), r[0]);
        path.Close();
        return path;
    }
}
