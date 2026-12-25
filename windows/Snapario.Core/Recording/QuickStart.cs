using System.Buffers.Binary;
using System.Text;

namespace Snapario.Core;

/// <summary>
/// Windows writes an MP4's index after its pictures, so a browser or a chat has to fetch the whole
/// file before it can play. This moves the index to the front, as the Mac's exporter does.
/// </summary>
public static class QuickStart
{
    readonly record struct Box(string Type, long Start, long Size, int Header)
    {
        public long End => Start + Size;
    }

    /// <summary>
    /// True when the index is in front, moved there or not. A file this does not understand, or
    /// cannot write again, is left as it was: it plays all the same.
    /// </summary>
    public static bool Apply(string path)
    {
        var temp = path + ".tmp";
        try
        {
            using (var source = File.OpenRead(path))
            {
                if (TopBoxes(source) is not { } boxes) return false;
                var pictures = boxes.FindIndex(b => b.Type == "mdat");
                var at = boxes.FindIndex(b => b.Type == "moov");
                // Pieces with an index each say where they are in another way.
                if (pictures < 0 || at < 0 || boxes.Any(b => b.Type == "moof")) return false;
                if (at < pictures) return true;
                var index = boxes[at];
                var front = boxes[pictures].Start;
                if (index.Size > 64 << 20) return false;
                var bytes = new byte[index.Size];
                source.Position = index.Start;
                source.ReadExactly(bytes);
                // What stood between the two moves back by the index's length. The rest stays put.
                if (!Shift(bytes, index.Header, bytes.Length, offset => offset >= front && offset < index.Start ? offset + index.Size : offset)) return false;
                using var made = File.Create(temp);
                Copy(source, made, 0, front);
                made.Write(bytes);
                Copy(source, made, front, index.Start);
                Copy(source, made, index.End, source.Length);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }

    static void Copy(Stream from, Stream to, long start, long end)
    {
        from.Position = start;
        var buffer = new byte[1 << 20];
        for (var left = end - start; left > 0;)
        {
            var count = from.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
            if (count == 0) throw new EndOfStreamException();
            to.Write(buffer, 0, count);
            left -= count;
        }
    }

    static List<Box>? TopBoxes(Stream file)
    {
        var boxes = new List<Box>();
        var header = new byte[16];
        for (long at = 0; at < file.Length;)
        {
            file.Position = at;
            var count = file.ReadAtLeast(header, 16, throwOnEndOfStream: false);
            if (Read(header.AsSpan(0, count), at, file.Length) is not { } box) return null;
            boxes.Add(box);
            at = box.End;
        }
        return boxes;
    }

    /// <summary>A box from its first bytes: its size, its type, and a longer size when it needs one. Null when it does not fit.</summary>
    static Box? Read(ReadOnlySpan<byte> bytes, long start, long end)
    {
        if (bytes.Length < 8) return null;
        long size = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        var header = 8;
        if (size == 1)
        {
            if (bytes.Length < 16) return null;
            size = BinaryPrimitives.ReadInt64BigEndian(bytes[8..]);
            header = 16;
        }
        // To the end of the file.
        else if (size == 0) size = end - start;
        return size < header || size > end - start ? null : new Box(Encoding.Latin1.GetString(bytes[4..8]), start, size, header);
    }

    /// <summary>Changes every place the index gives for a piece of the pictures. False when it can't be done.</summary>
    static bool Shift(byte[] index, int from, int to, Func<long, long> moved)
    {
        for (var at = from; at < to;)
        {
            if (Read(index.AsSpan(at, to - at), at, to) is not { } box) return false;
            int inside = at + box.Header, end = (int)box.End;
            switch (box.Type)
            {
                case "cmov":
                    return false;
                case "trak" or "mdia" or "minf" or "stbl":
                    if (!Shift(index, inside, end, moved)) return false;
                    break;
                case "stco" or "co64":
                    var width = box.Type == "stco" ? 4 : 8;
                    if (end - inside < 8) return false;
                    var count = BinaryPrimitives.ReadUInt32BigEndian(index.AsSpan(inside + 4));
                    if (count > (end - inside - 8) / width) return false;
                    for (var place = inside + 8; count > 0; count--, place += width)
                    {
                        var entry = index.AsSpan(place, width);
                        var offset = moved(width == 4 ? BinaryPrimitives.ReadUInt32BigEndian(entry) : BinaryPrimitives.ReadInt64BigEndian(entry));
                        if (width == 8) BinaryPrimitives.WriteInt64BigEndian(entry, offset);
                        else if (offset > uint.MaxValue) return false;
                        else BinaryPrimitives.WriteUInt32BigEndian(entry, (uint)offset);
                    }
                    break;
            }
            at = end;
        }
        return true;
    }
}
