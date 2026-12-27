using System.Text.Json.Serialization;

namespace Snapario.Core;

/// <summary>
/// The part of a picture that was painted where something vanished, kept with the picture. The box is in
/// shares of the picture, and <paramref name="Picture"/> is a PNG or JPEG as text.
/// </summary>
public sealed record PaintedPart(double X, double Y, double Width, double Height, string Picture)
{
    [JsonIgnore]
    public Rect Rect => new(X, Y, Width, Height);

    /// <summary>
    /// What of <paramref name="image"/>, at <paramref name="rect"/>, lies in <paramref name="place"/>, both in
    /// pixels of the screen it was made on.
    /// </summary>
    public static PaintedPart? Of(PixelImage image, Rect rect, Rect place)
    {
        var here = rect.Intersection(place);
        if (here.IsNull || here.Width < 1 || here.Height < 1 || image.Cropping(here.Offset(-rect.MinX, -rect.MinY)) is not { } part) return null;
        // Flat colours are small and exact as a PNG. A photo would be large.
        if (part.Encoded(ImageFormat.Png) is not { } data) return null;
        if (data.Length > 48_000) data = part.Encoded(ImageFormat.Jpeg) ?? data;
        var share = here.Offset(-place.MinX, -place.MinY).SharesOf(place.Size);
        return new PaintedPart(share.MinX, share.MinY, share.Width, share.Height, Convert.ToBase64String(data));
    }

    public PixelImage? Image()
    {
        try { return PixelImage.Decode(Convert.FromBase64String(Picture)); }
        catch (FormatException) { return null; }
    }
}
