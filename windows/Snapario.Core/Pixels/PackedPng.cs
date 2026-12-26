using System.Buffers.Binary;
using System.IO.Compression;

namespace Snapario.Core;

/// <summary>
/// Writes a PNG again so it takes less room, with every pixel, its colour profile and its density as
/// they were. A capture is saved fast and loosely, as somebody is waiting to paste it. This takes
/// longer, so it is done to the file afterwards.
/// </summary>
public static class PackedPng
{
    static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>
    /// The same picture in fewer bytes, or null when it can't be made smaller or is of a kind this
    /// leaves alone: anything but 8 bits a channel in colour.
    /// </summary>
    public static byte[]? Pack(byte[] png)
    {
        if (Read(png) is not { } file || Rows(file) is not { } pixels) return null;
        // Photos and soft blends pack best as what each row adds to the ones round it. Pages, text and
        // a repeated pattern do best as they are. No rule of thumb tells them apart as well as trying.
        var body = Deflated(file, pixels, everyFilter: true, level: 6);
        if (Deflated(file, pixels, everyFilter: false, level: 9) is var other && other.Length < body.Length) body = other;
        var packed = Written(file, body);
        // It may take the place of the only copy, so it is read back first.
        return packed.Length < png.Length && Read(packed) is { } again && Rows(again) is { } same && same.AsSpan().SequenceEqual(pixels)
            ? packed : null;
    }

    /// <summary>
    /// Packs a file where it lies, by way of <paramref name="scratch"/>, a folder on the same disk. A file
    /// that is in use or has been deleted meanwhile is left so, and its dates stay as they were.
    /// </summary>
    public static bool Pack(string path, string scratch)
    {
        try { return File.ReadAllBytes(path) is var png && Pack(png) is { } packed && Replace(path, png, packed, scratch); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// A picture's file, also in the moment a smaller one takes its place. Windows then refuses anyone
    /// who does not allow for the file being moved, as <see cref="File.ReadAllBytes(string)"/> doesn't.
    /// </summary>
    internal static byte[] Bytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    /// <summary>Only while the file still holds what was packed: another picture may have taken its name since.</summary>
    internal static bool Replace(string path, byte[] png, byte[] packed, string scratch)
    {
        var made = Path.Combine(scratch, $"{Guid.NewGuid():N}.png");
        try
        {
            Directory.CreateDirectory(scratch);
            File.WriteAllBytes(made, packed);
            File.SetCreationTimeUtc(made, File.GetCreationTimeUtc(path));
            File.SetLastWriteTimeUtc(made, File.GetLastWriteTimeUtc(path));
            if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(png)) return false;
            // In one step. File.Replace takes two, and in between a new capture can take the free name.
            File.Move(made, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
        finally
        {
            try { File.Delete(made); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>The parts a PNG is made of. <c>Before</c> and <c>After</c> are whole chunks on either side of the pixels.</summary>
    sealed record Parts(int Width, int Height, int Channels, byte[] Before, byte[] Pixels, byte[] After);

    static Parts? Read(byte[] png)
    {
        if (png.Length <= 45 || !png.AsSpan(0, 8).SequenceEqual(Signature)) return null;
        int width = 0, height = 0, channels = 0;
        using MemoryStream before = new(), pixels = new(), after = new();
        for (var at = 8; at + 12 <= png.Length;)
        {
            var length = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
            if (length > png.Length - at - 12) return null;
            var body = png.AsSpan(at + 8, (int)length);
            switch (System.Text.Encoding.ASCII.GetString(png, at + 4, 4))
            {
                case "IHDR":
                    // 8 bits a channel, with or without alpha, and not interlaced.
                    if (length != 13 || body[8] != 8 || body[9] is not (2 or 6) || body[12] != 0) return null;
                    (width, height) = (BinaryPrimitives.ReadInt32BigEndian(body), BinaryPrimitives.ReadInt32BigEndian(body[4..]));
                    channels = body[9] == 6 ? 4 : 3;
                    break;
                case "IDAT": pixels.Write(body); break;
                case "IEND":
                    return width > 0 && height > 0 && height * ((long)width * channels + 1) < Array.MaxLength
                        ? new Parts(width, height, channels, before.ToArray(), pixels.ToArray(), after.ToArray()) : null;
                // More than one picture, or one colour that stands for clear.
                case "acTL" or "tRNS": return null;
                // Where Apple's reader finds the rows, which move.
                case "iDOT": break;
                default: (pixels.Length == 0 ? before : after).Write(png.AsSpan(at, (int)length + 12)); break;
            }
            at += (int)length + 12;
        }
        return null;
    }

    static byte[] Written(Parts file, byte[] body)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, file.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), file.Height);
        (header[8], header[9]) = (8, (byte)(file.Channels == 4 ? 6 : 2));
        using var png = new MemoryStream();
        png.Write(Signature);
        Density.WriteChunk(png, "IHDR", header);
        png.Write(file.Before);
        Density.WriteChunk(png, "IDAT", body);
        png.Write(file.After);
        Density.WriteChunk(png, "IEND", []);
        return png.ToArray();
    }

    /// <summary>A picture's plain bytes, row after row.</summary>
    static byte[]? Rows(Parts file)
    {
        int line = file.Width * file.Channels, step = file.Channels;
        var raw = new byte[file.Height * (line + 1)];
        try
        {
            using var stream = new ZLibStream(new MemoryStream(file.Pixels), CompressionMode.Decompress);
            stream.ReadExactly(raw);
        }
        catch (Exception e) when (e is InvalidDataException or EndOfStreamException) { return null; }
        var pixels = new byte[file.Height * line];
        for (var y = 0; y < file.Height; y++)
        {
            int from = y * (line + 1), to = y * line;
            var filter = raw[from];
            if (filter > 4) return null;
            for (var x = 0; x < line; x++) pixels[to + x] = (byte)(raw[from + 1 + x] + Guess(filter, pixels, to + x, x >= step ? step : 0, y > 0 ? line : 0));
        }
        return pixels;
    }

    /// <summary>
    /// How a PNG guesses a byte from the ones to its left and above, to store only what is left over.
    /// <paramref name="step"/> and <paramref name="line"/> are how far back those are, or 0 at an edge.
    /// </summary>
    static int Guess(int filter, byte[] pixels, int at, int step, int line)
    {
        if (filter == 0) return 0;
        int left = step > 0 ? pixels[at - step] : 0, up = line > 0 ? pixels[at - line] : 0;
        if (filter < 4) return filter switch { 1 => left, 2 => up, _ => (left + up) / 2 };
        var corner = step > 0 && line > 0 ? pixels[at - line - step] : 0;
        int toLeft = Math.Abs(up - corner), toUp = Math.Abs(left - corner), toCorner = Math.Abs(left + up - 2 * corner);
        return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner;
    }

    /// <summary>The rows packed, each as it is or by the filter that leaves the least of it.</summary>
    static byte[] Deflated(Parts file, byte[] pixels, bool everyFilter, int level)
    {
        int line = file.Width * file.Channels, step = file.Channels;
        byte[] best = new byte[line + 1], tried = new byte[line + 1];
        using var packed = new MemoryStream();
        using (var stream = new ZLibStream(packed, new ZLibCompressionOptions { CompressionLevel = level }, leaveOpen: true))
        {
            for (var y = 0; y < file.Height; y++)
            {
                var row = y * line;
                var least = long.MaxValue;
                for (var filter = 0; filter < (everyFilter ? 5 : 1); filter++)
                {
                    tried[0] = (byte)filter;
                    long cost = 0;
                    for (var x = 0; x < line; x++)
                    {
                        var rest = (byte)(pixels[row + x] - Guess(filter, pixels, row + x, x >= step ? step : 0, y > 0 ? line : 0));
                        tried[x + 1] = rest;
                        cost += rest < 128 ? rest : 256 - rest;
                    }
                    if (cost >= least) continue;
                    least = cost;
                    (best, tried) = (tried, best);
                }
                stream.Write(best);
            }
        }
        return packed.ToArray();
    }
}
