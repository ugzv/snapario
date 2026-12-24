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
    /// Up to <paramref name="restless"/> of it may change by itself while it stands still.
    /// </summary>
    public ScrollStep Step(ScrollFrame earlier, int? expected, double restless = 0.12)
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
        // Spread over the frame, and not in step with rows of the same height.
        var every = Math.Max(1, (double)found.Count / Probes);
        var probes = new List<(int Y, int K, int Tone, int Above)>(Probes + 1);
        for (var at = 0.0; at < found.Count; at += every)
        {
            var (y, k) = found[(int)at];
            probes.Add((y, k, now[y * blocks + k], now[(y - 1) * blocks + k]));
        }
        var spots = CollectionsMarshal.AsSpan(probes);

        var furthest = height - 48;
        var values = new int[furthest * 2 + 1];
        Array.Fill(values, int.MinValue);
        var best = int.MinValue;
        for (var shift = -furthest; shift <= furthest; shift++)
        {
            if (shift == 0) continue;
            int matched = 0, missed = 0;
            foreach (ref readonly var probe in spots)
            {
                var from = probe.Y + shift;
                // What came out from under a bar cannot be found, and is no argument against.
                if (from <= first || from > last) continue;
                var at = from * blocks + probe.K;
                // The step to the row above has to be there too: a plain page has the right
                // tone almost everywhere.
                if (Math.Abs(probe.Tone - old[at]) < Differs / 2 && Math.Abs(probe.Above - old[at - blocks]) < Differs / 2) matched++;
                else missed++;
            }
            // The further it went, the less there is to go by, and one table looks much like the next.
            var least = Math.Max(expected == null ? 0.9 : 0, 0.55 + 0.45 * Math.Abs(shift) / height);
            // A handful that fits far away is chance: half of what would still be in sight has to.
            var inSight = probes.Count * Math.Max(0, 1 - (double)Math.Abs(shift) / (last - first + 1));
            var fewest = Math.Max(expected == null ? 150 : 16, Math.Max(probes.Count / 12, (int)(inSight / 2)));
            if (matched < fewest || matched < (matched + missed) * least) continue;
            // A miss weighs more than a match: a long move has fewer rows left to match, and lines
            // that are nearly alike miss only here and there.
            var value = matched * 2 - missed * 3;
            values[shift + furthest] = value;
            best = Math.Max(best, value);
        }
        if (best == int.MinValue) return unexplained;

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
        return near is int moved ? ScrollStep.Moved(moved) : unexplained;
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
