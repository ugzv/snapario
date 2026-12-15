namespace Snapario.Core;

/// <summary>The profile pictures in a screenshot: whose name each goes with, and where one shows again.</summary>
public static partial class PrivateDetails
{
    /// <summary>Finds faces. Null means none is available: no face is found and no profile picture hidden.</summary>
    public static IFaceFinder? Faces { get; set; }

    /// <summary>
    /// Avatars come in two rough sizes on screen, small in lists and large on profile pages.
    /// Each size gets squares to match, since a face is only noticed when it is not too
    /// small a part of what is looked at.
    /// </summary>
    static readonly double[] PhotoSearchSquares = [360, 900];

    /// <summary>
    /// The names written beside the profile photos in a picture: for each photo, what its
    /// person goes by.
    /// </summary>
    internal static List<List<string>> NamesBesidePhotos(IReadOnlyList<Line> lines, Pixels pixels)
    {
        if (pixels.Image is not { } image) return [];
        double width = image.Width, height = image.Height;
        var photos = new List<Rect>();
        foreach (var side in PhotoSearchSquares)
        {
            // Overlapping by a third, so no photo is cut in two by every square.
            for (double top = 0; top < height; top += side * 2 / 3)
            {
                for (double left = 0; left < width; left += side * 2 / 3)
                {
                    foreach (var photo in Pictures(new Rect(left, top, side, side), image))
                        if (!photos.Any(p => photo.Intersects(p))) photos.Add(photo);
                }
            }
        }
        // Each line with its box in the picture's pixels, from the top left.
        var placed = new List<(string Text, Rect Box)>();
        foreach (var line in lines)
            if (line.BoundingBox() is { } box) placed.Add((line.String, box.ScaledTo(new Size(width, height))));
        var result = new List<List<string>>();
        foreach (var photo in photos)
        {
            var belonging = placed.Where(p => photo.IsAvatar(p.Box)).ToList();
            // To the right of the photo, the top line is the name and the next may hold a
            // handle. Failing that, the line under the photo.
            var beside = belonging.Where(p => p.Box.MinX >= photo.MaxX).OrderBy(p => p.Box.MinY).Take(2).ToList();
            var under = belonging.Where(p => p.Box.MinY >= photo.MaxY).Take(1).ToList();
            result.Add((beside.Count == 0 ? under : beside).SelectMany(p => PrivateText.LeadingNames(p.Text)).ToList());
        }
        return result;
    }

    /// <summary>
    /// The profile pictures that belong to these names. A face is looked for only when
    /// there is a name to go with, and counts only when it is a small picture of its own
    /// right beside or above one: a face elsewhere may be what the capture is about.
    ///
    /// The user's own picture (<paramref name="person"/> null) often shows a second time with no name beside
    /// it, as in a page's top corner. Once it is known from beside the name, the same
    /// picture is hidden wherever else it shows.
    /// </summary>
    internal static List<HiddenArea> Avatars(IReadOnlyList<HiddenArea> names, Pixels pixels, bool? person = null)
    {
        if (names.Count == 0 || pixels.Image is not { } image) return [];
        double width = image.Width, height = image.Height;
        var found = new List<Rect>();
        foreach (var name in names)
        {
            var box = name.Rect.ScaledTo(new Size(width, height));
            // Where its picture would be: to its left and above it, or further along its row.
            var line = box.Height;
            Rect[] places =
            [
                new(box.MinX - line * 5, box.MinY - line * 5, line * 5 + box.Width, line * 7),
                new(box.MaxX, box.MinY - line * 2, line * 10, line * 5),
            ];
            foreach (var picture in places.SelectMany(place => Pictures(place, image)))
                if (picture.IsAvatar(box) && !found.Any(f => picture.Intersects(f))) found.Add(picture);
        }
        if (person is null && found.Count > 0)
        {
            var size = found.Max(f => f.Width);
            var known = found.ToList();
            // Overlapping squares over the whole picture, each small enough for a face that
            // size to be noticed, and overlapping enough that none is cut in two by every one.
            for (double top = 0; top < height; top += size * 4)
            {
                for (double left = 0; left < width; left += size * 4)
                {
                    foreach (var picture in Pictures(new Rect(left, top, size * 6, size * 6), image))
                        if (!found.Any(f => picture.Intersects(f)) && known.Any(k => SamePhoto(k, picture, image))) found.Add(picture);
                }
            }
        }
        return found.Select(f => new HiddenArea(f.SharesOf(new Size(width, height)), person: person, face: true)).ToList();
    }

    /// <summary>
    /// Two pictures that match this well are one photo shown at two sizes. Measured on
    /// three captures: copies of a photo scored 0.998 and up, different people 0.29 and
    /// down, and two different photos of the same person 0.47.
    /// </summary>
    const double SamePhotoMatch = 0.9;

    /// <summary>
    /// A ring or border round one copy makes its box a little larger, so each picture is
    /// also tried with this much trimmed off every side.
    /// </summary>
    static readonly double[] Trims = [0, 0.06, 0.12];

    const int SignatureSide = 16;

    /// <summary>True when two small pictures in the image are the same photo.</summary>
    static bool SamePhoto(Rect first, Rect second, PixelImage image)
    {
        var firsts = Trims.Select(t => Signature(first, t, image)).OfType<double[]>().ToList();
        var seconds = Trims.Select(t => Signature(second, t, image)).OfType<double[]>().ToList();
        return firsts.Any(one => seconds.Any(other => one.Zip(other).Sum(p => p.First * p.Second) > SamePhotoMatch));
    }

    /// <summary>
    /// A picture's colours as a list of numbers: shrunk to a few pixels a side, only the
    /// round middle kept, the average taken off and the length made one. Two such lists
    /// multiplied together give 1 for the same picture and near 0 for unrelated ones.
    /// </summary>
    static double[]? Signature(Rect picture, double trim, PixelImage image)
    {
        var side = SignatureSide;
        if (image.Cropping(picture.Inset(picture.Width * trim, picture.Height * trim)) is not { } crop) return null;
        var pixels = Scaling.Bytes(crop, side, side);
        var values = new List<double>();
        var middle = side / 2.0;
        for (var row = 0; row < side; row++)
        {
            for (var column = 0; column < side; column++)
            {
                double dx = column + 0.5 - middle, dy = row + 0.5 - middle;
                // The corners of a round photo's box show the page, not the photo.
                if (!(dx * dx + dy * dy <= middle * middle * 0.85)) continue;
                for (var channel = 0; channel < 3; channel++) values.Add(pixels[(row * side + column) * 4 + channel]);
            }
        }
        var average = values.Sum() / values.Count;
        var centered = values.Select(v => v - average).ToArray();
        var length = Math.Sqrt(centered.Sum(v => v * v));
        return length > 0 ? centered.Select(v => v / length).ToArray() : null;
    }

    /// <summary>
    /// The small pictures with a face in them inside one part of the image, in the image's
    /// pixels from its top left. A profile picture is a speck in a whole screen, too small
    /// for face detection to notice, so it is shown one part at a time.
    /// </summary>
    static List<Rect> Pictures(Rect part, PixelImage image)
    {
        part = part.Intersection(new Rect(0, 0, image.Width, image.Height)).Integral();
        if (part.IsEmpty || Faces is not { } finder || image.Cropping(part) is not { } close) return [];
        var result = new List<Rect>();
        foreach (var face in finder.Faces(close))
        {
            if (PictureMeasure.PictureBounds(face.Offset(part.MinX, part.MinY), image) is { } bounds) result.Add(bounds);
        }
        return result;
    }
}
