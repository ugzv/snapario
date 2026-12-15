namespace Snapario.Core;

/// <summary>A part of a picture, in whole points.</summary>
internal readonly record struct Region(IntRange X, IntRange Y)
{
    public Rect Rect => new(X.Lower, Y.Lower, X.Count, Y.Count);
}

/// <summary>Counts the marked points in any part of a picture at once.</summary>
internal sealed class MarkCounts
{
    /// <summary>How many are marked above and left of each point.</summary>
    readonly int[] sums;
    readonly int stride;

    public MarkCounts(bool[] marks, int width, int height)
    {
        stride = width + 1;
        sums = new int[stride * (height + 1)];
        for (var y = 0; y < height; y++)
        {
            var run = 0;
            for (var x = 0; x < width; x++)
            {
                if (marks[y * width + x]) run += 1;
                sums[(y + 1) * stride + x + 1] = sums[y * stride + x + 1] + run;
            }
        }
    }

    public int Count(IntRange x, IntRange y) =>
        sums[y.Upper * stride + x.Upper] - sums[y.Lower * stride + x.Upper]
            - sums[y.Upper * stride + x.Lower] + sums[y.Lower * stride + x.Lower];
}
