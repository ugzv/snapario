using System.Runtime.InteropServices;

namespace Snapario.Core;

// Small pieces the selection code leans on, where Swift had SIMD vectors, ranges and CGRect helpers.

/// <summary>One pixel as the Mac code reads it: red, green, blue and alpha (x, y, z and w).</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct Pixel(byte R, byte G, byte B, byte A)
{
    public static readonly Pixel Zero = default;

    /// <summary>The pixels of a picture, row after row from the top, as a copy to read or change.</summary>
    public static Pixel[] Unpack(PixelImage image) => MemoryMarshal.Cast<byte, Pixel>(image.Pixels).ToArray();

    /// <summary>The picture of these pixels.</summary>
    public static PixelImage Pack(Pixel[] pixels, int width, int height) =>
        new(width, height, MemoryMarshal.AsBytes(pixels.AsSpan()).ToArray());

    /// <summary>Swift's <c>SIMD4&lt;Float&gt;</c> rounded to nearest, halves away from zero, and back to bytes.</summary>
    public static Pixel Rounded(float r, float g, float b, float a) => new(
        Channel(r), Channel(g), Channel(b), Channel(a));

    /// <summary>This share of the pixel, see-through for the rest.</summary>
    public Pixel Times(float share) => Rounded(R * share, G * share, B * share, A * share);

    /// <summary>Its colour without alpha, to reckon with (Swift's <c>SIMD3&lt;Float&gt;</c>).</summary>
    public System.Numerics.Vector3 Color => new(R, G, B);

    static byte Channel(float value) => (byte)MathF.Round(value, MidpointRounding.AwayFromZero);
}

/// <summary>A colour without alpha, as three whole numbers (Swift's <c>SIMD3&lt;Int&gt;</c>).</summary>
internal readonly record struct Rgb(int R, int G, int B)
{
    public static readonly Rgb Zero = new(0, 0, 0);

    public int Min => Math.Min(R, Math.Min(G, B));
    public int Max => Math.Max(R, Math.Max(G, B));

    /// <summary>The largest difference in any channel.</summary>
    public static int Apart(Rgb a, Rgb b) => Math.Max(Math.Abs(a.R - b.R), Math.Max(Math.Abs(a.G - b.G), Math.Abs(a.B - b.B)));

    public static Rgb operator -(Rgb a, Rgb b) => new(a.R - b.R, a.G - b.G, a.B - b.B);
}

/// <summary>Swift's <c>Range&lt;Int&gt;</c>: from <see cref="Lower"/> up to but not including <see cref="Upper"/>.</summary>
internal readonly record struct IntRange(int Lower, int Upper)
{
    public int Count => Upper - Lower;
    public bool IsEmpty => Upper <= Lower;
    public bool Contains(int value) => value >= Lower && value < Upper;

    /// <summary>True when the other range fits inside. An empty one always does.</summary>
    public bool Contains(IntRange other) => other.IsEmpty || (Lower <= other.Lower && other.Upper <= Upper);

    /// <summary>Swift's <c>clamped(to:)</c>: kept inside the limits, and an empty range at the near limit when none of it is.</summary>
    public IntRange Clamped(IntRange limits)
    {
        var lower = limits.Lower > Lower ? limits.Lower : limits.Upper < Lower ? limits.Upper : Lower;
        var upper = limits.Upper < Upper ? limits.Upper : limits.Lower > Upper ? limits.Lower : Upper;
        return new(lower, upper);
    }

    public IEnumerable<int> Values()
    {
        for (var i = Lower; i < Upper; i++) yield return i;
    }

    public override string ToString() => $"{Lower}..<{Upper}";
}

internal static class SelectionExtensions
{
    /// <summary>The same box under CoreGraphics' scale transform.</summary>
    public static Rect Scaled(this Rect rect, double sx, double sy) =>
        rect.IsNull ? rect : new(rect.MinX * sx, rect.MinY * sy, rect.Width * sx, rect.Height * sy);

    /// <summary>CGRect.infinite, which holds every box.</summary>
    public static readonly Rect Infinite = new(-double.MaxValue / 2, -double.MaxValue / 2, double.MaxValue, double.MaxValue);

    /// <summary>The middle value of a sorted copy, which is what <c>sorted()[count / 2]</c> picks.</summary>
    public static T MiddleOfSorted<T>(this IEnumerable<T> items) where T : IComparable<T>
    {
        var sorted = items.ToList();
        sorted.Sort();
        return sorted[sorted.Count / 2];
    }

    /// <summary>Swift's <c>max(by:)</c>: the first of equal greatest items, or null when there are none.</summary>
    public static T? FirstMax<T>(this IEnumerable<T> items, Func<T, T, bool> isLess) where T : struct
    {
        T? best = null;
        foreach (var item in items)
        {
            if (best is null || isLess(best.Value, item)) best = item;
        }
        return best;
    }

    /// <summary>Swift's <c>min(by:)</c> for classes and structs alike: the first of equal least items.</summary>
    public static (bool Found, T Item) FirstMin<T>(this IEnumerable<T> items, Func<T, T, bool> isLess)
    {
        var found = false;
        T best = default!;
        foreach (var item in items)
        {
            if (!found || isLess(item, best)) { best = item; found = true; }
        }
        return (found, best);
    }

    /// <summary>The characters a person counts, which are grapheme clusters, not UTF-16 units.</summary>
    public static List<string> Characters(string text)
    {
        var all = new List<string>();
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) all.Add((string)elements.Current);
        return all;
    }
}
