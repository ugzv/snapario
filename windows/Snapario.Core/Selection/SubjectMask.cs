namespace Snapario.Core;

/// <summary>
/// Coverage of a screenshot subject. A pixel with the page color can belong
/// to the subject. Only the background connected to the outside can be removed.
/// </summary>
internal sealed class SubjectMask
{
    public int Width { get; }
    public int Height { get; }
    readonly byte[] coverage;

    public SubjectMask(int width, int height)
    {
        Width = width;
        Height = height;
        coverage = new byte[width * height];
        Array.Fill(coverage, (byte)255);
    }

    void Neighbors(int i, Action<int> visit)
    {
        if (i % Width > 0) visit(i - 1);
        if (i % Width < Width - 1) visit(i + 1);
        if (i >= Width) visit(i - Width);
        if (i < coverage.Length - Width) visit(i + Width);
    }

    /// <summary>Mark each pixel once, including rejected edge pixels.</summary>
    public void RemoveExterior(Func<int, bool> background)
    {
        var pending = new List<int> { 0 };
        coverage[0] = 0;
        while (pending.Count > 0)
        {
            var i = pending[^1];
            pending.RemoveAt(pending.Count - 1);
            Neighbors(i, j =>
            {
                if (coverage[j] != 255) return;
                if (background(j))
                {
                    coverage[j] = 0;
                    pending.Add(j);
                }
                else
                {
                    coverage[j] = 254;
                }
            });
        }
    }

    internal abstract record Outline
    {
        public sealed record Sharp : Outline;
        public sealed record Uncertain : Outline;
        public sealed record Soft(SubjectMask Mask, Card Fit) : Outline;
    }

    /// <summary>
    /// A cast shadow changes gradually as we move in from the page. A
    /// control's edge changes sharply, even when its center is pure white.
    /// </summary>
    public static Outline OutlineIn(PixelImage image)
    {
        int w = image.Width, h = image.Height;
        if (Math.Min(w, h) < 24) return new Outline.Sharp();
        var data = Pixel.Unpack(image);
        var page = data[0];
        // A cut-out already: nothing but transparent black at the corner.
        if (page == Pixel.Zero) return new Outline.Sharp();
        if (data[w - 1] != page || data[w * h - w] != page || data[w * h - 1] != page) return new Outline.Sharp();
        int distance(int i)
        {
            var p = data[i];
            return Math.Max(Math.Max(Math.Abs(p.R - page.R), Math.Abs(p.G - page.G)),
                Math.Max(Math.Abs(p.B - page.B), Math.Abs(p.A - page.A)));
        }

        // Prefer a lossless edge for crisp screenshots. Look for a ramp
        // of faint tones outside the outline on several independent rays.
        bool ramp(int start, int step, int length)
        {
            var faint = 0;
            for (var d = 0; d < length / 4; d++)
            {
                var value = distance(start + d * step);
                if (value >= 10) return faint >= 3;
                faint = value > 0 ? faint + 1 : 0;
            }
            return false;
        }
        var ramps = 0;
        for (var n = 1; n <= 3; n++)
        {
            int x = w * n / 4, y = h * n / 4;
            if (ramp(x, w, h)) ramps += 1;
            if (ramp((h - 1) * w + x, -w, h)) ramps += 1;
            if (ramp(y * w, 1, w)) ramps += 1;
            if (ramp(y * w + w - 1, -1, w)) ramps += 1;
        }
        if (ramps < 3) return new Outline.Sharp();
        var mask = new SubjectMask(w, h);
        mask.RemoveExterior(i =>
        {
            var value = distance(i);
            if (value < 9) return true;
            if (!(value < 40 && i % w >= 2 && i % w < w - 2 && i >= 2 * w && i < w * (h - 2))) return false;
            var nearby = Math.Min(Math.Min(distance(i - 2), distance(i + 2)), Math.Min(distance(i - 2 * w), distance(i + 2 * w)));
            return value - nearby < 9;
        });
        return mask.SingleSubject(distance) is Card bounds ? new Outline.Soft(mask, bounds) : new Outline.Uncertain();
    }

    /// <summary>Reject leaking outlines, isolated text and extra marks in the margin.</summary>
    Card? SingleSubject(Func<int, int> distance)
    {
        var start = Array.FindIndex(coverage, c => c != 0);
        if (start < 0) return null;
        var seen = (byte[])coverage.Clone();
        var pending = new List<int> { start };
        seen[start] = 0;
        int count = 0, left = Width, right = 0, top = Height, bottom = 0;
        while (pending.Count > 0)
        {
            var i = pending[^1];
            pending.RemoveAt(pending.Count - 1);
            int x = i % Width, y = i / Width;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
            count += 1;
            Neighbors(i, j =>
            {
                if (seen[j] != 0) { seen[j] = 0; pending.Add(j); }
            });
        }
        int w = right - left + 1, h = bottom - top + 1;
        if (!(left > 0 && top > 0 && right < Width - 1 && bottom < Height - 1
            && w * 5 >= Width * 3 && h * 5 >= Height * 3 && count * 2 > w * h
            && !seen.Any(s => s != 0))) return null;
        var rect = new Rect(left, top, w, h);
        // A rounded rectangle loses (4 - π)r² of its area to the corners.
        // Smooth a noisy contour only if the entire edge agrees with that fit.
        var radius = Math.Sqrt((double)(w * h - count) / (4 - Math.PI));
        if (radius >= 2 && radius <= Math.Min(rect.Width, rect.Height) / 2 && AllOnArc(rect, radius))
        {
            // A cast shadow can merge with one side of a faint rim. Follow
            // it to the first contrast peak shared by the straight edge.
            int inset(int middle, int along, int inward, int length)
            {
                var span = (length - 2 * (int)Math.Ceiling(radius)) / 4;
                if (span < 2) return 0;
                for (var d = 0; d < 2; d++)
                {
                    for (var offset = -span; offset <= span; offset++)
                    {
                        var i = middle + offset * along + d * inward;
                        int outer = distance(i), inner = distance(i + inward);
                        if (!(inner < 40 && inner > outer + 2)) return d;
                    }
                }
                return 2;
            }
            int midX = left + w / 2, midY = (top + h / 2) * Width;
            var x0 = left + inset(midY + left, Width, 1, h);
            var x1 = right - inset(midY + right, Width, -1, h);
            var y0 = top + inset(top * Width + midX, 1, Width, w);
            var y1 = bottom - inset(bottom * Width + midX, 1, -Width, w);
            var fit = new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
            return new Card(fit, Math.Min(radius, Math.Min(fit.Width / 2, fit.Height / 2)));
        }
        return new Card(rect.Inset(-1, -1), 0);
    }

    bool AllOnArc(Rect rect, double radius)
    {
        for (var i = 0; i < coverage.Length; i++)
        {
            if (coverage[i] != 254) continue;
            var dx = Math.Max(0, Math.Abs(i % Width + 0.5 - rect.MidX) - rect.Width / 2 + radius);
            var dy = Math.Max(0, Math.Abs(i / Width + 0.5 - rect.MidY) - rect.Height / 2 + radius);
            // Allow two pixels of shadow noise plus subpixel rounding.
            if (!(Math.Abs(Math.Sqrt(dx * dx + dy * dy) - (radius - 0.5)) <= 2.5)) return false;
        }
        return true;
    }

    /// <summary>
    /// Feather just the transition band. Preserve every covered interior
    /// pixel, including lettering and highlights that match the background.
    /// </summary>
    public void Apply(Pixel[] pixels)
    {
        for (var i = 0; i < coverage.Length; i++)
        {
            if (coverage[i] == 255) continue;
            int x = i % Width, y = i / Width;
            if (!(x > 0 && x < Width - 1 && y > 0 && y < Height - 1)) { pixels[i] = Pixel.Zero; continue; }
            var weight = 0;
            for (var row = -1; row <= 1; row++)
            {
                for (var col = -1; col <= 1; col++)
                {
                    if (coverage[i + row * Width + col] != 0) weight += (row == 0 ? 2 : 1) * (col == 0 ? 2 : 1);
                }
            }
            var share = weight / 16f;
            var p = pixels[i];
            pixels[i] = Pixel.Rounded(p.R * share, p.G * share, p.B * share, p.A * share);
        }
    }
}
