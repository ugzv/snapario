namespace Snapario.Core;

/// <summary>
/// The strip at the right edge where a scroll bar that is always there has its own room, with the
/// page ending beside it. The thumb goes up and down in it by itself, so no frame shows all of the
/// strip bare. In a long picture it is, from top to bottom.
/// </summary>
sealed class ScrollGutter
{
    /// <summary>How wide a window's own edge may be, which runs along its title bar too.</summary>
    const int Edge = 2;

    /// <summary>The first of the columns looked at. They go on to the right edge.</summary>
    public int Start { get; }
    /// <summary>Rows at the top and at the bottom where the strip may be round, with its surroundings to see.</summary>
    readonly int ends;
    /// <summary>The bare color of each, null once the page was seen there.</summary>
    readonly uint?[] bare;
    /// <summary>Rows of the screen seen bare at some time. A toolbar above the page never is.</summary>
    readonly bool[] wasBare;
    /// <summary>Where the thumb is in each column.</summary>
    readonly (int Lo, int Hi)?[] thumbs;
    /// <summary>
    /// How often what is in each column went just as far as the page. A thumb may once, when it jumps
    /// up because the page got longer.
    /// </summary>
    readonly int[] along;
    /// <summary>
    /// What each column had in it at first besides its color, as long as all of that stays put. A
    /// toolbar does.
    /// </summary>
    readonly List<(int Lo, int Hi)>[] stuck;
    readonly ScrollFrame first;

    public ScrollGutter(ScrollFrame first, int scale)
    {
        this.first = first;
        Start = Math.Max(0, first.Width - 20 * scale);
        var count = first.Width - Start;
        ends = Math.Min(12 * scale, first.Height / 4);
        along = new int[count];
        bare = new uint?[count];
        wasBare = new bool[first.Height];
        thumbs = new (int, int)?[count];
        stuck = new List<(int, int)>[count];
        for (var i = 0; i < count; i++)
        {
            var x = Start + i;
            var most = Enumerable.Range(0, (first.Height + 2) / 3).GroupBy(y => first.Pixels[y * 3 * first.Width + x]).MaxBy(g => g.Count())!;
            if (most.Count() * 3 * 5 > first.Height * 2) bare[i] = most.Key;
            var runs = stuck[i] = [];
            if (bare[i] is not uint color) continue;
            for (var y = ends; y < first.Height - ends; y++)
            {
                if (Same(first.Pixels[y * first.Width + x], color)) continue;
                if (runs.Count > 0 && runs[^1].Hi == y) runs[^1] = (runs[^1].Lo, y + 1);
                else runs.Add((y, y + 1));
            }
        }
        Take(first, 0);
    }

    static bool Same(uint a, uint b)
    {
        if (a == b) return true;
        for (var bits = 0; bits < 24; bits += 8)
            if (Math.Abs((int)(a >> bits & 255) - (int)(b >> bits & 255)) > 2) return false;
        return true;
    }

    /// <summary>Looks at the next frame, in which the page moved up by <paramref name="shift"/>.</summary>
    public void Take(ScrollFrame frame, int shift)
    {
        int width = frame.Width, height = frame.Height;
        var seen = new int[height];
        for (var i = 0; i < bare.Length; i++)
        {
            if (bare[i] is not uint color) continue;
            var x = Start + i;
            stuck[i].RemoveAll(run =>
            {
                for (var y = run.Lo; y < run.Hi; y++)
                    if (!Same(frame.Pixels[y * width + x], first.Pixels[y * width + x])) return true;
                return false;
            });
            int next = 0, from = height, to = 0, clear = 0;
            for (var y = ends; y < height - ends; y++)
            {
                while (next < stuck[i].Count && stuck[i][next].Hi <= y) next++;
                if (Same(frame.Pixels[y * width + x], color))
                {
                    clear++;
                    if (++seen[y] > Edge) wasBare[y] = true;
                }
                else if (next == stuck[i].Count || y < stuck[i][next].Lo) (from, to) = (Math.Min(from, y), y + 1);
            }
            // Only one thing may be in it, and not one that goes along with the page.
            var isPage = clear * 10 < height;
            for (var y = from; y < to && !isPage; y++) isPage = Same(frame.Pixels[y * width + x], color);
            if (to > 0 && Math.Abs(shift) > 2 && thumbs[i] is { } before
                && (from > ends && Math.Abs(from + shift - before.Lo) <= 2 || to < height - ends && Math.Abs(to + shift - before.Hi) <= 2))
                isPage |= ++along[i] > 1;
            thumbs[i] = to > 0 ? (from, to) : null;
            if (isPage) bare[i] = null;
        }
    }

    /// <summary>The bare color of a column at a row of the screen, null to leave it as it is.</summary>
    public uint? Color(int x, int? row) => row is int at && !wasBare[Math.Clamp(at, ends, wasBare.Length - ends - 1)] ? null : bare[x - Start];
}
