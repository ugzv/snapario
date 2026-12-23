using Snapario.Core;
using Windows.Media.Editing;
using Windows.Storage;

namespace Snapario.Services;

/// <summary>
/// The moments of a recording worth looking at, saved as pictures. An agent cannot watch a
/// video, and most frames of a screen recording repeat the one before.
/// </summary>
sealed class VideoFrames : IKeyFrames
{
    const int Most = 8;
    /// <summary>A recording is sampled this often, and no more than this many times.</summary>
    const double Step = 0.25;
    const int Samples = 80;
    const int MaxSide = 1600;
    /// <summary>A sample is a new moment when this share of it has changed.</summary>
    const double ChangedShare = 0.004;

    public async Task<IReadOnlyList<KeyFrame>> Write(string video, string folder)
    {
        MediaClip clip;
        try { clip = await MediaClip.CreateFromFileAsync(await StorageFile.GetFileFromPathAsync(video)); }
        catch (Exception) { return []; }
        var length = clip.OriginalDuration.TotalSeconds;
        if (length <= 0) return [];
        var composition = new MediaComposition();
        composition.Clips.Add(clip);
        var encoding = clip.GetVideoEncodingProperties();
        double w = encoding.Width, h = encoding.Height;
        var scale = Math.Min(1, MaxSide / Math.Max(Math.Max(w, h), 1));
        int width = Math.Max(1, (int)(w * scale)), height = Math.Max(1, (int)(h * scale));

        var count = Math.Min((int)(length / Step) + 1, Samples);
        async Task<PixelImage?> At(double seconds)
        {
            try
            {
                using var stream = await composition.GetThumbnailAsync(TimeSpan.FromSeconds(seconds), width, height, VideoFramePrecision.NearestFrame);
                var bytes = new byte[stream.Size];
                using (var reader = new Windows.Storage.Streams.DataReader(stream))
                {
                    await reader.LoadAsync((uint)stream.Size);
                    reader.ReadBytes(bytes);
                }
                return PixelImage.Decode(bytes);
            }
            catch (Exception) { return null; }
        }
        // Only what they look like is kept: this many full pictures would take half a gigabyte.
        var taken = new List<(double Seconds, byte[] Look)>();
        for (var i = 0; i < count; i++)
        {
            var seconds = length * i / count;
            if (await At(seconds) is PixelImage image) taken.Add((seconds, Look(image)));
        }
        var chosen = Moments.WorthShowing(taken.Count, Most, (last, sample) =>
        {
            var a = taken[last].Look;
            var b = taken[sample].Look;
            var changed = 0;
            for (var p = 0; p < a.Length; p++) if (Math.Abs(a[p] - b[p]) > 24) changed++;
            return changed > b.Length * ChangedShare;
        });
        Directory.CreateDirectory(folder);
        var frames = new List<KeyFrame>();
        foreach (var (number, index) in chosen.Select((index, number) => (number, index)))
        {
            var file = Path.Combine(folder, $"Frame {number + 1}.png");
            if (await At(taken[index].Seconds) is PixelImage image && image.WritePng(file)) frames.Add(new KeyFrame(taken[index].Seconds, file));
        }
        KeyFrames.Write(folder, frames);
        return frames;
    }

    /// <summary>A small grey copy of a frame, enough to tell whether the screen changed.</summary>
    static byte[] Look(PixelImage image)
    {
        var small = image.RgbaBytes(128, 80);
        var look = new byte[128 * 80];
        for (var i = 0; i < look.Length; i++)
            look[i] = (byte)((small[i * 4] * 299 + small[i * 4 + 1] * 587 + small[i * 4 + 2] * 114) / 1000);
        return look;
    }
}
