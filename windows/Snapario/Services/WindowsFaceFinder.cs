using System.Runtime.InteropServices.WindowsRuntime;
using Snapario.Core;
using Windows.Graphics.Imaging;
using Windows.Media.FaceAnalysis;

namespace Snapario.Services;

/// <summary>
/// Finds faces with the detector Windows has built in. It overlooks small ones, and a profile
/// picture is small, so a small picture is shown to it larger.
/// </summary>
sealed class WindowsFaceFinder : IFaceFinder
{
    /// <summary>About how long the longer side is made, and at most how much larger that may be.</summary>
    const double Side = 1080, Most = 4;

    readonly Lazy<FaceDetector> detector = new(() => FaceDetector.CreateAsync().AsTask().GetAwaiter().GetResult());
    // One picture at a time: the detector is shared.
    readonly Lock gate = new();

    /// <summary>Null on a Windows without it, such as an N edition.</summary>
    public static WindowsFaceFinder? IfAvailable()
    {
        try { return FaceDetector.IsSupported ? new WindowsFaceFinder() : null; }
        catch (Exception e) { Trail.Note($"[faces] Windows has no face detector: {e.HResult}"); }
        return null;
    }

    public IReadOnlyList<Rect> Faces(PixelImage image)
    {
        var scale = Math.Clamp(Side / Math.Max(image.Width, image.Height), 1, Most);
        var shown = scale == 1 ? image : image.Resized((int)(image.Width * scale), (int)(image.Height * scale), Quality.High);
        double across = (double)image.Width / shown.Width, down = (double)image.Height / shown.Height;
        try
        {
            using var bitmap = Gray(shown);
            lock (gate)
            {
                return detector.Value.DetectFacesAsync(bitmap).AsTask().GetAwaiter().GetResult()
                    .Select(face => face.FaceBox)
                    .Select(box => new Rect(box.X * across, box.Y * down, box.Width * across, box.Height * down)).ToList();
            }
        }
        // As on the Mac, a part it cannot search has no face in it.
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or ArgumentException or InvalidOperationException)
        {
            Trail.Note($"[faces] Could not search a picture: {e.HResult}");
            return [];
        }
    }

    /// <summary>The detector takes only gray.</summary>
    static SoftwareBitmap Gray(PixelImage image)
    {
        var pixels = image.Pixels;
        var gray = new byte[image.Width * image.Height];
        for (var i = 0; i < gray.Length; i++)
            gray[i] = (byte)((pixels[i * 4] * 77 + pixels[i * 4 + 1] * 150 + pixels[i * 4 + 2] * 29) >> 8);
        return SoftwareBitmap.CreateCopyFromBuffer(gray.AsBuffer(), BitmapPixelFormat.Gray8, image.Width, image.Height, BitmapAlphaMode.Ignore);
    }
}
