namespace Snapario.Core;

/// <summary>
/// Reads what a person means from where the pointer is: which of the things seen on screen
/// they are pointing at. <c>SmartSelect+Drag.cs</c> reads where a drag was meant to go.
/// </summary>
public static partial class SmartSelect
{
    /// <summary>
    /// Sample the snapped corner, even when it is a few points from the pointer.
    /// Offset in points leaves missing pixels blank at the edge of the screen.
    /// </summary>
    public static (Rect Crop, Point Offset)? Loupe(Rect area, Point pointer, Size screen, Size pixels, double radius)
    {
        if (!(screen.Width > 0 && screen.Height > 0 && pixels.Width > 0 && pixels.Height > 0)) return null;
        double sx = pixels.Width / screen.Width, sy = pixels.Height / screen.Height;
        var x = pointer.X < area.MidX ? area.MinX : area.MaxX;
        var y = pointer.Y < area.MidY ? area.MinY : area.MaxY;
        var sample = new Rect((x - radius) * sx, (y - radius) * sy, 2 * radius * sx, 2 * radius * sy).Integral();
        var crop = sample.Intersection(new Rect(Point.Zero, pixels));
        if (crop.IsEmpty) return null;
        return (crop, new Point(radius + crop.MinX / sx - x, radius + crop.MinY / sy - y));
    }

    /// <summary>
    /// Point-based edges can land just inside the photo. Check the original
    /// pixels while the whole outline is still available, including half points.
    /// </summary>
    public static (Rect Rect, double Radius)? Card(Rect area, PixelImage image, Size screen)
    {
        if (!(Math.Min(screen.Width, screen.Height) > 0 && Math.Min(area.Width, area.Height) >= 48)) return null;
        double sx = image.Width / screen.Width, sy = image.Height / screen.Height;
        var sample = area.Inset(-4, -4).Scaled(sx, sy).Integral();
        if (!new Rect(0, 0, image.Width, image.Height).Contains(sample)
            || image.Cropping(sample) is not { } crop
            || Snapario.Core.Card.Find(crop) is not { Count: > 0 } found) return null;
        var fit = found[0];
        if (!(fit.Rect.MinX > 0 && fit.Rect.MinY > 0 && fit.Rect.MaxX < sample.Width && fit.Rect.MaxY < sample.Height)) return null;
        var rect = fit.Rect.Offset(sample.MinX, sample.MinY).Scaled(1 / sx, 1 / sy);
        if (!rect.IsClose(area, 3)) return null;
        return (rect, fit.Radius / sx);
    }

    /// <summary>Limit how far any edge travels, including when a window resolves to a small control.</summary>
    public static bool CanGlide(Rect a, Rect b)
    {
        const double reach = 140;
        return Math.Max(Math.Max(Math.Abs(a.MinX - b.MinX), Math.Abs(a.MaxX - b.MaxX)),
            Math.Max(Math.Abs(a.MinY - b.MinY), Math.Abs(a.MaxY - b.MaxY))) <= reach;
    }

    /// <summary>
    /// The boxes under a point, innermost first, each noticeably larger than the one before.
    /// With a window under the pointer, nothing reaching outside it counts, and the window
    /// itself is the last level.
    /// </summary>
    public static List<ScreenBox> Levels(Point point, IReadOnlyList<ScreenBox> boxes, Rect? window)
    {
        var room = window?.Inset(-3, -3) ?? SelectionExtensions.Infinite;
        var here = boxes
            .Where(b => b.Contains(point) && room.Contains(b.Rect))
            .OrderBy(b => Area(b.Rect))
            .ToList();
        // Words in neighbouring pills can run together across a narrow gap. The pill round its
        // own word is what is seen.
        var pills = here.Where(pill =>
            pill.Kind == ScreenBox.Kinds.Surface && pill.Rect.Height >= 18 && pill.Rect.Height <= 64 && here.Any(d =>
                d.IsDetail && pill.Rect.Inset(2, 2).Contains(d.Rect) && d.Rect.Width * 4 >= pill.Rect.Width)).ToList();
        // Photos in a row can look like one long strip of detail. The photo is what is seen.
        Rect? photo = here.Where(b => b.Kind == ScreenBox.Kinds.Picture && Math.Min(b.Rect.Width, b.Rect.Height) >= 60)
            .Select(b => (Rect?)b.Rect.Inset(-8, -8)).FirstOrDefault();
        var under = here.Where(box =>
            !box.IsDetail || (box.IsWriting == true || photo?.Contains(box.Rect) != false) && !pills.Any(pill =>
                box.Rect.Height <= pill.Rect.Height && (box.Rect.MinX < pill.Rect.MinX - 3 || box.Rect.MaxX > pill.Rect.MaxX + 3))).ToList();
        var groups = under.Where(b => b.Kind == ScreenBox.Kinds.Group).ToList();
        // Whitespace sometimes joins a link to part of the preceding word. Keep
        // smaller words only when they fit inside the stronger visual boundary.
        Rect? label = under.Where(b => b.Kind == ScreenBox.Kinds.Label).Select(b => (Rect?)b.Rect).FirstOrDefault();
        var levels = new List<ScreenBox>();
        foreach (var box in under)
        {
            if (box.Kind == ScreenBox.Kinds.Group) continue;
            if (box.Kind == ScreenBox.Kinds.Content && label is Rect named)
            {
                if (Area(box.Rect) < Area(named) * 1.25
                    && (Area(box.Rect) * 1.25 > Area(named) || !named.Inset(-3, -3).Contains(box.Rect))) continue;
            }
            // Keep the frame of a tall banner when texture spans its height.
            if (box.Kind == ScreenBox.Kinds.Content && box.Rect.Height > TallestBlock
                && under.Any(u => u.Kind == ScreenBox.Kinds.Surface && u.Rect.Contains(box.Rect)
                    && u.Rect.Height - box.Rect.Height <= 8)) continue;
            // Underlines and the solid parts of a glyph can look like tiny controls.
            if (box.Kind == ScreenBox.Kinds.Surface && box.Rect.Height <= 24 && (box.CornerRadius ?? 0) <= 5
                && under.Any(u => u.IsDetail && u.Rect.Width >= box.Rect.Width * 1.6
                    && Math.Abs(u.Rect.MidY - box.Rect.MidY) <= 3 && u.Rect.Height <= box.Rect.Height + 5)) continue;
            // So can two letters of a tightly set heading that touch. A control has a label.
            if (box.Kind == ScreenBox.Kinds.Surface && box.Rect.Height <= 48 && box.Rect.Width <= box.Rect.Height * 3
                && under.Any(u => u.IsDetail && u.Rect.Width >= box.Rect.Width * 2 && u.Rect.Height <= box.Rect.Height * 1.7
                    && u.Rect.Inset(-2, -2).Contains(box.Rect))
                && !boxes.Any(b => b.IsDetail && box.Rect.Contains(b.Rect))) continue;
            if (box.Room != null)
            {
                // What was read as one thing stands, not a part or a near copy of it.
                while (levels.Count > 0 && levels[^1].IsDetail
                    && (Area(box.Rect) < Area(levels[^1].Rect) * 1.25 || !box.Rect.Inset(-3, -3).Contains(levels[^1].Rect)))
                {
                    levels.RemoveAt(levels.Count - 1);
                }
            }
            else if (levels.Count > 0)
            {
                var last = levels[^1];
                if (!(Area(box.Rect) >= Area(last.Rect) * 1.25 && box.Rect.Inset(-3, -3).Contains(last.Rect))) continue;
            }
            levels.Add(box);
        }
        // Groups fill the steps between what has an edge or words of its own.
        foreach (var group in groups)
        {
            var found = levels.FindIndex(l => Area(l.Rect) > Area(group.Rect));
            var next = found < 0 ? levels.Count : found;
            if (next > 0 && (!IsStep(levels[next - 1].Rect, group.Rect) || !group.Rect.Inset(-3, -3).Contains(levels[next - 1].Rect))) continue;
            if (next < levels.Count && (Area(levels[next].Rect) < Area(group.Rect) * 1.25 || !levels[next].Rect.Inset(-3, -3).Contains(group.Rect))) continue;
            // Some of the words of one line are not a group.
            if (next < levels.Count && levels[next].IsDetail && levels[next].Rect.Height <= group.Rect.Height * 1.5) continue;
            // All there is in a card is the card, so it is not a step of its own.
            if (next < levels.Count && levels[next].Kind == ScreenBox.Kinds.Surface && Area(levels[next].Rect) <= Area(group.Rect) * 2.5)
            {
                var card = levels[next].Rect.Inset(2, 2);
                var all = group.Rect.Inset(-3, -3);
                if (!boxes.Any(b => b.Kind != ScreenBox.Kinds.Group && card.Contains(b.Rect) && !all.Contains(b.Rect))) continue;
            }
            levels.Insert(next, group);
        }
        if (window is not Rect frame) return levels;
        // What is all but the window is the window.
        levels.RemoveAll(l => Area(l.Rect) > Area(frame) * 0.92);
        levels.Add(new ScreenBox(frame, ScreenBox.Kinds.Surface));
        return levels;
    }

    /// <summary>
    /// Keep a deliberate scroll choice through a click or a second layout pass.
    /// Moving to another target or losing the chosen outline resets the choice.
    /// </summary>
    public record struct Cursor
    {
        Rect? target;
        Rect? chosen;
        public bool Adjusted { get; private set; }

        public int? Index(IReadOnlyList<ScreenBox> levels, int step = 0, int? preferred = null)
        {
            if (levels.Count == 0)
            {
                this = new Cursor();
                return null;
            }
            var first = preferred is int p && p >= 0 && p < levels.Count ? p : Likely(levels);
            var sameTarget = levels[0].Rect == target;
            var current = first;
            if (Adjusted && sameTarget)
            {
                var at = -1;
                for (var i = 0; i < levels.Count; i++) if (levels[i].Rect == chosen) { at = i; break; }
                current = at >= 0 ? at : first;
            }
            var index = Math.Min(Math.Max(current + step, 0), levels.Count - 1);
            target = levels[0].Rect;
            chosen = levels[index].Rect;
            Adjusted = index != first;
            return index;
        }
    }

    /// <summary>
    /// The part of the picture a level takes: a surface exactly, and detail with a little air
    /// round it, kept inside what holds it.
    /// </summary>
    public static Rect Cut(int index, IReadOnlyList<ScreenBox> levels)
    {
        var box = levels[index];
        if (!(box.IsDetail || box.Kind == ScreenBox.Kinds.Group)) return box.Rect;
        // Preserve the clear space around a large isolated wordmark or icon.
        var rect = box.Rect;
        double padding;
        if (box.Room is double room)
        {
            padding = room;
        }
        else if (box.Kind == ScreenBox.Kinds.Group)
        {
            padding = Air;
        }
        else if (IsIcon(rect))
        {
            padding = Math.Max(2, (20 - Math.Min(rect.Width, rect.Height)) / 2);
        }
        else if (box.Kind == ScreenBox.Kinds.Content && rect.Height >= 36 && rect.Height <= 54 && rect.Width <= rect.Height * 4)
        {
            padding = 2;
        }
        else if (rect.Height >= 55 && rect.Height <= 80 && rect.Width > rect.Height * 4)
        {
            padding = Math.Min(16, rect.Height / 4);
        }
        else if (rect.Height >= 55 && rect.Width > rect.Height * 3 && rect.Width < 300)
        {
            padding = 10;
        }
        else
        {
            padding = Air;
        }
        var aired = box.Rect.Inset(-padding, -padding);
        for (var i = index + 1; i < levels.Count; i++)
        {
            if (levels[i].Kind == ScreenBox.Kinds.Surface && levels[i].Rect.Contains(box.Rect)) return aired.Intersection(levels[i].Rect);
        }
        return aired;
    }

    /// <summary>The room left round writing and pictures that have no edge of their own.</summary>
    internal const double Air = 6;

    /// <summary>A block of writing taller than this is a whole page of it, not the part pointed at.</summary>
    const double TallestBlock = 220;
    /// <summary>
    /// Lines narrower than this, more than two or three together, are a list of things and
    /// not a paragraph.
    /// </summary>
    const double NarrowestProse = 200;

    /// <summary>The least a page can be followed by, each way.</summary>
    public const double LeastFollowed = 160;

    /// <summary>
    /// The part of the window a long picture follows when it starts from a level: from its top to
    /// the window's bottom, or the end of the page would never come into it. A heading is as wide
    /// as the text it stands over. What is too small gives way to the next level.
    /// </summary>
    public static (int Level, Rect Rect) Column(int index, IReadOnlyList<ScreenBox> levels, IReadOnlyList<ScreenBox> boxes)
    {
        var last = levels.Count - 1;
        var window = levels[last].Rect;
        for (var level = index; level < last; level++)
        {
            var start = Cut(level, levels);
            double left = start.MinX, right = start.MaxX;
            foreach (var box in boxes)
            {
                // Only text of the same column: other columns can be a row further down.
                var text = box.Rect;
                if (box.Room is not double room || text.MinY < start.MaxY - room - 3 || !window.Contains(text)) continue;
                if (text.MinX >= start.MinX - 3 && text.MaxX <= start.MaxX + 3) continue;
                if (Math.Abs(text.MinX - start.MinX) > 48 && Math.Abs(text.MidX - start.MidX) > 8) continue;
                (left, right) = (Math.Min(left, text.MinX - Air), Math.Max(right, text.MaxX + Air));
            }
            var rect = new Rect(left, start.MinY, right - left, window.MaxY - start.MinY).Intersection(window);
            if (Math.Min(rect.Width, rect.Height) >= LeastFollowed) return (level, rect);
        }
        return (last, window);
    }

    /// <summary>
    /// The part of the window a long picture follows when <paramref name="area"/> was drawn: never less
    /// than can be followed, and <paramref name="toEnd"/> down to the window's bottom, or the end of the
    /// page would never come into it.
    /// </summary>
    public static Rect Followed(Rect area, Rect window, bool toEnd)
    {
        var (x, y, width, height) = (area.MinX, area.MinY, area.Width, area.Height);
        if (toEnd) height = Math.Max(area.MaxY, window.MaxY) - y;
        // Room the window does not have on one side is taken on the other.
        if (width < LeastFollowed)
        {
            x = Math.Max(window.MinX, Math.Min(x - (LeastFollowed - width) / 2, window.MaxX - LeastFollowed));
            width = LeastFollowed;
        }
        if (height < LeastFollowed)
        {
            y = Math.Max(window.MinY, Math.Min(y - (LeastFollowed - height) / 2, window.MaxY - LeastFollowed));
            height = LeastFollowed;
        }
        return new Rect(x, y, width, height);
    }

    static bool IsIcon(Rect rect) => rect.Width >= 13 && rect.Width <= 20 && rect.Height >= 15 && rect.Height <= 20;

    static bool IsOneThing(Rect block, Rect part)
    {
        // A short centered line surrounded by other lines belongs to the paragraph.
        if (part.Width >= 160 && part.Height <= 20 && block.Height <= TallestBlock && block.Height >= part.Height * 3
            && Math.Abs(part.MidX - block.MidX) <= part.Width / 2 && Math.Abs(part.MidY - block.MidY) <= part.Height) return true;
        // Once we have a column or a complete line, widening it to include
        // another column or a whole grid loses what the pointer singled out.
        if (block.Height > 32 && block.Width > part.Width * 1.6 && (part.Width >= 160 || block.Height > part.Height * 1.5)) return false;
        // One line is taller than a word of it with no tall letters, such as "one".
        if (block.Width > part.Width * 4 && block.Height > Math.Max(part.Height * 1.6, 22) && block.Width > 360) return false;
        if (part.Height > 48 && block.Height > part.Height * 1.5) return false;
        if (block.Width > 500 && block.Width > part.Width * 5 && part.Width >= 60 && part.Height >= 20) return false;
        return block.Height <= 48 || block.Height <= TallestBlock && block.Width >= NarrowestProse;
    }

    /// <summary>
    /// Whether a group is seen to be more than what is in it. One line under a photo adds
    /// little to its size and is still a caption.
    /// </summary>
    static bool IsStep(Rect inner, Rect outer) =>
        Area(outer) >= Area(inner) * 1.25
            || outer.Height - inner.Height >= Math.Max(16, inner.Height * 0.1)
            || outer.Width - inner.Width >= Math.Max(16, inner.Width * 0.1);

    /// <summary>
    /// The level a person most likely means: the button rather than its label, the paragraph
    /// rather than a word or a line of it.
    /// </summary>
    public static int Likely(IReadOnlyList<ScreenBox> levels)
    {
        var index = 0;
        // In the blank between things, a card near that size is meant before its contents.
        if (levels[0].Kind == ScreenBox.Kinds.Group)
        {
            for (var holder = 0; holder < levels.Count - 1; holder++)
            {
                if (levels[holder].Kind != ScreenBox.Kinds.Surface) continue;
                if (Area(levels[holder].Rect) <= Area(levels[0].Rect) * 4) return holder;
                break;
            }
        }
        // A picture in a frame of its own, such as one on a soft backdrop, is seen as the frame.
        if (levels.Count > 1 && levels[0].Kind == ScreenBox.Kinds.Picture && levels[1].Kind == ScreenBox.Kinds.Surface)
        {
            Rect photo = levels[0].Rect, frame = levels[1].Rect;
            if (Area(frame) <= Area(photo) * 2 && Math.Abs(frame.MidX - photo.MidX) <= 4 && Math.Abs(frame.MidY - photo.MidY) <= 4)
            {
                return 1;
            }
        }
        // The blank of a strip of a card, such as its foot, is the card's: they share three sides.
        if (levels[0].Kind == ScreenBox.Kinds.Surface)
        {
            var strip = 0;
            for (var next = 1; next < levels.Count - 1; next++)
            {
                if (levels[next].Kind != ScreenBox.Kinds.Surface) continue;
                Rect a = levels[strip].Rect, b = levels[next].Rect;
                var shared = new[] { a.MinX - b.MinX, a.MaxX - b.MaxX, a.MinY - b.MinY, a.MaxY - b.MaxY }.Count(d => Math.Abs(d) <= 3);
                if (!(shared >= 3 && Math.Min(b.Width, b.Height) >= 140 && Area(b) <= Area(levels[^1].Rect) * 0.3)) break;
                strip = next;
            }
            if (strip > 0) return strip;
        }
        var read = -1;
        for (var i = 0; i < levels.Count; i++) if (levels[i].Room != null) { read = i; break; }
        if (read >= 0 && Enumerable.Range(0, read).All(i => levels[i].IsDetail)) index = read;
        while (index + 1 < levels.Count && levels[index].IsDetail)
        {
            var now = levels[index].Rect;
            // A label or an icon stands for the control around it.
            int? control = null;
            for (var above = index + 1; above < levels.Count; above++)
            {
                var rect = levels[above].Rect;
                var inset = levels[above].CornerRadius == rect.Height / 2 ? 1.0 : 3.0;
                Rect? row = null;
                for (var j = above + 1; j < levels.Count; j++) if (levels[j].Kind != ScreenBox.Kinds.Group) { row = levels[j].Rect; break; }
                var split = row is Rect r && Math.Abs(r.Width - rect.Width) <= 3 && r.Height >= rect.Height * 1.5 && r.Height <= 78;
                if (levels[above].Kind == ScreenBox.Kinds.Surface && rect.Height <= 64
                    && (levels[above].CornerRadius != 0 || rect.Width < rect.Height * 1.4 || rect.Height <= 44 && rect.Width <= 480)
                    && (split || rect.Width <= Math.Max(now.Width * 3, rect.Height * 4) && Area(rect) <= Math.Max(Area(now) * 9, 40 * 40))
                    && rect.Inset(inset, Math.Min(inset, 2)).Contains(now))
                {
                    control = above;
                    break;
                }
            }
            var found = -1;
            for (var i = index + 1; i < levels.Count; i++) if (levels[i].Kind != ScreenBox.Kinds.Group) { found = i; break; }
            if (found < 0) break;
            var upper = levels[found];
            if (control is int chosen)
            {
                index = chosen;
            }
            else if (levels[index].Room != null)
            {
                break;
            }
            else if (IsIcon(now) && upper.Rect.Width > now.Width * 6)
            {
                break;
            }
            else if (levels[index].Kind == ScreenBox.Kinds.Content
                && (upper.Kind == ScreenBox.Kinds.Label || upper.Kind == ScreenBox.Kinds.Content && IsOneThing(upper.Rect, now)))
            {
                index = found;
            }
            else
            {
                break;
            }
        }
        return index;
    }

    static double Area(Rect rect) => rect.Width * rect.Height;

    /// <summary>
    /// What <paramref name="area"/> holds, each thing once: its lines of writing, buttons and pictures, from the
    /// area's top left. Panels and whole paragraphs are only what those lie on.
    /// </summary>
    public static List<Rect> Things(Rect area, IReadOnlyList<ScreenBox> boxes)
    {
        var limit = area.Width * area.Height / 2;
        bool isBlank(Rect rect) => !boxes.Any(b => b.IsDetail && rect.Contains(b.Rect));
        bool inPicture(Rect rect) => boxes.Any(b => b.Kind == ScreenBox.Kinds.Picture && b.Rect != rect && b.Rect.Contains(rect));
        var room = area.Inset(-2, -2);
        var found = Pieces(boxes).Where(b =>
            room.Contains(b.Rect) && b.Rect.Width * b.Rect.Height < limit
                && (b.Kind == ScreenBox.Kinds.Picture || b.Rect.Height <= 72)
                // Detail in a photo is the photo. Only a button on it is more.
                && (b.Kind == ScreenBox.Kinds.Surface ? !isBlank(b.Rect) : !inPicture(b.Rect)))
            .Select(b => b.Rect).OrderByDescending(r => r.Width * r.Height).ToList();
        var kept = new List<Rect>();
        foreach (var rect in found)
        {
            if (kept.Count >= 80) break;
            var known = kept.Any(k =>
            {
                var shared = k.Intersection(rect);
                return shared.Width * shared.Height > rect.Width * rect.Height / 2;
            });
            if (!known) kept.Add(rect);
        }
        return kept.Select(r => r.Offset(-area.MinX, -area.MinY)).ToList();
    }
}
