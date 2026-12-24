using System.Runtime.InteropServices;

namespace Snapario.Core;

/// <summary>
/// One long picture put together from frames of a place on screen while it is scrolled, as if the
/// window had been tall enough all along: a bar that stays put is there once, at the end it
/// belongs to, and a side panel goes on down in its own colour.
///
/// Every piece of the page is seen many times on its way across the screen, and the best of them is
/// kept. Things that float over the page are found by not going along with it, and what lies under
/// them is taken from when they were not there. Of the rest, the one furthest from the top and the
/// bottom is best, where see-through bars lie over it, and in the middle the newest.
///
/// Not thread safe: one thread adds frames and asks for pictures.
/// </summary>
public sealed class LongPicture
{
    public enum Progress
    {
        /// <summary>Nothing new.</summary>
        Still,
        /// <summary>It followed the page, which may have made the picture longer.</summary>
        Followed,
        /// <summary>It has lost its place, and waits until something it knows is back in sight.</summary>
        Lost,
        /// <summary>It is as long as a picture may get.</summary>
        Full,
    }

    /// <summary>How far in a piece was seen. In the middle, all are as good.</summary>
    const ushort Middle = ushort.MaxValue;

    /// <summary>Rows of the page, kept in slices so the picture can grow either way.</summary>
    sealed class Slice(int width, int blocks)
    {
        public const int Rows = 256;
        public readonly uint[] Pixels = new uint[width * Rows];
        /// <summary>How well each piece was seen: how clear it was, then how far in. Zero for not at all.</summary>
        public readonly uint[] Marks = new uint[blocks * Rows];
    }

    /// <summary>How clear the view of the page was at a place on screen.</summary>
    static class View
    {
        /// <summary>Something that keeps its place on screen lay over it.</summary>
        public const uint Covered = 0;
        /// <summary>Something moved by itself there, on the page or over it.</summary>
        public const uint Restless = 1;
        public const uint Clear = 2;
    }

    /// <summary>A half-open run of rows or pieces, as Swift's ranges are.</summary>
    readonly record struct Span(int Lo, int Hi)
    {
        public int Count => Hi - Lo;
        public bool IsEmpty => Hi <= Lo;
        public bool Contains(int value) => value >= Lo && value < Hi;
        public bool Overlaps(Span other) => !IsEmpty && !other.IsEmpty && Lo < other.Hi && other.Lo < Hi;
        public Span Clamped(Span to) => new(Math.Min(Math.Max(Lo, to.Lo), to.Hi), Math.Max(Math.Min(Hi, to.Hi), to.Lo));
        public static Span Both(Span a, Span b) => new(Math.Min(a.Lo, b.Lo), Math.Max(a.Hi, b.Hi));
    }

    /// <summary>
    /// What plays or changes on the page, by its rows of the page and its pieces across. It is taken
    /// whole from one frame, or it would be half before and half after.
    /// </summary>
    sealed class Player
    {
        public Span Rows, Blocks;
        /// <summary>It was taken whole, and nothing has come over it since.</summary>
        public bool IsWhole;
        /// <summary>
        /// The move since which it has been in one place on the page. What comes in over the page, or
        /// has just come to stick, is not for long.
        /// </summary>
        public int Since;
        /// <summary>Where it went on after not all of it was in sight any more, which is left out.</summary>
        public (Span Rows, Span Blocks)? Beyond;

        public Span? Holds(int row)
        {
            if (!IsWhole) return null;
            if (Beyond is { } beyond && beyond.Rows.Contains(row)) return beyond.Blocks;
            return Rows.Contains(row) ? Blocks : null;
        }
    }

    public int Width { get; }
    /// <summary>The height of what is on screen.</summary>
    public int Height { get; }
    readonly int blocks;
    readonly int scale;
    /// <summary>The most rows the picture may have.</summary>
    readonly int limit;
    readonly Dictionary<int, Slice> slices = [];

    /// <summary>The last frame whose place is known, and how far down the page it was.</summary>
    ScrollFrame latest;
    int offset, speed;
    /// <summary>Frames all along the page, half a frame apart, to find the place again by.</summary>
    readonly List<(int Offset, ScrollFrame Frame)> traces = [];
    int tried;
    /// <summary>
    /// A page with little on it can be somewhere else entirely and yet look nearly the same, so
    /// once the place is lost, only the very same is taken for standing still, and a few
    /// words that fit are not enough.
    /// </summary>
    bool isLost;
    const double NearlyNothing = 0.02;
    int highest, lowest;
    /// <summary>
    /// How far down the page came to rest, which a page that bounces at its end does short of its
    /// furthest.
    /// </summary>
    int restedHighest, restedLowest;
    ScrollFrame restedTop, restedBottom;
    /// <summary>Cells that lit up under the pointer since the page last moved.</summary>
    readonly HashSet<int> glow = [];
    /// <summary>The frames at either end, for the bars there.</summary>
    ScrollFrame top, bottom;
    double movedAt;
    bool started;
    /// <summary>Whether it has been at rest long enough for a scroll bar that comes and goes to have gone.</summary>
    bool settled;

    /// <summary>
    /// How often a piece of each row went along with the page, and how often one did not though the
    /// page there asked for it. A bar does the second.
    /// </summary>
    readonly int[] rowMoves, rowStays;
    /// <summary>
    /// Which pieces of a row have ever stayed over the page, as part of something wide, and the
    /// widest gap between those. A bar hides the page all the way across. Between two panels it goes by.
    /// </summary>
    readonly bool[] stayed;
    readonly int[] rowGap;
    /// <summary>How far the page went with each column going along, and how far with it staying, as a panel does.</summary>
    readonly int[] columnMoves, columnStays;
    /// <summary>How many times the page moved.</summary>
    int moves;
    /// <summary>Up to which move each cell of the screen is taken to be covered, or restless.</summary>
    readonly int[] coveredUntil, restlessUntil;
    /// <summary>
    /// How far in each cell is taken to be. Something that plays on the page is all as far in as
    /// its nearest end, so it is taken whole from one frame. Under something that covers it, the
    /// page is seen best near the edge, where only a shadow lies.
    /// </summary>
    ushort[] reach;
    readonly List<Player> players = [];
    /// <summary>The first frame, and the cells of it that were covered.</summary>
    readonly ScrollFrame first;
    HashSet<int> firstCovered = [];
    /// <summary>Down to where the page is still as it was in the first frame.</summary>
    int firstEnds = int.MaxValue;
    readonly ScrollGutter gutter;
    /// <summary>From here on across lies a scroll bar, which runs past everything and must not join it all together.</summary>
    int Edge => blocks - (16 * scale + ScrollFrame.Block - 1) / ScrollFrame.Block;
    /// <summary>Pieces are judged together in cells as high as they are wide.</summary>
    const int Cell = ScrollFrame.Block;
    readonly int cellRows;

    /// <summary>A frame of this size can be followed.</summary>
    public static bool Fits(int width, int height) => width >= 64 && height > 64;

    public LongPicture(ScrollFrame first, double scale, int limit = 30_000)
    {
        if (!Fits(first.Width, first.Height)) throw new ArgumentException("Too small to follow", nameof(first));
        (Width, Height, blocks) = (first.Width, first.Height, first.Blocks);
        this.scale = Math.Max(1, (int)scale.Rounded());
        this.limit = Math.Max(Height, Math.Min(limit, 80_000_000 / first.Width));
        (this.first, latest, top, bottom, restedTop, restedBottom) = (first, first, first, first, first, first);
        gutter = new ScrollGutter(first, this.scale);
        rowMoves = new int[Height];
        rowStays = new int[Height];
        stayed = new bool[Height * blocks];
        rowGap = new int[Height];
        Array.Fill(rowGap, blocks);
        columnMoves = new int[blocks];
        columnStays = new int[blocks];
        cellRows = (Height + Cell - 1) / Cell;
        coveredUntil = new int[cellRows * blocks];
        restlessUntil = new int[cellRows * blocks];
        Array.Fill(coveredUntil, -1);
        Array.Fill(restlessUntil, -1);
        reach = new ushort[cellRows * blocks];
        Array.Fill(reach, Middle);
    }

    /// <summary>The rows it has beyond what was on screen at first.</summary>
    public int Grown => lowest - highest;
    /// <summary>How far down it is from where it began.</summary>
    public int Place => offset;
    public int Rows => Height + Grown;
    /// <summary>It is at its top, having gone up from where it began.</summary>
    public bool GrowsUp => highest < 0 && offset == highest;

    // Following

    /// <summary>
    /// Takes in the next frame. <paramref name="pointer"/> is where the pointer was in it, in pixels
    /// from the top left: what lights up under a resting pointer is left out.
    /// </summary>
    public Progress Add(ScrollFrame frame, double time, Point? pointer = null)
    {
        if (frame.Width != Width || frame.Height != Height) return Progress.Lost;
        var step = isLost ? frame.Step(latest, speed, NearlyNothing, isLost: true) : frame.Step(latest, speed);
        var most = step.Kind == ScrollStep.Kinds.Moved ? step.Shift : 0;
        var open = OpenRows;
        if (!isLost && PageSlip.Find(frame, latest, most, open.Lo, open.Hi) is { } slip && (started || slip.Above == 0))
            return MakeRoom(slip, frame, time);
        isLost = false;
        switch (step.Kind)
        {
            case ScrollStep.Kinds.Lost:
                if (PlaceOf(frame) is not int place)
                {
                    isLost = true;
                    return Progress.Lost;
                }
                (latest, offset, speed, movedAt, settled) = (frame, place, 0, time, false);
                glow.Clear();
                return Progress.Followed;

            case ScrollStep.Kinds.Still:
                // Only what changed by itself: a picture that loaded, a scroll bar that faded.
                if (!started)
                {
                    (latest, top, bottom, restedTop, restedBottom) = (frame, frame, frame, frame, frame);
                    return Progress.Still;
                }
                if (pointer is Point at) glow.UnionWith(Lit(frame, at));
                if (time - movedAt >= 0.7) settled = true;
                latest = frame;
                if (offset == highest) top = frame;
                if (offset == lowest) bottom = frame;
                if (time - movedAt >= 0.15) Rest();
                return Progress.Still;

            default:
                var shift = step.Shift;
                var next = offset + shift;
                if (Math.Max(lowest, next) - Math.Min(highest, next) + Height > limit) return Progress.Full;
                Learn(latest, frame, shift);
                gutter.Take(frame, shift);
                if (!started)
                {
                    started = true;
                    Look(latest, frame, -shift);
                    firstCovered = Enumerable.Range(0, coveredUntil.Length).Where(i => coveredUntil[i] >= moves).ToHashSet();
                    // It cannot be told yet in which of the two frames something moved, and what comes
                    // up as the page starts to move is not in the first.
                    Keep(latest, isFirst: true);
                }
                (offset, speed, movedAt, settled) = (next, shift, time, false);
                glow.Clear();
                moves++;
                Look(frame, latest, shift);
                Keep(frame);
                latest = frame;
                if (offset < highest) (highest, top) = (offset, frame);
                if (offset >= lowest) (lowest, bottom) = (offset, frame);
                tried = 0;
                if (!traces.Any(t => Math.Abs(t.Offset - offset) < Height / 2)) traces.Add((offset, frame.Trace));
                return Progress.Followed;
        }
    }

    /// <summary>
    /// The page made room, or took it back. What is known of the part below goes along, so the words
    /// kept from before and those still to come are in the same place.
    /// </summary>
    Progress MakeRoom(PageSlip slip, ScrollFrame frame, double time)
    {
        int next = offset + slip.Above, room = slip.Room, from = offset + slip.Below + slip.FirstBelow, end = lowest + Height;
        bool isAll = slip.FromBlock == 0 && slip.ToBlock == blocks, isBack = lowest > offset;
        if (Math.Max(lowest + (isAll && isBack ? Math.Max(0, room) : 0), next) - Math.Min(highest, next) + Height > limit) return Progress.Full;
        // What was between the two parts is seen anew, and so is what came up from below.
        var between = next + slip.LastAbove + 1;
        firstEnds = Math.Min(firstEnds, between);
        latest = frame;
        gutter.Take(frame, slip.Above);
        if (!started)
        {
            (top, bottom, restedTop, restedBottom) = (frame, frame, frame, frame);
            return Progress.Still;
        }
        int start = slip.FromBlock * ScrollFrame.Block, count = Math.Min(Width, slip.ToBlock * ScrollFrame.Block) - start, across = slip.ToBlock - slip.FromBlock;
        for (var i = 0; i < end - from; i++)
        {
            var row = room > 0 ? end - 1 - i : from + i;
            var (old, at) = SliceAt(row);
            var (into, to) = SliceAt(row + room);
            old.Pixels.AsSpan(at * Width + start, count).CopyTo(into.Pixels.AsSpan(to * Width + start));
            old.Marks.AsSpan(at * blocks + slip.FromBlock, across).CopyTo(into.Marks.AsSpan(to * blocks + slip.FromBlock));
        }
        void Forget(int lo, int hi)
        {
            for (var row = lo; row < hi; row++)
            {
                var (slice, at) = SliceAt(row);
                slice.Marks.AsSpan(at * blocks + slip.FromBlock, across).Clear();
            }
        }
        Forget(between, from + room);
        if (room < 0) Forget(Math.Max(between, end + room), end);
        for (var i = players.Count - 1; i >= 0; i--)
        {
            var player = players[i];
            if (!player.Blocks.Overlaps(new Span(slip.FromBlock, slip.ToBlock)) || player.Rows.Hi <= between) continue;
            if (player.Rows.Lo < from) { players.RemoveAt(i); continue; }
            player.Rows = new Span(player.Rows.Lo + room, player.Rows.Hi + room);
            player.Beyond = null;
        }
        traces.RemoveAll(t => t.Offset + Height > between);
        if (isAll)
        {
            if (isBack) lowest += room;
            if (restedLowest > offset) restedLowest += room;
        }
        if (slip.Above != 0)
        {
            (movedAt, settled) = (time, false);
            glow.Clear();
        }
        (offset, speed) = (next, slip.Above);
        Keep(frame);
        if (offset <= highest) (highest, top) = (offset, frame);
        if (offset >= lowest) (lowest, bottom) = (offset, frame);
        traces.Add((offset, frame.Trace));
        return Progress.Followed;
    }

    /// <summary>
    /// Where on the page known so far a frame is that does not follow from the last one, as after a
    /// quick flick back. A few places are tried with each frame, those nearest to the last one first.
    /// </summary>
    int? PlaceOf(ScrollFrame frame)
    {
        var near = traces.OrderBy(t => Math.Abs(t.Offset - offset)).ToList();
        for (var i = 0; i < Math.Min(2, near.Count); i++)
        {
            var trace = near[tried % near.Count];
            tried++;
            var step = frame.Step(trace.Frame, null, NearlyNothing);
            int? found = step.Kind switch
            {
                ScrollStep.Kinds.Moved => trace.Offset + step.Shift,
                ScrollStep.Kinds.Still => trace.Offset,
                _ => null,
            };
            if (found is int place && place >= highest && place <= lowest) return place;
        }
        return null;
    }

    /// <summary>The page is where it is going to stay.</summary>
    void Rest()
    {
        if (offset <= restedHighest) (restedHighest, restedTop) = (offset, latest);
        if (offset >= restedLowest) (restedLowest, restedBottom) = (offset, latest);
    }

    /// <summary>Notes what went along with the page and what did not.</summary>
    void Learn(ScrollFrame old, ScrollFrame now, int shift)
    {
        const int differs = ScrollFrame.Differs;
        var open = OpenRows;
        int[] went = new int[blocks], stood = new int[blocks];
        // A browser lets a panel that sticks waver by a pixel while the page moves.
        bool Stands(int tone, int y, int k)
        {
            for (var at = Math.Max(0, y - 1); at <= Math.Min(Height - 1, y + 1); at++)
                if (Math.Abs(tone - old.Tones[at * blocks + k]) <= differs) return true;
            return false;
        }
        for (var y = Math.Max(0, -shift); y < Math.Min(Height, Height - shift); y++)
        {
            int row = y * blocks, source = (y + shift) * blocks;
            for (var k = 0; k < blocks; k++)
            {
                int tone = now.Tones[row + k];
                if (Math.Abs(tone - old.Tones[source + k]) > differs)
                {
                    // Only what is written in a panel tells it from the plain ends of the bars.
                    if (y > 0 && open.Contains(y) && Math.Abs(tone - now.Tones[row - blocks + k]) > differs && Stands(tone, y, k))
                        stood[k]++;
                }
                else if (Math.Abs(tone - old.Tones[row + k]) > differs)
                {
                    rowMoves[y]++;
                    if (!Stands(tone, y, k)) went[k]++;
                }
            }
        }
        for (var k = 0; k < blocks; k++)
        {
            if (went[k] > stood[k]) columnMoves[k] += Math.Abs(shift);
            else if (stood[k] > 0) columnStays[k] += Math.Abs(shift);
        }
        for (var y = 0; y < Height; y++)
        {
            // The page came from there or went there. It is the place further from the edge, for the
            // other one may be under the bar itself.
            var inner = y < Height / 2 ? y + Math.Abs(shift) : y - Math.Abs(shift);
            if (inner < 0 || inner >= Height) continue;
            int row = y * blocks, there = inner * blocks;
            var other = inner == y + shift ? old : now;
            int stays = 0, left = blocks, right = 0;
            for (var k = 0; k < blocks; k++)
            {
                if (Math.Abs(now.Tones[row + k] - old.Tones[row + k]) > Same || Math.Abs(now.Tones[row + k] - other.Tones[there + k]) <= differs)
                    continue;
                stays++;
                left = Math.Min(left, k);
                right = k;
            }
            // A bar goes most of the way across, where a button or a small panel lies over the page.
            if ((right - left) * 5 <= blocks * 2) continue;
            rowStays[y] += stays;
            var isNew = false;
            for (var k = left; k <= right; k++)
            {
                if (stayed[row + k] || Math.Abs(now.Tones[row + k] - old.Tones[row + k]) > Same || Math.Abs(now.Tones[row + k] - other.Tones[there + k]) <= differs)
                    continue;
                stayed[row + k] = isNew = true;
            }
            if (!isNew) continue;
            int gap = 0, end = -1;
            for (var k = 0; k < blocks; k++)
            {
                if (!stayed[row + k]) continue;
                if (end >= 0) gap = Math.Max(gap, k - end);
                end = k;
            }
            rowGap[y] = gap;
        }
    }

    /// <summary>The rows between the bars at the top and the bottom.</summary>
    Span OpenRows
    {
        get
        {
            bool IsBar(int y) => rowStays[y] >= 3 && rowStays[y] * 2 > rowMoves[y] && rowGap[y] * 4 <= blocks;
            var above = 0;
            for (var y = Height / 2 - 1; y >= 0; y--)
                if (IsBar(y)) { above = y + 1; break; }
            var below = Height;
            for (var y = Height / 2; y < Height; y++)
                if (IsBar(y)) { below = y; break; }
            return new Span(above, below);
        }
    }

    /// <summary>
    /// The pieces across between the panels at the sides, which stay put from one end to the other.
    /// One may go along for a little before it sticks. A bare margin is not a panel: the page may yet
    /// reach into it.
    /// </summary>
    Span OpenBlocks
    {
        get
        {
            int from = -1, to = -1;
            var least = Math.Min(Height, columnMoves.Max()) / 4;
            bool IsPanel(int k) => columnStays[k] > columnMoves[k] * 4;
            for (var k = 0; k < Edge; k++)
            {
                if (columnMoves[k] <= least) continue;
                if (from < 0) from = k;
                to = k;
            }
            if (from < 0) return new Span(0, blocks);
            var left = Enumerable.Range(0, from).Any(IsPanel);
            var right = Enumerable.Range(to + 1, Math.Max(0, Edge - to - 1)).Any(IsPanel);
            return new Span(left ? from : 0, right ? to + 1 : blocks);
        }
    }

    /// <summary>The cells that changed around the pointer, joined to the one it is on.</summary>
    HashSet<int> Lit(ScrollFrame frame, Point pointer)
    {
        (int Row, int K) start = ((int)pointer.Y / Cell, (int)pointer.X / ScrollFrame.Block);
        var found = new HashSet<int>();
        if (start.Row < 0 || start.Row >= cellRows || start.K < 0 || start.K >= blocks) return found;
        bool Differs(int row, int k)
        {
            for (var y = row * Cell; y < Math.Min(Height, (row + 1) * Cell); y++)
                if (Math.Abs(frame.Tones[y * blocks + k] - latest.Tones[y * blocks + k]) > 24) return true;
            return false;
        }
        var open = new Stack<(int Row, int K)>();
        for (var row = start.Row - 1; row <= start.Row + 1; row++)
            for (var k = start.K - 1; k <= start.K + 1; k++) open.Push((row, k));
        while (open.Count > 0)
        {
            var (row, k) = open.Pop();
            if (row < 0 || row >= cellRows || k < 0 || k >= blocks || found.Contains(row * blocks + k) || !Differs(row, k)) continue;
            found.Add(row * blocks + k);
            open.Push((row - 1, k));
            open.Push((row + 1, k));
            open.Push((row, k - 1));
            open.Push((row, k + 1));
        }
        return found;
    }

    // Keeping

    /// <summary>Two pieces nearer than this are the same. A soft shadow is another.</summary>
    const int Same = 8;
    /// <summary>
    /// For how many moves a place is remembered to have had something in it. It shows itself only
    /// at its edges, and not in every frame.
    /// </summary>
    const int Memory = 3;

    /// <summary>
    /// Finds what does not go along with the page in <paramref name="frame"/>. In <paramref name="other"/>
    /// the page was <paramref name="shift"/> rows further down.
    /// </summary>
    void Look(ScrollFrame frame, ScrollFrame other, int shift)
    {
        var open = OpenRows;
        var cells = cellRows * blocks;
        // For each cell, how many pieces went by themselves, how many of those stayed where they
        // were, and how many went with the page.
        var alone = new int[cells];
        var stayedHere = new int[cells];
        var along = new int[cells];
        var arrived = new int[cells];
        var wasCovered = coveredUntil.Select(until => until >= moves - 1 + Memory).ToArray();
        ushort[] tones = frame.Tones, others = other.Tones;
        for (var y = open.Lo; y < open.Hi; y++)
        {
            int row = y * blocks, at = y / Cell * blocks;
            int? source = open.Contains(y + shift) ? (y + shift) * blocks : null;
            for (var k = 0; k < blocks; k++)
            {
                int tone = tones[row + k];
                var stays = Math.Abs(tone - others[row + k]) <= Same;
                if (source is int from)
                {
                    // A picture may be drawn between two rows, and then it is a little of both.
                    int here = others[from + k];
                    var above = y + shift > 0 ? others[from - blocks + k] : here;
                    var below = y + shift + 1 < Height ? others[from + blocks + k] : here;
                    if (tone < Math.Min(here, Math.Min(above, below)) - Same || tone > Math.Max(here, Math.Max(above, below)) + Same)
                    {
                        // Out from under such a thing comes the page.
                        if (!stays && wasCovered[(y + shift) / Cell * blocks + k] && !wasCovered[at + k]) continue;
                        alone[at + k]++;
                        if (stays) stayedHere[at + k]++;
                    }
                    else if (!stays) along[at + k]++;
                }
                else if (y > 0 && stays && Math.Abs(tone - tones[row - blocks + k]) > ScrollFrame.Differs)
                {
                    // It has only just come in, but the page would hardly bring the same edge twice.
                    arrived[at + k]++;
                }
            }
        }
        for (var at = 0; at < cells; at++)
        {
            if (arrived[at] == 0) continue;
            alone[at] += arrived[at];
            stayedHere[at] += arrived[at];
        }
        var isThing = alone.Select(a => a > 0).ToArray();
        // A plain stretch between two edges is part of the thing, unless the page is seen to pass.
        // The shadow of a bar is no such edge. A scroll bar is one piece whatever passes under it.
        var inside = Inside(open);
        int insideFrom = inside.Lo / Cell, insideTo = Math.Max(insideFrom, (inside.Hi + Cell - 1) / Cell);
        void Fill(int count, Func<int, int> cell, bool through = false, Span? apart = null)
        {
            int? last = null;
            for (var i = 0; i < count; i++)
            {
                if (i == apart?.Lo || i == apart?.Hi) last = null;
                var at = cell(i);
                if (alone[at] > 0)
                {
                    if (last is int before)
                        for (var between = before + 1; between < i; between++) isThing[cell(between)] = true;
                    last = i;
                }
                else if (along[at] > 0 && !through) last = null;
            }
        }
        var edge = Edge;
        for (var k = 0; k < edge; k++)
        {
            var column = k;
            Fill(insideTo - insideFrom, i => (insideFrom + i) * blocks + column);
        }
        for (var k = Math.Max(0, edge); k < blocks; k++)
        {
            var column = k;
            Fill(cellRows, i => i * blocks + column, through: true);
        }
        // The page between two panels is not part of them, though they may have come to stick only now.
        int pageFrom = 0, pageTo = blocks;
        var isFound = false;
        for (var k = 0; k < edge; k++)
        {
            int went = 0, stood = 0;
            for (var at = k; at < cells; at += blocks) (went, stood) = (went + along[at], stood + stayedHere[at]);
            if (went <= stood) continue;
            if (!isFound) (pageFrom, isFound) = (k, true);
            pageTo = k + 1;
        }
        var page = new Span(pageFrom, pageTo);
        for (var row = 0; row < cellRows; row++)
        {
            var start = row * blocks;
            Fill(blocks, i => start + i, apart: page);
        }

        reach = new ushort[cells];
        Array.Fill(reach, Middle);
        var seen = isThing.Select(t => !t).ToArray();
        var next = new Stack<int>();
        for (var begin = 0; begin < cells; begin++)
        {
            if (seen[begin]) continue;
            var found = new List<int>();
            int all = 0, still = 0, known = 0, fresh = 0;
            int up = cellRows, down = 0, left = blocks, right = 0;
            next.Push(begin);
            seen[begin] = true;
            while (next.Count > 0)
            {
                var at = next.Pop();
                found.Add(at);
                all += alone[at];
                still += stayedHere[at];
                fresh += arrived[at];
                if (coveredUntil[at] >= moves - 1) known++;
                int row = at / blocks, k = at % blocks;
                (up, down) = (Math.Min(up, row), Math.Max(down, row));
                (left, right) = (Math.Min(left, k), Math.Max(right, k));
                for (var near = Math.Max(0, row - 1); near <= Math.Min(cellRows - 1, row + 1); near++)
                {
                    for (var side = Math.Max(0, k - 1); side <= Math.Min(blocks - 1, k + 1); side++)
                    {
                        var there = near * blocks + side;
                        if (seen[there] || !(near == row || Math.Min(k, side) < edge)) continue;
                        seen[there] = true;
                        next.Push(there);
                    }
                }
            }
            if (!(all > fresh || known > 0)) continue;
            // One that slides away kept its place a moment ago. A scroll bar creeps along.
            var covers = left >= edge || still * 2 > all || known * 3 > found.Count;
            // Panels, buttons and pictures are boxes, so the rest of the box is the thing too. What
            // is no box, or too big for a picture that plays, is only itself.
            var area = (down - up + 1) * (right - left + 1);
            if (found.Count * 2 > area || (!covers && area * 4 < cells))
            {
                found = [];
                for (var row = Math.Max(0, up - 1); row <= Math.Min(cellRows - 1, down + 1); row++)
                    for (var k = Math.Max(0, left - 1); k <= Math.Min(blocks - 1, right + 1); k++) found.Add(row * blocks + k);
            }
            var far = Math.Min(up, cellRows - 1 - down) * Cell;
            // Of what runs past the window, only a part is known.
            if (!covers && area * 4 < cells && right - left > 1 && up > insideFrom && down < insideTo - 1)
                Note(new Span(up * Cell, Math.Min(Height, (down + 1) * Cell)), new Span(left, right + 1), open);
            foreach (var at in found)
            {
                if (covers)
                {
                    coveredUntil[at] = moves + Memory;
                    var row = at / blocks;
                    // A scroll bar has no soft edge, and under the shadow of a bar the page is plain to see.
                    var depth = at % blocks >= edge ? 6 : row < insideFrom || row >= insideTo ? -1 : Math.Max(0, Math.Min(row - up, down - row));
                    reach[at] = (ushort)(2 + cellRows - depth);
                }
                else
                {
                    restlessUntil[at] = moves + Memory;
                    reach[at] = far >= Height / 4 ? Middle : (ushort)(1 + Math.Max(0, far));
                }
            }
        }
    }

    /// <summary>The rows of the screen clear of the bars and their shadows.</summary>
    Span Inside(Span open)
    {
        var shade = 24 * scale + Cell;
        var from = open.Lo > 0 ? open.Lo + shade : 0;
        return new Span(from, Math.Max(from, open.Hi < Height ? open.Hi - shade : Height));
    }

    /// <summary>Something on the page plays at these rows of the screen. What touches is one thing.</summary>
    void Note(Span rows, Span across, Span open)
    {
        var added = new Player
        {
            Rows = new Span(rows.Lo + offset - Cell, rows.Hi + offset + Cell),
            Blocks = new Span(Math.Max(0, across.Lo - 1), Math.Min(blocks, across.Hi + 1)),
            Since = moves,
        };
        var room = Inside(open);
        var inSight = new Span(room.Lo + offset, room.Hi + offset);
        while (players.FindIndex(p => p.Rows.Overlaps(added.Rows) && p.Blocks.Overlaps(added.Blocks)) is var i && i >= 0)
        {
            var old = players[i];
            Span bothRows = Span.Both(old.Rows, added.Rows), bothBlocks = Span.Both(old.Blocks, added.Blocks);
            if (old.IsWhole && bothRows.Clamped(inSight) != bothRows)
            {
                old.Beyond = (Span.Both(old.Beyond?.Rows ?? bothRows, bothRows), Span.Both(old.Beyond?.Blocks ?? bothBlocks, bothBlocks));
                return;
            }
            players.RemoveAt(i);
            var isSame = bothRows.Count - old.Rows.Count <= Cell * 2;
            added = new Player
            {
                Rows = bothRows, Blocks = bothBlocks,
                IsWhole = old.IsWhole && old.Rows == bothRows && old.Blocks == bothBlocks,
                Since = isSame ? Math.Min(old.Since, added.Since) : moves,
            };
        }
        players.Add(added);
    }

    /// <summary>Takes what plays on the page from <paramref name="frame"/> where all of it is in sight.</summary>
    void KeepPlayers(ScrollFrame frame, Span open)
    {
        var inside = Inside(open);
        foreach (var player in players)
        {
            var rows = new Span(player.Rows.Lo - offset, player.Rows.Hi - offset);
            var seen = rows.Clamped(inside);
            if (seen.IsEmpty) continue;
            var view = View.Clear;
            var covered = 0;
            for (var row = seen.Lo / Cell; row <= (seen.Hi - 1) / Cell; row++)
            {
                for (var cell = row * blocks + player.Blocks.Lo; cell < row * blocks + player.Blocks.Hi; cell++)
                {
                    if (coveredUntil[cell] >= moves) covered++;
                    else if (restlessUntil[cell] >= moves) view = View.Restless;
                }
            }
            // What is mostly under something was that thing itself, as it slid in.
            if (covered * Cell * 2 > rows.Count * player.Blocks.Count) player.IsWhole = false;
            if (seen != rows || covered != 0 || moves - player.Since <= Memory) continue;
            player.IsWhole = true;
            player.Beyond = null;
            for (var y = rows.Lo; y < rows.Hi; y++)
            {
                var (slice, at) = SliceAt(y + offset);
                int start = player.Blocks.Lo * ScrollFrame.Block, end = Math.Min(Width, player.Blocks.Hi * ScrollFrame.Block);
                frame.Pixels.AsSpan(y * Width + start, end - start).CopyTo(slice.Pixels.AsSpan(at * Width + start));
                for (var k = player.Blocks.Lo; k < player.Blocks.Hi; k++) slice.Marks[at * blocks + k] = view << 16 | Middle;
            }
        }
    }

    /// <summary>Keeps each piece of the page that <paramref name="frame"/> shows better than it was seen before.</summary>
    void Keep(ScrollFrame frame, bool isFirst = false)
    {
        // Bars may be higher than is known yet, so only the middle is taken to be clear of them.
        var open = OpenRows;
        var clear = Inside(open).Clamped(new Span(Height / 4, Height - Height / 4));
        KeepPlayers(frame, open);
        var taken = new List<Span>();
        for (var y = 0; y < Height; y++)
        {
            var (slice, at) = SliceAt(y + offset);
            int marks = at * blocks, cells = y / Cell * blocks;
            var isOpen = open.Contains(y);
            var far = clear.Contains(y) ? Middle : (ushort)(1 + Math.Min(y, Height - 1 - y));
            taken.Clear();
            foreach (var player in players)
                if (player.Holds(y + offset) is Span span) taken.Add(span);
            var source = frame.Pixels.AsSpan(y * Width, Width);
            var target = slice.Pixels.AsSpan(at * Width, Width);
            for (var k = 0; k < blocks; k++)
            {
                if (slice.Marks[marks + k] != 0 && Held(taken, k)) continue;
                var cell = cells + k;
                var view = !isOpen || coveredUntil[cell] >= moves ? View.Covered : restlessUntil[cell] >= moves ? View.Restless : View.Clear;
                var seenAt = !isOpen ? (ushort)1
                    : isFirst && view == View.Restless ? Middle
                    : view == View.Covered ? (reach[cell] == Middle ? (ushort)(2 + cellRows) : reach[cell])
                    : Math.Min(far, reach[cell]);
                var mark = view << 16 | seenAt;
                if (mark < slice.Marks[marks + k]) continue;
                slice.Marks[marks + k] = mark;
                var start = k * ScrollFrame.Block;
                var length = Math.Min(ScrollFrame.Block, Width - start);
                source.Slice(start, length).CopyTo(target[start..]);
            }
        }

        static bool Held(List<Span> spans, int k)
        {
            foreach (var span in spans)
                if (span.Contains(k)) return true;
            return false;
        }
    }

    (Slice Slice, int Row) SliceAt(int row)
    {
        var index = row >= 0 ? row / Slice.Rows : (row - Slice.Rows + 1) / Slice.Rows;
        if (!slices.TryGetValue(index, out var slice)) slices[index] = slice = new Slice(Width, blocks);
        return (slice, row - index * Slice.Rows);
    }

    // The picture

    /// <summary>
    /// The picture so far. <paramref name="every"/> takes one pixel in so many each way, for a small one to
    /// show while it grows. With <paramref name="most"/>, only that many of its rows are made: those at the
    /// end that is growing, so a small one costs no more however long the page gets.
    /// </summary>
    public PixelImage Picture(int every = 1, bool finished = true, int? most = null)
    {
        if (finished) Rest();
        var partRows = OpenRows;
        var partBlocks = OpenBlocks;
        var (from, to) = finished ? WithoutBounce(partRows) : (highest, lowest);
        var grown = to - from;
        var rows = Height + grown;
        var above = from == restedHighest ? restedTop : top;
        var below = to == restedLowest ? restedBottom : bottom;
        var columns = Math.Max(1, Width / every);
        var lines = Math.Max(1, rows / every);
        var shown = Math.Max(1, Math.Min(lines, most ?? lines));
        var skipped = GrowsUp ? 0 : lines - shown;

        var bytes = GC.AllocateUninitializedArray<byte>(checked(columns * shown * 4));
        var output = MemoryMarshal.Cast<byte, uint>(bytes.AsSpan());
        int left = partBlocks.Lo * ScrollFrame.Block, right = Math.Min(partBlocks.Hi * ScrollFrame.Block, Width);
        int leftGap = CalmRow(new Span(0, partBlocks.Lo), partRows), rightGap = CalmRow(new Span(partBlocks.Hi, blocks), partRows);
        // The last screenful is as it was seen, with what floats over it.
        var last = finished && offset == to && settled ? partRows.Lo + 24 * scale + grown : rows;
        void Copy(uint[] pixels, int row, int start, int end, Span<uint> line)
        {
            if (end <= start) return;
            if (every == 1) { pixels.AsSpan(row * Width + start, end - start).CopyTo(line[start..]); return; }
            var stop = Math.Min(columns, (end + every - 1) / every);
            for (var x = (start + every - 1) / every; x < stop; x++) line[x] = pixels[row * Width + x * every];
        }
        var whole = finished ? ShownWhole() : [];
        var asItWas = finished && from == 0 ? ChangedTop(Math.Min(partRows.Hi, firstEnds)) : 0;
        for (var drawn = 0; drawn < shown; drawn++)
        {
            var y = (skipped + drawn) * every;
            var into = output.Slice(drawn * columns, columns);
            if (y < asItWas) Copy(first.Pixels, y, 0, Width, into);
            else if (y < partRows.Lo) Copy(above.Pixels, y, 0, Width, into);
            else if (y >= partRows.Hi + grown) Copy(below.Pixels, y - grown, 0, Width, into);
            else
            {
                var (slice, at) = SliceAt(y + from);
                // Nothing has scrolled yet, so nothing was kept.
                if (started)
                {
                    Copy(slice.Pixels, at, left, right, into);
                    Cover(slice, at, partBlocks, every, into);
                }
                else Copy(above.Pixels, y, left, right, into);
                var seenFirst = y + from;
                if (whole.Count != 0 && seenFirst >= 0 && seenFirst < Math.Min(Height, firstEnds))
                {
                    for (var k = partBlocks.Lo; k < partBlocks.Hi; k++)
                        if (whole.Contains(seenFirst / Cell * blocks + k))
                            Copy(first.Pixels, seenFirst, k * ScrollFrame.Block, Math.Min((k + 1) * ScrollFrame.Block, Width), into);
                }
                if (y >= last)
                {
                    var seen = y - grown;
                    var cells = seen / Cell * blocks;
                    for (var k = partBlocks.Lo; k < partBlocks.Hi; k++)
                        if (!glow.Contains(cells + k))
                            Copy(latest.Pixels, seen, k * ScrollFrame.Block, Math.Min((k + 1) * ScrollFrame.Block, Width), into);
                }
                // A panel is drawn out at a row where nothing is, and ends as it did.
                int Side(int gap) => y <= gap ? y : y > gap + grown ? y - grown : gap;
                if (left > 0) Copy(above.Pixels, Side(leftGap), 0, left, into);
                if (right < Width) Copy(above.Pixels, Side(rightGap), right, Width, into);
            }
            // The rows at both ends may be those of a toolbar, which the strip does not reach into.
            int? onScreen = y < Height / 2 ? y : y >= rows - Height / 2 ? y - grown : null;
            for (var x = (gutter.Start + every - 1) / every; x < columns; x++)
                if (gutter.Color(x * every, onScreen) is uint bare) into[x] = bare;
        }
        return new PixelImage(columns, shown, bytes);
    }

    /// <summary>
    /// How far down the first screenful is shown just as it was: past the last row that came out
    /// another from side to side, as where a menu slid away under a logo that got smaller. What was
    /// kept there is a little of each. A picture that had yet to load is no such row.
    /// </summary>
    int ChangedTop(int end)
    {
        const int differs = ScrollFrame.Differs, block = ScrollFrame.Block;
        var last = 0;
        var edge = Edge;
        for (var row = 1; row < Math.Max(1, Math.Min(end, Height / 2) / Cell); row++)
        {
            int same = 0, other = 0, from = blocks, to = 0;
            for (var k = 0; k < edge; k++)
            {
                int was = 0, now = 0, apart = 0, above = 0;
                for (var y = row * Cell; y < (row + 1) * Cell; y++)
                {
                    var (slice, at) = SliceAt(y);
                    var pixels = slice.Pixels.AsSpan(at * Width + k * block, block);
                    var tone = 0;
                    for (var x = 0; x < block; x += 2)
                    {
                        var pixel = pixels[x];
                        tone += (int)((pixel & 0xFF) + ((pixel >> 7) & 0x1FE) + ((pixel >> 16) & 0xFF));
                    }
                    int seen = first.Tones[y * blocks + k];
                    was += Math.Abs(seen - first.Tones[(y - 1) * blocks + k]);
                    if (y > row * Cell) now += Math.Abs(tone - above);
                    apart = Math.Max(apart, Math.Abs(tone - seen));
                    above = tone;
                }
                if (was <= differs || was * 2 <= now) continue;
                if (apart > differs) (other, from, to) = (other + 1, Math.Min(from, k), k);
                else same++;
            }
            if (other > same && (to - from) * 5 > blocks * 2) last = (row + 1) * Cell;
        }
        return last;
    }

    /// <summary>
    /// Whether the page itself was never seen here, for something that stays put lay over it all the
    /// while. Under the shadow of a bar it can be seen.
    /// </summary>
    bool IsHidden(Slice slice, int i) => slice.Marks[i] < 3 + cellRows;

    /// <summary>Goes on with the plain ground beside a stretch of the page that was never seen.</summary>
    void Cover(Slice slice, int at, Span range, int every, Span<uint> line)
    {
        var row = at * Width;
        var i = at * blocks;
        var pixels = slice.Pixels;
        uint? Ground(int k, int x)
        {
            if (!range.Contains(k)) return null;
            var start = k * ScrollFrame.Block;
            var color = pixels[row + x];
            for (var p = start; p < Math.Min(start + ScrollFrame.Block, Width); p++)
                for (var bits = 0; bits < 24; bits += 8)
                    if (Math.Abs((int)(pixels[row + p] >> bits & 255) - (int)(color >> bits & 255)) > 6) return null;
            return color;
        }
        var k = range.Lo;
        while (k < range.Hi)
        {
            if (!IsHidden(slice, i + k)) { k++; continue; }
            var from = k;
            while (k < range.Hi && IsHidden(slice, i + k)) k++;
            int start = from * ScrollFrame.Block, end = Math.Min(k * ScrollFrame.Block, Width);
            var before = Ground(from - 1, start - 1);
            var after = k < range.Hi ? Ground(k, end) : null;
            if ((before ?? after) is not uint one || (after ?? before) is not uint other) continue;
            for (var x = (start + every - 1) / every; x < Math.Max((start + every - 1) / every, end / every); x++)
            {
                var share = (double)(x * every - start) / (end - start);
                var color = 0xFF00_0000u;
                for (var bits = 0; bits <= 16; bits += 8)
                {
                    double a = one >> bits & 255, b = other >> bits & 255;
                    color |= (uint)(a + (b - a) * share).Rounded() << bits;
                }
                line[x] = color;
            }
        }
    }

    /// <summary>
    /// Cells of what lay over the first screenful and hid some of the page for good. Such a thing
    /// is shown as it was, for half of it would be neither one nor the other.
    /// </summary>
    HashSet<int> ShownWhole()
    {
        var whole = new HashSet<int>();
        var seen = new HashSet<int>();
        foreach (var start in firstCovered)
        {
            if (seen.Contains(start)) continue;
            var cells = new List<int>();
            var open = new Stack<int>();
            open.Push(start);
            var hidden = 0;
            seen.Add(start);
            while (open.Count > 0)
            {
                var cell = open.Pop();
                cells.Add(cell);
                int row = cell / blocks, k = cell % blocks;
                var (slice, at) = SliceAt(Math.Min(row * Cell + Cell / 2, Height - 1));
                if (IsHidden(slice, at * blocks + k)) hidden++;
                for (var near = Math.Max(0, row - 1); near <= Math.Min(cellRows - 1, row + 1); near++)
                    for (var side = Math.Max(0, k - 1); side <= Math.Min(blocks - 1, k + 1); side++)
                        if (firstCovered.Contains(near * blocks + side) && seen.Add(near * blocks + side)) open.Push(near * blocks + side);
            }
            if (hidden * 10 > cells.Count) whole.UnionWith(cells);
        }
        return whole;
    }

    /// <summary>
    /// The row to draw a panel out at: in the middle of its longest stretch with nothing in it, so
    /// what is at its foot stays there. The last row when there is none.
    /// </summary>
    int CalmRow(Span across, Span rows)
    {
        if (across.IsEmpty) return rows.Hi - 1;
        int longest = 12 * scale, found = rows.Hi - 1, calm = 0;
        for (var y = Math.Max(rows.Lo, 1); y < rows.Hi; y++)
        {
            var row = y * blocks;
            var quiet = true;
            for (var k = across.Lo; k < across.Hi && quiet; k++)
                quiet = Math.Abs(top.Tones[row + k] - top.Tones[row - blocks + k]) < 24;
            calm = quiet ? calm + 1 : 0;
            if (calm > longest) (longest, found) = (calm, y - calm / 2);
        }
        return found;
    }

    /// <summary>The ends of the page, without the bare rows seen past them as it bounced.</summary>
    (int From, int To) WithoutBounce(Span rows)
    {
        var part = OpenBlocks;
        bool Bare(int start, int end)
        {
            List<uint>? one = null;
            var sample = new List<uint>();
            for (var row = start; row < end; row++)
            {
                var (slice, at) = SliceAt(row);
                sample.Clear();
                for (var x = part.Lo * ScrollFrame.Block; x < Math.Min(part.Hi * ScrollFrame.Block, Width); x += 5)
                    sample.Add(slice.Pixels[at * Width + x] & 0xF8F8F8);
                if (one is null) one = [.. sample];
                else if (!one.SequenceEqual(sample)) return false;
            }
            return true;
        }
        int belowStart = rows.Hi + restedLowest, belowEnd = rows.Hi + lowest;
        int aboveStart = rows.Lo + highest, aboveEnd = rows.Lo + restedHighest;
        return (aboveEnd > aboveStart && Bare(aboveStart, aboveEnd) ? restedHighest : highest,
                belowEnd > belowStart && Bare(belowStart, belowEnd) ? restedLowest : lowest);
    }
}
