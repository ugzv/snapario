using System.Buffers.Binary;
using System.Text;

namespace Snapario.Core.Tests;

/// A recording rewritten with wrong places for its pictures would not play, and the original is gone.
public class QuickStartTests
{
    static byte[] Number(long value, int width)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        return bytes[(8 - width)..];
    }

    static byte[] Box(string type, params byte[][] parts)
    {
        var inside = parts.SelectMany(p => p).ToArray();
        return [.. Number(inside.Length + 8, 4), .. Encoding.ASCII.GetBytes(type), .. inside];
    }

    static byte[] Index(string kind, params long[] places) =>
        Box("moov", Box("mvhd", new byte[20]), Box("trak", Box("mdia", Box("minf", Box("stbl",
            Box(kind, [.. new byte[4], .. Number(places.Length, 4), .. places.SelectMany(p => Number(p, kind == "stco" ? 4 : 8))]))))));

    static byte[] Run(byte[] file, bool expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"quick-{Guid.NewGuid():N}.mp4");
        try
        {
            File.WriteAllBytes(path, file);
            Assert.Equal(expected, QuickStart.Apply(path));
            Assert.False(File.Exists(path + ".tmp"));
            return File.ReadAllBytes(path);
        }
        finally { File.Delete(path); }
    }

    static readonly byte[] Head = Box("ftyp", Encoding.ASCII.GetBytes("mp42"));
    static readonly byte[] Pictures = Box("mdat", Encoding.ASCII.GetBytes("FIRSTsecond"));

    [Theory]
    [InlineData("stco", 4)]
    [InlineData("co64", 8)]
    public void TheIndexMovesToTheFrontAndStillPointsAtTheSamePictures(string kind, int width)
    {
        long first = Head.Length + 8, second = first + 5;
        var made = Run([.. Head, .. Pictures, .. Index(kind, first, second), .. Box("free", new byte[3])], expected: true);
        var text = Encoding.Latin1.GetString(made);
        Assert.True(text.IndexOf("moov", StringComparison.Ordinal) < text.IndexOf("mdat", StringComparison.Ordinal));
        var places = made.AsSpan(text.IndexOf(kind, StringComparison.Ordinal) + 12);
        int Place(ReadOnlySpan<byte> at) => (int)(width == 4 ? BinaryPrimitives.ReadUInt32BigEndian(at) : BinaryPrimitives.ReadInt64BigEndian(at));
        Assert.Equal("FIRST", text.Substring(Place(places), 5));
        Assert.Equal("second", text.Substring(Place(places[width..]), 6));
        // A second time changes nothing.
        Assert.Equal(made, Run(made, expected: true));
    }

    [Fact]
    public void AFileItDoesNotUnderstandIsLeftAsItWas()
    {
        var cut = Index("stco", 24)[..^2];
        byte[][] files =
        [
            [.. Head, .. Pictures],
            [.. Head, .. Pictures, .. cut],
            [.. Head, .. Pictures, .. Index("stco", 24), .. Box("moof", new byte[8])],
            [.. Head, .. Pictures, .. Box("moov", Box("cmov", new byte[8]))],
            [1, 2, 3],
        ];
        foreach (var file in files) Assert.Equal(file, Run(file, expected: false));
    }
}
