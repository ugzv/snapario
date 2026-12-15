namespace Snapario.Core;

/// <summary>
/// Finds faces in a picture. The Mac app uses Vision for this; the Windows app fills
/// <see cref="PrivateDetails.Faces"/>. Without one, no face is found and no profile picture is hidden.
/// </summary>
public interface IFaceFinder
{
    /// <summary>The boxes of the faces in the picture, in its pixels from the top left.</summary>
    IReadOnlyList<Rect> Faces(PixelImage image);
}
