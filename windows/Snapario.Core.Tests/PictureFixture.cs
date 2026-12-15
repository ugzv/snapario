using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>A folder that goes away with the test, and the pictures and items made in it.</summary>
internal sealed class PictureFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "snapario-picture-" + Guid.NewGuid().ToString("N"));

    public PictureFolder() => Directory.CreateDirectory(Path);

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    /// <summary>A capture of the picture, saved in the folder, the way Snapario's own shortcut leaves one.</summary>
    public ShelfItem Item(PixelImage image, string name = "shot", ShelfItem.Sources source = ShelfItem.Sources.Snapario)
    {
        var file = Combine(name + ".png");
        Assert.True(image.WritePng(file));
        var item = new ShelfItem(file, ShelfItem.Kinds.Image, source, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), "Safari", image.Width, image.Height, ownsFile: true);
        item.Title = "Orders";
        return item;
    }

    /// <summary>A picture kept in the style library under its ID, as the store keeps it.</summary>
    public Guid Asset(PixelImage image)
    {
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Combine("Assets"));
        Assert.True(image.WritePng(Combine("Assets", id.ToString().ToUpperInvariant() + ".png")));
        return id;
    }

    public string Assets => Combine("Assets");

    public void Dispose()
    {
        try { Directory.Delete(Path, true); } catch (IOException) { }
    }
}

internal static class Pictures
{
    /// <summary>A flat picture of one colour.</summary>
    public static PixelImage Flat(int width, int height, SKColor color) =>
        PixelImage.Draw(width, height, c => c.Clear(color));

    /// <summary>Photo-like noise, so no one colour is behind it.</summary>
    public static PixelImage Noise(int width, int height)
    {
        var random = new Random(3);
        var bytes = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            bytes[i * 4] = (byte)random.Next(256);
            bytes[i * 4 + 1] = (byte)random.Next(256);
            bytes[i * 4 + 2] = (byte)random.Next(256);
            bytes[i * 4 + 3] = 255;
        }
        return new PixelImage(width, height, bytes);
    }

    public static SKColor At(PixelImage image, int x, int y)
    {
        var i = (y * image.Width + x) * 4;
        return new SKColor(image.Pixels[i], image.Pixels[i + 1], image.Pixels[i + 2], image.Pixels[i + 3]);
    }

    /// <summary>True when every pixel outside the box (with a margin) is the same in both.</summary>
    public static bool SameOutside(PixelImage a, PixelImage b, Rect box, int margin = 0)
    {
        if (a.Width != b.Width || a.Height != b.Height) return false;
        var inside = box.Inset(-margin, -margin);
        for (var y = 0; y < a.Height; y++)
            for (var x = 0; x < a.Width; x++)
                if (!inside.Contains(new Point(x, y)) && At(a, x, y) != At(b, x, y)) return false;
        return true;
    }

    /// <summary>Counts the pixels in a box that differ between two pictures.</summary>
    public static int Differing(PixelImage a, PixelImage b, Rect box)
    {
        var count = 0;
        for (var y = (int)box.MinY; y < (int)box.MaxY; y++)
            for (var x = (int)box.MinX; x < (int)box.MaxX; x++)
                if (At(a, x, y) != At(b, x, y)) count++;
        return count;
    }
}
