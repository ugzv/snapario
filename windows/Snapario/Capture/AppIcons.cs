using SkiaSharp;
using Snapario.Shelf;

namespace Snapario.Capture;

/// <summary>The icon beside a window's name in the picker. Use from the UI thread.</summary>
static class AppIcons
{
    static readonly Dictionary<string, SKImage?> cache = new(StringComparer.OrdinalIgnoreCase);

    public static SKImage? Of(string? path, Action redraw)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (cache.TryGetValue(path, out var known)) return known;
        // The shell can be slow. Draw the name alone until its icon is ready.
        cache[path] = null;
        _ = Load();
        return null;

        async Task Load()
        {
            if (await Task.Run(() => Bitmaps.OfFile(path, 64)) is not { } found) return;
            cache[path] = found.Image.ToSkImage();
            redraw();
        }
    }
}
