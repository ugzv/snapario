using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// What can be hidden on its own: private details, or other people's names. The main hide button
/// is for the first. One value can also stand for both.
/// </summary>
[Flags]
public enum PrivacyLevel
{
    None = 0,
    Details = 1,
    People = 2,
}

public static class PrivacyLevels
{
    public static readonly PrivacyLevel[] Each = [PrivacyLevel.Details, PrivacyLevel.People];

    /// <summary>Swift's <c>contains</c> on an option set: every part of <paramref name="part"/> is in it.</summary>
    public static bool Contains(this PrivacyLevel level, PrivacyLevel part) => (level & part) == part;
}

/// <summary>A box on a picture that is covered up before the picture is handed out.</summary>
public record struct HiddenArea
{
    [JsonRequired]
    public Guid Id { get; set; }
    /// <summary>The box in shares of the picture.</summary>
    [JsonRequired]
    public double X { get; set; }
    [JsonRequired]
    public double Y { get; set; }
    [JsonRequired]
    public double Width { get; set; }
    [JsonRequired]
    public double Height { get; set; }
    /// <summary>
    /// Harmless text to show in place of what was there, such as "name@example.com". Without
    /// one, the box is pixelated.
    /// </summary>
    public string? StandIn { get; set; }
    /// <summary>True while the part is shown after all. The box is kept, so it can be hidden again.</summary>
    public bool? Off { get; set; }
    /// <summary>True for another person's name, which is a level of its own.</summary>
    public bool? Person { get; set; }
    /// <summary>
    /// True for the profile picture beside a hidden name. It is shown melted into a few soft
    /// patches of colour, and belongs to the same level as the name.
    /// </summary>
    public bool? Face { get; set; }
    /// <summary>True when it is gone altogether, with the background closed over it.</summary>
    public bool? Erased { get; set; }
    /// <summary>
    /// What was put in its place on the screen it was taken from. The picture alone can have too little
    /// round it to make that again.
    /// </summary>
    public PaintedPart? Painted { get; set; }

    [JsonIgnore]
    public readonly PrivacyLevel Level => Person == true ? PrivacyLevel.People : PrivacyLevel.Details;

    /// <summary>Found by Snapario, not drawn by hand.</summary>
    [JsonIgnore]
    public readonly bool WasFound => StandIn != null || Face == true;

    /// <summary>In shares of the picture.</summary>
    [JsonIgnore]
    public readonly Rect Rect => new(X, Y, Width, Height);

    /// <summary>
    /// The same area on a picture of only <paramref name="part"/>, which is in shares of this one. Null when it
    /// is not in there.
    /// </summary>
    public readonly HiddenArea? Inside(Rect part)
    {
        var here = Rect.Intersection(part);
        if (here.IsNull || here.Width <= part.Width * 0.001 || here.Height <= part.Height * 0.001) return null;
        var area = this with { Painted = null };
        (area.X, area.Y) = ((here.MinX - part.MinX) / part.Width, (here.MinY - part.MinY) / part.Height);
        (area.Width, area.Height) = (here.Width / part.Width, here.Height / part.Height);
        return area;
    }

    /// <summary>True when two boxes cover mostly the same spot, so the same detail is not hidden twice.</summary>
    public readonly bool Overlaps(HiddenArea other)
    {
        var shared = Rect.Intersection(other.Rect);
        if (shared.IsNull) return false;
        return shared.Width * shared.Height > 0.5 * Math.Min(Width * Height, other.Width * other.Height);
    }

    public HiddenArea(Rect rect, string? standIn = null, bool? off = null, bool? person = null, bool? face = null, bool? erased = null)
    {
        Id = Guid.NewGuid();
        (X, Y, Width, Height) = (rect.MinX, rect.MinY, rect.Width, rect.Height);
        StandIn = standIn;
        Off = off;
        Person = person;
        Face = face;
        Erased = erased;
    }
}

public static class HiddenAreas
{
    /// <summary>Of what a search found, the areas not on file here yet.</summary>
    public static HiddenArea[] New(this IEnumerable<HiddenArea> known, IEnumerable<HiddenArea> found)
    {
        var list = known.ToArray();
        return found.Where(area => !list.Any(k => k.Overlaps(area))).ToArray();
    }

    /// <summary>
    /// The list once <paramref name="level"/> has been searched again: what an earlier search found
    /// there gives way to <paramref name="found"/>, covered when anything at that level was. Boxes
    /// drawn by hand stay.
    /// </summary>
    public static HiddenArea[] SearchedAgain(this IReadOnlyList<HiddenArea> areas, PrivacyLevel level, IEnumerable<HiddenArea> found)
    {
        var outdated = areas.At(level, onlyFound: true).Select(a => a.Id).ToHashSet();
        var kept = areas.Where(a => !outdated.Contains(a.Id)).ToArray();
        var fresh = kept.New(found);
        return [.. kept, .. fresh.Switching(fresh, off: areas.At(level).Covered().Length == 0)];
    }

    /// <summary>
    /// The list with all of <paramref name="box"/> covered, in shares of the picture. When it lies
    /// inside details already found, those are covered, which hides at least as much.
    /// </summary>
    public static HiddenArea[] Covering(this IReadOnlyList<HiddenArea> areas, Rect box, bool erasing = false)
    {
        var around = areas.Where(a => a.WasFound && a.Rect.Contains(box)).ToArray();
        return around.Length == 0 || erasing ? [.. areas, new HiddenArea(box, erased: erasing ? true : null)] : areas.Switching(around, off: false);
    }

    /// <summary>The areas that are covered right now.</summary>
    public static HiddenArea[] Covered(this IEnumerable<HiddenArea> areas) => areas.Where(a => a.Off != true).ToArray();

    /// <summary>
    /// What one hide button is about: the areas of its level, with <paramref name="onlyFound"/> without those
    /// drawn by hand.
    /// </summary>
    public static HiddenArea[] At(this IEnumerable<HiddenArea> areas, PrivacyLevel level, bool onlyFound = false) =>
        areas.Where(a => level.Contains(a.Level) && (a.WasFound || !onlyFound)).ToArray();

    /// <summary>The same list with all of <paramref name="some"/> switched on or off.</summary>
    public static HiddenArea[] Switching(this IEnumerable<HiddenArea> areas, IEnumerable<HiddenArea> some, bool off)
    {
        var ids = some.Select(a => a.Id).ToHashSet();
        return areas.Select(area =>
        {
            if (!ids.Contains(area.Id)) return area;
            area.Off = off ? true : null;
            return area;
        }).ToArray();
    }
}
