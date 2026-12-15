namespace Snapario.Core;

/// <summary>
/// Measurements of a picture that finding private details needs: where a line's letters are,
/// and how far the picture around a face reaches.
/// </summary>
public static class PictureMeasure
{
    /// <summary>
    /// The rows of one part of the picture that its letters fill, in pixels from the top:
    /// the unbroken run of rows with something in them around the part's middle. Null when
    /// what is behind the letters is not one plain colour.
    /// </summary>
    public static (double Lower, double Upper)? InkRows(Rect area, PixelImage image)
    {
        area = area.Intersection(new Rect(0, 0, image.Width, image.Height)).Integral();
        if (PlainPatch.Of(image, area) is not { } patch) return null;
        // The letters' colour is the one furthest from the background. Only pixels near it
        // count, so a badge or an icon in another colour beside the word is not measured.
        var count = patch.Rows * patch.Columns;
        var ink = 0;
        var furthest = patch.Distance(0);
        for (var pixel = 1; pixel < count; pixel++)
        {
            var distance = patch.Distance(pixel);
            if (furthest < distance) (ink, furthest) = (pixel, distance);
        }
        if (!(furthest > PlainPatch.ContentDistance)) return null;
        var near = furthest / 2;
        var filled = new bool[patch.Rows];
        for (var row = 0; row < patch.Rows; row++)
        {
            for (var column = 0; column < patch.Columns; column++)
            {
                if (patch.Difference(row * patch.Columns + column, ink) < near) { filled[row] = true; break; }
            }
        }
        int top = patch.Rows / 2, bottom = patch.Rows / 2;
        if (!filled[top]) return null;
        // A gap of a row or two is the space under an accent or a dot, not the line's end.
        // More than that would run on into a second line set close below, such as a handle.
        var gap = Math.Max(patch.Rows / 30, 2);
        while (true)
        {
            var next = -1;
            for (var row = top - 1; row >= Math.Max(top - gap, 0); row--) if (filled[row]) { next = row; break; }
            if (next < 0) break;
            top = next;
        }
        while (true)
        {
            var next = -1;
            for (var row = bottom + 1; row < Math.Min(bottom + 1 + gap, patch.Rows); row++) if (filled[row]) { next = row; break; }
            if (next < 0) break;
            bottom = next;
        }
        return (area.MinY + top, area.MinY + bottom + 1);
    }

    /// <summary>
    /// A pixel this far from the page's colour counts as part of a photo. Lower than for
    /// text: a portrait's pale backdrop is nearly the colour of the page it sits on.
    /// </summary>
    const int PhotoDistance = 10;

    /// <summary>
    /// The bounds of the small picture a face is part of, such as a profile picture: what
    /// is joined to the face and stands apart from the plain page around it. Both rects are
    /// in pixels from the picture's top left. Null when the face is not in a small, roughly
    /// square picture of its own: a face in a photo or a video is not a profile picture.
    /// </summary>
    public static Rect? PictureBounds(Rect face, PixelImage image) =>
        // Room for a picture a good deal larger than the face, with page showing all round:
        // first for a close-up, then for a portrait in which the face is a small part.
        PictureBounds(face, 1.5, image) ?? PictureBounds(face, 3, image);

    static Rect? PictureBounds(Rect face, double reach, PixelImage image)
    {
        var bounds = new Rect(0, 0, image.Width, image.Height);
        var window = face.Inset(-face.Width * reach, -face.Height * reach).Intersection(bounds).Integral();
        if (!(face.Width < bounds.Width / 4) || PlainPatch.Of(image, window) is not { } patch) return null;
        int columns = patch.Columns, rows = patch.Rows;

        // Spread out from the middle of the face over everything that is not page.
        var start = (int)(face.MidY - window.MinY) * columns + (int)(face.MidX - window.MinX);
        if (start < 0 || start >= columns * rows) return null;
        Rect? Spread(int distance)
        {
            var seen = new bool[columns * rows];
            seen[start] = true;
            var waiting = new List<int> { start };
            int left = columns, right = 0, top = rows, bottom = 0;
            while (waiting.Count > 0)
            {
                var pixel = waiting[^1];
                waiting.RemoveAt(waiting.Count - 1);
                int row = pixel / columns, column = pixel % columns;
                left = Math.Min(left, column);
                right = Math.Max(right, column);
                top = Math.Min(top, row);
                bottom = Math.Max(bottom, row);
                int[] around = [column > 0 ? pixel - 1 : -1, column < columns - 1 ? pixel + 1 : -1, row > 0 ? pixel - columns : -1, row < rows - 1 ? pixel + columns : -1];
                foreach (var next in around)
                {
                    if (next < 0 || seen[next] || !(patch.Distance(next) > distance)) continue;
                    seen[next] = true;
                    waiting.Add(next);
                }
            }
            // Reaching the edge of the window means the face is part of something bigger.
            if (!(left > 0 && top > 0 && right < columns - 1 && bottom < rows - 1)) return null;
            var picture = new Rect(window.MinX + left, window.MinY + top, right - left + 1, bottom - top + 1);
            var shape = picture.Width / picture.Height;
            return shape > 0.8 && shape < 1.25 ? picture : null;
        }
        // The fine measure takes in all of a pale photo, but can run on along a faint
        // shadow or outline around it. Then the coarser one, as for text, still finds it.
        return Spread(PhotoDistance) ?? Spread(PlainPatch.ContentDistance);
    }
}
