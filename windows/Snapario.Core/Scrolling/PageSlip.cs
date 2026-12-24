namespace Snapario.Core;

/// <summary>
/// A page that made room, as when an ad opens: what lies below some row went further than what lies
/// above it, or not as far. <paramref name="Above"/> and <paramref name="Below"/> are how far each part
/// moved up, as in <see cref="ScrollStep.Moved"/>. <paramref name="LastAbove"/> is the last row of the new
/// frame that went with the upper part and <paramref name="FirstBelow"/> the first that went with the lower.
/// The pieces across that slipped are given too, for one column of a page can do so by itself.
/// </summary>
readonly record struct PageSlip(int Above, int Below, int LastAbove, int FirstBelow, int FromBlock, int ToBlock)
{
    /// <summary>How much room was made.</summary>
    public int Room => Above - Below;

    /// <summary>
    /// Looks for such a row between the bars, which leave the rows from <paramref name="open"/> to
    /// <paramref name="close"/> free, once most of the frame is known to have moved by <paramref name="step"/>.
    /// </summary>
    public static PageSlip? Find(ScrollFrame frame, ScrollFrame earlier, int step, int open, int close)
    {
        const int differs = ScrollFrame.Differs;
        ushort[] tones = frame.Tones, before = earlier.Tones;
        int blocks = frame.Blocks, height = frame.Height, least = 0;
        List<(int Y, int K)> along = [], stood = [], others = [];

        // Sorts the pieces by how they went, and says whether enough went by themselves. A quick look
        // takes a third of them.
        bool Sort(bool quick)
        {
            along.Clear();
            stood.Clear();
            others.Clear();
            for (var y = Math.Max(1, open); y < close; y++)
            {
                if (y + step <= 0 || y + step >= height) continue;
                var row = y * blocks;
                for (var k = quick ? y % 3 : 0; k < blocks; k += quick ? 3 : 1)
                {
                    if (Math.Abs(tones[row + k] - tones[row + k - blocks]) <= differs) continue;
                    if (frame.Fits(earlier, y, k, step)) along.Add((y, k));
                    else if (step != 0 && frame.Fits(earlier, y, k, 0)) stood.Add((y, k));
                    else others.Add((y, k));
                }
            }
            var all = along.Count + stood.Count + others.Count;
            least = quick ? Math.Max(6, all / 10) : Math.Max(40, all / 7);
            return Math.Max(others.Count, stood.Count) >= least;
        }
        // Nearly every frame ends here.
        if (!Sort(quick: true) || !Sort(quick: false)) return null;

        var shift = 0;
        var slipped = stood;
        if (others.Count >= least)
        {
            // Where most of the rest went.
            var every = Math.Max(1, others.Count / 500);
            var probes = others.Where((_, i) => i % every == 0).ToArray();
            var most = 0;
            for (var further = 1; further <= height / 3; further++)
            {
                foreach (var other in (ReadOnlySpan<int>)[step + further, step - further])
                {
                    if (other == 0) continue;
                    var count = 0;
                    foreach (var (y, k) in probes) if (frame.Fits(earlier, y, k, other)) count++;
                    if (count > most) (most, shift) = (count, other);
                }
            }
            if (most * 5 <= probes.Length * 3) return null;
            slipped = others.Where(p => frame.Fits(earlier, p.Y, p.K, shift)).ToList();
        }

        var columns = slipped.Select(p => p.K).Order().ToArray();
        var spare = columns.Length / 50;
        int from = columns[spare], to = columns[columns.Length - 1 - spare] + 1;
        bool Across(int k) => k >= from && k < to;
        var kept = along.Where(p => !frame.Fits(earlier, p.Y, p.K, shift)).ToList();
        // The row that parts them best, whichever is the lower.
        var kinds = new (int Mine, int Other)[height + 1];
        int mine = 0, rest = 0;
        foreach (var (y, k) in slipped) if (Across(k)) { kinds[y].Mine++; mine++; }
        foreach (var (y, k) in kept) if (Across(k)) { kinds[y].Other++; rest++; }
        if (mine < 30 || rest < 30) return null;
        int best = 0, parts = 0, mineAbove = 0, otherAbove = 0;
        var isLower = true;
        for (var y = 0; y <= height; y++)
        {
            int lower = otherAbove + mine - mineAbove, upper = mineAbove + rest - otherAbove;
            if (lower > best) (best, parts, isLower) = (lower, y, true);
            if (upper > best) (best, parts, isLower) = (upper, y, false);
            (mineAbove, otherAbove) = (mineAbove + kinds[y].Mine, otherAbove + kinds[y].Other);
        }
        if (best * 20 <= (mine + rest) * 19) return null;
        var isAll = kept.Count(p => !Across(p.K) && p.Y >= parts == isLower) * 20 < mine;
        // Only a lower part can slip by itself in one column. One that stands still is a panel.
        if (!isAll && !(isLower && shift != 0)) return null;
        var (above, below) = isLower ? (step, shift) : (shift, step);
        // A bar or a menu that sticks stands still as well, mostly as the page goes up under it.
        if (below == 0 && step != 0 || above == 0 && parts - open <= height / (below < 0 ? 5 : 2)) return null;
        int lastAbove = -1, firstBelow = -1;
        foreach (var (y, k) in isLower ? kept : slipped) if (y < parts && Across(k)) lastAbove = y;
        foreach (var (y, k) in isLower ? slipped : kept) if (y >= parts && Across(k)) { firstBelow = y; break; }
        if (lastAbove < 0 || firstBelow < 0) return null;
        return new PageSlip(above, below, lastAbove, firstBelow, isAll ? 0 : from, isAll ? blocks : to);
    }
}
