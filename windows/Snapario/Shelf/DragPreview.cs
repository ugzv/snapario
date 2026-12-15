using System.Runtime.InteropServices.WindowsRuntime;
using SkiaSharp;
using Snapario.Core;
using Windows.Graphics.Imaging;

namespace Snapario.Shelf;

/// <summary>
/// The picture that goes with the pointer while items are dragged out: each thumbnail drawn the
/// way the shelf shows it, the same part of the picture with the corners rounded. Several make a pile.
/// </summary>
static class DragPreview
{
    const double Corner = 7;
    /// <summary>How far each picture behind the first peeks out, in points.</summary>
    const double Peek = 6;
    const int Behind = 3;

    /// <param name="press">Where the press was, in the row's drag layer, so the picture starts where it was lifted.</param>
    public static (SoftwareBitmap Image, Windows.Foundation.Point Anchor)? Make(IReadOnlyList<ShelfItem> items, SetRow row, Windows.Foundation.Point press)
    {
        if (items.Count == 0) return null;
        var scale = Math.Max(Ui.Scale, 1);
        var shown = items.Take(Behind + 1).ToList();
        // Each preview starts on top of its own thumbnail, so it lifts from where it sits.
        var sizes = shown.Select(i => row.CellSize(i.Id) ?? new Windows.Foundation.Size(SetRow.FallbackSize, SetRow.FallbackSize)).ToList();
        var width = sizes[0].Width + Peek * (shown.Count - 1);
        var height = sizes[0].Height + Peek * (shown.Count - 1);
        var image = PixelImage.Draw((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), canvas =>
        {
            canvas.Scale((float)scale);
            for (var k = shown.Count - 1; k >= 0; k--)
                Tile(canvas, shown[k], sizes[k], Peek * k, Peek * k, scale);
        });
        var anchor = new Windows.Foundation.Point(sizes[0].Width / 2, sizes[0].Height / 2);
        if (row.CellFrameInSurface(shown[0].Id) is Rect frame && frame.Contains(new Point(press.X, press.Y)))
            anchor = new Windows.Foundation.Point(press.X - frame.X, press.Y - frame.Y);
        return (Bitmaps.Software(image), new Windows.Foundation.Point(anchor.X * scale, anchor.Y * scale));
    }

    static void Tile(SKCanvas canvas, ShelfItem item, Windows.Foundation.Size cell, double x, double y, double scale)
    {
        var size = new Size(cell.Width, cell.Height);
        canvas.Save();
        canvas.ClipRoundRect(new SKRoundRect(new SKRect((float)x, (float)y, (float)(x + size.Width), (float)(y + size.Height)), (float)Corner, (float)Corner), antialias: true);
        using var fill = new SKPaint { Color = new SKColor(140, 140, 140, 70), IsAntialias = true };
        canvas.DrawRect((float)x, (float)y, (float)size.Width, (float)size.Height, fill);
        if (ThumbnailCache.Shared.Cached(item.Url, item.Covered) is Made made)
        {
            var frame = made.IsIcon ? Cells.IconFrame(size) : Cells.Frame(new CellShape(made.Aspect, item.TrueSize(scale)), size);
            using var picture = made.Pixels.ToSkImage();
            var sampling = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
            canvas.DrawImage(picture, new SKRect((float)(x + frame.X), (float)(y + frame.Y), (float)(x + frame.MaxX), (float)(y + frame.MaxY)), sampling);
        }
        canvas.Restore();
    }
}
