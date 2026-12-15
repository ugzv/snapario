using System.Runtime.InteropServices.WindowsRuntime;
using Snapario.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Snapario.Services;

/// <summary>
/// Reads writing with the text reader Windows has built in, in the languages the person set up.
/// It reads small writing poorly, so a picture taken at 100% scale is read at twice its size.
/// </summary>
sealed class WindowsTextReader : ITextReader
{
    readonly OcrEngine? engine = OcrEngine.TryCreateFromUserProfileLanguages();

    public bool IsReady => engine is not null;

    public IReadOnlyList<TextLine> Read(PixelImage image)
    {
        if (engine is null) return [];
        var limit = (int)OcrEngine.MaxImageDimension;
        var longest = Math.Max(image.Width, image.Height);
        // Twice the size while it fits, and never past the reader's limit.
        var scale = longest * 2 <= Math.Min(limit, 4000) ? 2.0 : Math.Min(1.0, (double)limit / longest);
        var source = scale == 1 ? image : image.Resized((int)(image.Width * scale), (int)(image.Height * scale), Quality.High);
        using var bitmap = ToSoftwareBitmap(source);
        OcrResult result;
        try { result = engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult(); }
        catch (Exception) { return []; }
        double w = source.Width, h = source.Height;
        return result.Lines
            .Select(line => new TextLine(line.Words
                .Select(word => new TextWord(word.Text,
                    new Rect(word.BoundingRect.X / w, word.BoundingRect.Y / h, word.BoundingRect.Width / w, word.BoundingRect.Height / h)))
                .ToList()))
            .Where(line => line.Words.Count > 0)
            .ToList();
    }

    /// <summary>The pixels as Windows' imaging wants them: blue, green, red, alpha.</summary>
    static SoftwareBitmap ToSoftwareBitmap(PixelImage image)
    {
        var bgra = (byte[])image.Pixels.Clone();
        for (var i = 0; i < bgra.Length; i += 4) (bgra[i], bgra[i + 2]) = (bgra[i + 2], bgra[i]);
        return SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Premultiplied);
    }
}
