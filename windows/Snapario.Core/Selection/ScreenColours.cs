namespace Snapario.Core;

public static class ScreenColours
{
    /// <summary>
    /// This picture of a window alone, with the colours the screen showed for it. Glass takes its
    /// colour from what is behind it, so alone it comes out grey. The outline stays the window's
    /// own, and so does what the screen does not show: past its edge, and under <paramref name="covers"/>.
    /// </summary>
    /// <param name="screen">The whole display, which nothing shows through.</param>
    /// <param name="origin">The window's top left on the screen's picture.</param>
    /// <param name="covers">What lies in front of it there. Both count the screen's pixels from its top left.</param>
    public static PixelImage Coloured(this PixelImage window, PixelImage screen, Point origin, IEnumerable<Rect>? covers = null)
    {
        var bounds = window.Bounds;
        var pixels = (byte[])window.Pixels.Clone();
        var row = window.Width * 4;
        int left = (int)origin.X, top = (int)origin.Y;
        var shown = screen.Bounds.Offset(-left, -top).Intersection(bounds);
        if (shown.IsEmpty) return window;
        for (var y = (int)shown.MinY; y < (int)shown.MaxY; y++)
        {
            var from = ((y + top) * screen.Width + left) * 4;
            for (var i = y * row + (int)shown.MinX * 4; i < y * row + (int)shown.MaxX * 4; i += 4)
            {
                // Paints over what is there and keeps how see-through each pixel is.
                int alpha = pixels[i + 3], at = from + i - y * row;
                for (var c = 0; c < 3; c++) pixels[i + c] = (byte)((screen.Pixels[at + c] * alpha + 127) / 255);
            }
        }
        foreach (var cover in covers ?? [])
        {
            var kept = cover.Offset(-left, -top).Intersection(bounds);
            if (kept.IsEmpty) continue;
            for (var y = (int)kept.MinY; y < (int)kept.MaxY; y++)
                Buffer.BlockCopy(window.Pixels, y * row + (int)kept.MinX * 4, pixels, y * row + (int)kept.MinX * 4, (int)kept.Width * 4);
        }
        return new PixelImage(window.Width, window.Height, pixels);
    }
}
