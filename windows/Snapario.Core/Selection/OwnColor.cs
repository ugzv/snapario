namespace Snapario.Core;

/// <summary>
/// Puts one side of a button right by the button's own colour. A picture on it can end the pick
/// halfway, and a button joined to another can have the pick run into its neighbour.
/// </summary>
sealed class OwnColor
{
    enum Side { Left, Right, Top, Bottom }

    static readonly Side[] sides = Enum.GetValues<Side>();
    readonly PixelGrid grid;
    readonly Pixel fill;

    OwnColor(PixelGrid grid, Pixel fill) => (this.grid, this.fill) = (grid, fill);

    /// <summary><paramref name="rect"/> with its wrong side put right, or null when no side is certainly wrong.</summary>
    public static Rect? Fit(Rect rect, PixelImage image)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var box = rect.Integral().Intersection(bounds);
        if (!(box.Width >= 24 && box.Height >= 14 && box.Width * box.Height < bounds.Width * bounds.Height / 4)) return null;
        var far = Math.Min(Math.Max(box.Width, box.Height) * 1.5, 900);
        var area = box.Inset(-far, -far).Intersection(bounds).Integral();
        if (image.Cropping(area) is not { } crop) return null;
        var grid = new PixelGrid(crop.Width, crop.Height, Pixel.Unpack(crop));
        var inside = box.Offset(-area.MinX, -area.MinY);
        if (Commonest(inside, grid) is not Pixel fill) return null;
        return new OwnColor(grid, fill).Fit(inside)?.Offset(area.MinX, area.MinY);
    }

    /// <summary>The colour that most of it has, if any has a third.</summary>
    static Pixel? Commonest(Rect box, PixelGrid grid)
    {
        var counts = new Dictionary<Pixel, int>();
        var all = 0;
        for (var y = (int)box.MinY + 2; y < (int)box.MaxY - 2; y += 2)
        {
            for (var x = (int)box.MinX + 2; x < (int)box.MaxX - 2; x += 3)
            {
                var pixel = grid.Pixels[y * grid.Width + x];
                counts[pixel] = counts.GetValueOrDefault(pixel) + 1;
                all++;
            }
        }
        if (counts.Count == 0) return null;
        var most = counts.MaxBy(c => c.Value);
        return most.Value * 3 > all ? most.Key : null;
    }

    static bool Same(Pixel? a, Pixel b) => a is Pixel p
        && Math.Abs(p.R - b.R) <= 6 && Math.Abs(p.G - b.G) <= 6 && Math.Abs(p.B - b.B) <= 6;

    /// <summary>The point so far along a side, and so far outside it.</summary>
    Pixel? At(Side side, Rect box, int along, int outside)
    {
        var (x, y) = side switch
        {
            Side.Left => ((int)box.MinX - outside, (int)box.MinY + along),
            Side.Right => ((int)box.MaxX - 1 + outside, (int)box.MinY + along),
            Side.Top => ((int)box.MinX + along, (int)box.MinY - outside),
            _ => ((int)box.MinX + along, (int)box.MaxY - 1 + outside),
        };
        return x >= 0 && y >= 0 && x < grid.Width && y < grid.Height ? grid.Pixels[y * grid.Width + x] : null;
    }

    static int Length(Side side, Rect box) => (int)(side is Side.Left or Side.Right ? box.Height : box.Width);

    /// <summary>How much of a line along a side has a colour.</summary>
    double Amount(Pixel color, Side side, Rect box, int outside)
    {
        int length = Length(side, box), count = 0;
        for (var along = 0; along < length; along++) if (Same(At(side, box, along, outside), color)) count++;
        return (double)count / length;
    }

    /// <summary>Whether its colour ends at a side, and the colour that is next to it there.</summary>
    Pixel? Edge(Side side, Rect box)
    {
        int length = Length(side, box), ends = length / 5, inside = 0, both = 0;
        var next = new Dictionary<Pixel, int>();
        for (var along = ends; along < length - ends; along++)
        {
            if (!Same(At(side, box, along, -3), fill)) continue;
            if (At(side, box, along, 3) is not Pixel pixel) return null;
            inside++;
            if (Same(pixel, fill)) both++;
            next[pixel] = next.GetValueOrDefault(pixel) + 1;
        }
        if (inside == 0 || inside * 10 < (length - 2 * ends) * 4 || both * 10 > inside) return null;
        return next.MaxBy(n => n.Value).Key;
    }

    /// <summary>Three sides have to be right, or it is not known to be a thing of one colour.</summary>
    Rect? Fit(Rect box)
    {
        var edges = sides.Select(side => (Side: side, Page: Edge(side, box))).ToArray();
        if (edges.Count(e => e.Page is null) != 1) return null;
        var side = edges.First(e => e.Page is null).Side;
        var pages = edges.Where(e => e.Page is not null).Select(e => e.Page!.Value).ToArray();
        int across = (int)(side is Side.Left or Side.Right ? box.Width : box.Height), thick = Length(side, box);
        // From where it is certainly the thing, outwards.
        var start = -Math.Min(across / 4, 44);
        if (Amount(fill, side, box, start) <= 0.3) return null;
        int last = start, at = start;
        var before = 1.0;
        while (at < across / 2)
        {
            at++;
            var has = Amount(fill, side, box, at);
            if (has > 0.03) last = at;
            // The page, or a thin line that parts it from the next one.
            else if ((before > 0.9 && Enumerable.Range(2, 5).Any(on => Amount(fill, side, box, at + on) > 0.9)) || (at - last) * 2 > thick * 3 || pages.Any(page => Amount(page, side, box, at) > 0.5)) break;
            before = has;
        }
        if (at >= across / 2 || Math.Abs(last) < 3) return null;
        var whole = side switch
        {
            Side.Left => new Rect(box.MinX - last, box.MinY, box.Width + last, box.Height),
            Side.Right => new Rect(box.MinX, box.MinY, box.Width + last, box.Height),
            Side.Top => new Rect(box.MinX, box.MinY - last, box.Width, box.Height + last),
            _ => new Rect(box.MinX, box.MinY, box.Width, box.Height + last),
        };
        return sides.All(s => s == side || Edge(s, whole) is not null) ? whole : null;
    }
}
