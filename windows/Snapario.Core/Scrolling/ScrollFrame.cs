using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Snapario.Core;

/// <summary>
/// One picture of a place on screen while what is in it scrolls, with what is needed to tell how
/// far it moved: the brightness of each short piece of each row.
/// </summary>
public sealed class ScrollFrame
{
    /// <summary>Pixels in one piece of a row.</summary>
    public const int Block = 16;

    public int Width { get; }
    public int Height { get; }
    /// <summary>
    /// Each pixel as <see cref="PixelImage"/> has it (red, green, blue, alpha in memory), row after row
    /// from the top. Empty in a <see cref="Trace"/>.
    /// </summary>
    internal readonly uint[] Pixels;
    /// <summary>Pieces in a row.</summary>
    internal readonly int Blocks;
    /// <summary>The brightness of each piece, <see cref="Blocks"/> to a row. White is 8160.</summary>
    internal readonly ushort[] Tones;

    ScrollFrame(int width, int height, bool hasPixels = true)
    {
        Width = width;
        Height = height;
        Blocks = (width + Block - 1) / Block;
        Pixels = hasPixels ? GC.AllocateUninitializedArray<uint>(width * height) : [];
        Tones = GC.AllocateUninitializedArray<ushort>(Blocks * height);
    }

    /// <summary>A copy without its pixels, light enough to keep many of, to find a place again by.</summary>
    public ScrollFrame Trace
    {
        get
        {
            var copy = new ScrollFrame(Width, Height, hasPixels: false);
            Tones.CopyTo(copy.Tones, 0);
            return copy;
        }
    }

    public ScrollFrame(PixelImage image) : this(image.Width, image.Height)
    {
        MemoryMarshal.Cast<byte, uint>(image.Pixels).CopyTo(Pixels);
        Measure();
    }

    /// <summary>
    /// A frame as the screen hands it over: blue, green, red and alpha, <paramref name="stride"/> bytes to a row.
    /// </summary>
    public static unsafe ScrollFrame FromBgra(IntPtr data, int stride, int width, int height)
    {
        var frame = new ScrollFrame(width, height);
        var order = Vector128.Create((byte)2, 1, 0, 3, 6, 5, 4, 7, 10, 9, 8, 11, 14, 13, 12, 15);
        fixed (uint* pixels = frame.Pixels)
        {
            for (var y = 0; y < height; y++)
            {
                var source = (uint*)((byte*)data + (long)y * stride);
                var target = pixels + (long)y * width;
                var x = 0;
                for (; x + 4 <= width; x += 4)
                    Vector128.Shuffle(Vector128.Load((byte*)(source + x)), order).Store((byte*)(target + x));
                for (; x < width; x++)
                {
                    var p = source[x];
                    target[x] = (p & 0xFF00FF00) | (p >> 16 & 0xFF) | (p & 0xFF) << 16;
                }
            }
        }
        frame.Measure();
        return frame;
    }

    /// <summary>True when both show the same, pixel for pixel.</summary>
    public bool Same(ScrollFrame other) =>
        Width == other.Width && Height == other.Height && Pixels.AsSpan().SequenceEqual(other.Pixels);

    /// <summary>Every second pixel is enough to know a piece by, and takes half the time.</summary>
    void Measure()
    {
        for (var y = 0; y < Height; y++)
        {
            var row = Pixels.AsSpan(y * Width, Width);
            var into = Tones.AsSpan(y * Blocks, Blocks);
            for (var k = 0; k < Blocks; k++)
            {
                int start = k * Block, end = Math.Min(start + Block, Width);
                uint sum = 0;
                for (var x = start; x < end; x += 2)
                {
                    var pixel = row[x];
                    sum += (pixel & 0xFF) + ((pixel >> 7) & 0x1FE) + ((pixel >> 16) & 0xFF);
                }
                var count = (uint)((end - start + 1) / 2);
                into[k] = (ushort)(count == 8 ? sum : sum * 8 / count);
            }
        }
    }

    /// <summary>A piece that differs by more than this is a different one.</summary>
    internal const int Differs = 160;
    /// <summary>Pieces looked for in the other frame. More would not make it surer.</summary>
    const int Probes = 700;

    /// <summary>
    /// How far the content moved since <paramref name="earlier"/>. Only what changed is looked for, so bars
    /// and side panels that stay put have no say. Content that repeats fits in several places, and
    /// then the one nearest to <paramref name="expected"/> is taken. With nothing to expect, for a place
    /// that may be anywhere, only a sure and single fit counts.
    /// Up to <paramref name="restless"/> of it may change by itself while it stands still. After
    /// <paramref name="isLost"/>, a few words that fit may be others that look the same.
    /// </summary>
    public ScrollStep Step(ScrollFrame earlier, int? expected, double restless = 0.12, bool isLost = false)
    {
        var step = Step(earlier, expected, restless, isLost, isLoose: false);
        return step != ScrollStep.Lost || expected == null || isLost ? step : Step(earlier, expected, restless, isLost, isLoose: true);
    }

    /// <summary>
    /// With <paramref name="isLoose"/>, a piece may be a row off. While a page goes fast, browsers put each
    /// photo on the row nearest to it, so some go a row further than others.
    /// </summary>
    ScrollStep Step(ScrollFrame earlier, int? expected, double restless, bool isLost, bool isLoose)
    {
        if (Width != earlier.Width || Height != earlier.Height || Height <= 64) return ScrollStep.Lost;
        ushort[] old = earlier.Tones, now = Tones;
        int blocks = Blocks, height = Height;
        // Only a piece that differs from the one above it says where it is.
        int changed = 0, first = height, last = 0;
        var found = new List<(int Y, int K)>();
        for (var y = 1; y < height; y++)
        {
            var row = y * blocks;
            for (var k = 0; k < blocks; k++)
            {
                if (Math.Abs(now[row + k] - old[row + k]) <= Differs) continue;
                changed++;
                first = Math.Min(first, y);
                last = y;
                if (Math.Abs(now[row + k] - now[row + k - blocks]) > Differs) found.Add((y, k));
            }
        }
        var share = (double)changed / (height * blocks);
        var unexplained = share > restless ? ScrollStep.Lost : ScrollStep.Still;
        if (found.Count < 24) return unexplained;
        var probes = Spread(found).ConvertAll(p => (p.Y, p.K, Tone: (int)now[p.Y * blocks + p.K], Above: (int)now[(p.Y - 1) * blocks + p.K]));
        var spots = CollectionsMarshal.AsSpan(probes);

        var furthest = height - 48;
        var values = new int[furthest * 2 + 1];
        var matches = new int[furthest * 2 + 1];
        Array.Fill(values, int.MinValue);
        var best = int.MinValue;
        for (var shift = -furthest; shift <= furthest; shift++)
        {
            if (shift == 0) continue;
            int matched = 0, missed = 0, bands = 0, band = -1, exact = 0;
            foreach (ref readonly var probe in spots)
            {
                var from = probe.Y + shift;
                // What came out from under a bar cannot be found, and is no argument against.
                if (from <= first || from > last) continue;
                var at = from * blocks + probe.K;
                // The step to the row above has to be there too: a plain page has the right
                // tone almost everywhere.
                var isExact = Math.Abs(probe.Tone - old[at]) < Differs / 2 && Math.Abs(probe.Above - old[at - blocks]) < Differs / 2;
                if (isExact) exact++;
                if (isExact || isLoose && (Fits(earlier, probe.Y, probe.K, shift - 1) || Fits(earlier, probe.Y, probe.K, shift + 1)))
                {
                    matched++;
                    if (probe.Y / Block != band) (bands, band) = (bands + 1, probe.Y / Block);
                }
                else missed++;
            }
            matches[shift + furthest] = exact;
            // The further it went, the less there is to go by, and one table looks much like the next.
            var least = Math.Max(expected == null ? 0.9 : 0, 0.55 + 0.45 * Math.Abs(shift) / height);
            // A handful that fits far away is chance: half of what would still be in sight has to, or
            // nearly all there is, in enough places, for what just came in may have the most in it.
            var inSight = Math.Max(0, 1 - (double)Math.Abs(shift) / (last - first + 1));
            var isSpread = expected != null && !isLost && matched > missed * 9 && bands >= Math.Max(4, (int)(inSight * (height / Block / 8)));
            var fewest = Math.Max(expected == null ? 150 : 16, Math.Max(probes.Count / 12, isSpread ? 0 : (int)(inSight * probes.Count / 2)));
            if (matched < fewest || matched < (matched + missed) * least) continue;
            // A miss weighs more than a match: a long move has fewer rows left to match, and lines
            // that are nearly alike miss only here and there.
            var value = matched * 2 - missed * 3;
            values[shift + furthest] = value;
            best = Math.Max(best, value);
        }
        var places = probes.ConvertAll(p => (p.Y, p.K));
        if (best == int.MinValue)
        {
            if (expected == null || isLoose || unexplained != ScrollStep.Lost) return unexplained;
            var likely = Enumerable.Range(0, matches.Length).OrderByDescending(i => matches[i]).Take(6).Select(i => i - furthest);
            return PastWhatStuck(earlier, places, first, last, likely, matches) is int parted ? ScrollStep.Moved(parted) : unexplained;
        }

        if (isLoose)
        {
            // Most of it is on the right row.
            var likeliest = Enumerable.Range(0, values.Length)
                .Where(i => values[i] != int.MinValue && best - values[i] <= Math.Abs((double)best) * 0.03).MaxBy(i => matches[i]) - furthest;
            var went = places.Where(p => Fits(earlier, p.Y, p.K, likeliest - 1) || Fits(earlier, p.Y, p.K, likeliest) || Fits(earlier, p.Y, p.K, likeliest + 1));
            return IsWithin(earlier, went.ToList()) ? ScrollStep.Lost : ScrollStep.Moved(likeliest);
        }

        int close = 0;
        int? near = null;
        for (var i = 0; i < values.Length; i++)
        {
            if (values[i] == int.MinValue || best - values[i] > Math.Abs((double)best) * 0.03) continue;
            var shift = i - furthest;
            close++;
            if (expected is not int want) { near = shift; continue; }
            if (near is not int held || (Math.Abs(shift - want), Math.Abs(shift)).CompareTo((Math.Abs(held - want), Math.Abs(held))) < 0)
                near = shift;
        }
        if (expected == null) return close == 1 && near is int only ? ScrollStep.Moved(only) : ScrollStep.Lost;
        if (near is not int moved) return unexplained;
        if (IsWithin(earlier, places.Where(p => Fits(earlier, p.Y, p.K, moved)).ToList())) return unexplained;
        return ScrollStep.Moved(PastWhatStuck(earlier, places, first, last, [moved], matches) ?? moved);
    }

    /// <summary>
    /// How far the page went in a frame in which a header or a list at its side came to stick, or to
    /// go along again. Those went one of the <paramref name="near"/> ways, less far than the page, and
    /// the two together explain nearly all there is.
    /// </summary>
    int? PastWhatStuck(ScrollFrame earlier, List<(int Y, int K)> probes, int first, int last, IEnumerable<int> near, int[] matches)
    {
        var furthest = matches.Length / 2;
        foreach (var stuck in near)
        {
            if (stuck == 0) continue;
            var rest = probes.Where(p => !Fits(earlier, p.Y, p.K, stuck)).ToList();
            // What sticks has a good part of it. The page may have only a few lines.
            var least = Math.Max(20, probes.Count / 14);
            if (rest.Count < least || rest.Count * 6 >= probes.Count * 5) continue;
            int most = 0, way = 0;
            for (var further = Math.Abs(stuck) + 3; further < furthest; further++)
            {
                var shift = stuck > 0 ? further : -further;
                if (matches[shift + furthest] < least) continue;
                int seen = 0, matched = 0;
                foreach (var (y, k) in rest)
                {
                    if (y + shift <= first || y + shift > last) continue;
                    seen++;
                    if (Fits(earlier, y, k, shift)) matched++;
                }
                // A line may have come out from under the header.
                if (matched * 4 >= seen * 3 && matched >= least && matched > most) (most, way) = (matched, shift);
            }
            if (most > 0) return way;
        }
        return null;
    }

    /// <summary>
    /// Some of these pieces, as evenly down the frame as they can be: a photo has so many that the
    /// words beside it would have no say.
    /// </summary>
    static List<(int Y, int K)> Spread(List<(int Y, int K)> found)
    {
        if (found.Count <= Probes) return found;
        var bands = new List<(int Start, int Count)>();
        var start = 0;
        for (var i = 1; i <= found.Count; i++)
        {
            if (i < found.Count && found[i].Y / Block == found[start].Y / Block) continue;
            bands.Add((start, i - start));
            start = i;
        }
        // What a band with little in it does not use goes to the others.
        int room = Probes, most = 0, left = bands.Count;
        foreach (var count in bands.Select(b => b.Count).Order())
        {
            most = Math.Max(1, room / left--);
            if (count > most) break;
            room -= count;
        }
        // Not in step with rows of the same height, or every line would be known by the same words.
        var taken = new List<(int Y, int K)>(Probes + bands.Count);
        var next = 0.0;
        foreach (var band in bands)
        {
            var every = Math.Max(1, band.Count / (most - 0.38));
            for (; next < band.Count; next += every) taken.Add(found[band.Start + (int)next]);
            next -= band.Count;
        }
        return taken;
    }

    /// <summary>
    /// Whether a piece was <paramref name="shift"/> rows further down in the other frame, with the step
    /// to the row above.
    /// </summary>
    internal bool Fits(ScrollFrame earlier, int y, int k, int shift)
    {
        if (y <= 0 || y + shift <= 0 || y + shift >= Height) return false;
        int at = (y + shift) * Blocks + k, here = y * Blocks + k;
        return Math.Abs(Tones[here] - earlier.Tones[at]) < Differs / 2
            && Math.Abs(Tones[here - Blocks] - earlier.Tones[at - Blocks]) < Differs / 2;
    }

    /// <summary>
    /// Whether what moved is only something on the page, such as a line of news that changes by
    /// itself: a low thing, with the page above or below it standing still.
    /// </summary>
    bool IsWithin(ScrollFrame earlier, List<(int Y, int K)> moved)
    {
        if (moved.Count == 0) return false;
        int top = moved[0].Y, bottom = moved[^1].Y, left = moved.Min(p => p.K), right = moved.Max(p => p.K);
        if ((bottom - top) * 3 >= Height) return false;
        bool Stands(int y)
        {
            if (y < 1 || y >= top && y <= bottom) return false;
            for (var k = left; k <= right; k++)
                if (Math.Abs(Tones[y * Blocks + k] - Tones[(y - 1) * Blocks + k]) > Differs && Fits(earlier, y, k, 0)) return true;
            return false;
        }
        // More of it than a bar at the top or the bottom.
        int bands = Height / Block, still = 0;
        for (var band = 0; band < bands; band++)
            if (Enumerable.Range(band * Block, Block).Any(Stands)) still++;
        return still * 4 > bands;
    }
}

/// <summary>How one frame follows from another.</summary>
public readonly record struct ScrollStep(ScrollStep.Kinds Kind, int Shift = 0)
{
    public enum Kinds
    {
        /// <summary>Nothing scrolled, though something may have changed.</summary>
        Still,
        /// <summary>What is in it moved up by <see cref="Shift"/> pixels, or down when below zero.</summary>
        Moved,
        /// <summary>It changed in a way that no scrolling explains, or went further than the frame is high.</summary>
        Lost,
    }

    public static ScrollStep Still => new(Kinds.Still);
    public static ScrollStep Lost => new(Kinds.Lost);
    public static ScrollStep Moved(int shift) => new(Kinds.Moved, shift);
}
