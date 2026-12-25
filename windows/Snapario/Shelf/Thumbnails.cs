using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using SkiaSharp;
using Snapario.Core;
using Windows.Graphics.Imaging;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Storage.Streams;

namespace Snapario.Shelf;

/// <summary>Turning pictures into what XAML draws, and asking Windows for the pictures of files.</summary>
static class Bitmaps
{
    /// <summary>A picture XAML can draw. Use it from the UI thread.</summary>
    public static WriteableBitmap From(PixelImage image)
    {
        var bitmap = new WriteableBitmap(image.Width, image.Height);
        Update(bitmap, image.CopyBgra);
        return bitmap;
    }

    /// <summary>Fill the WinUI buffer while its stream keeps the pixels alive.</summary>
    public static unsafe void Update(WriteableBitmap bitmap, Action<Span<byte>> fill)
    {
        var length = checked(bitmap.PixelWidth * bitmap.PixelHeight * 4);
        using var stream = bitmap.PixelBuffer.AsStream();
        if (stream is UnmanagedMemoryStream memory && memory.Length - memory.Position >= length)
            fill(new Span<byte>(memory.PositionPointer, length));
        else
        {
            // A projected stream can hide its backing memory.
            var bytes = new byte[length];
            fill(bytes);
            stream.Write(bytes);
        }
        bitmap.Invalidate();
    }

    /// <summary>A picture for the drag preview, which Windows takes as a software bitmap.</summary>
    public static SoftwareBitmap Software(PixelImage image)
    {
        var bgra = GC.AllocateUninitializedArray<byte>(image.Pixels.Length);
        image.CopyBgra(bgra);
        return SoftwareBitmap.CreateCopyFromBuffer(bgra.AsBuffer(), BitmapPixelFormat.Bgra8, image.Width, image.Height, BitmapAlphaMode.Premultiplied);
    }

    /// <summary>
    /// What Windows draws for a file: a thumbnail of its contents, such as a video's first frame
    /// or a document's first page, or else its icon. Null when it can say neither.
    /// </summary>
    public static async Task<(PixelImage Image, bool IsIcon)?> OfFile(string path, int side, bool video = false)
    {
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            using var thumbnail = await file.GetThumbnailAsync(ThumbnailMode.SingleItem, (uint)Math.Max(side, 16), ThumbnailOptions.ResizeThumbnail);
            // Some PCs return an MP4 file icon even for a recording we just made.
            if (video && (thumbnail is null || thumbnail.Size == 0 || thumbnail.Type == ThumbnailType.Icon))
            {
                try
                {
                    var clip = await MediaClip.CreateFromFileAsync(file);
                    var encoding = clip.GetVideoEncodingProperties();
                    var scale = Math.Min(1, (double)side / Math.Max(1, Math.Max(encoding.Width, encoding.Height)));
                    var composition = new MediaComposition();
                    composition.Clips.Add(clip);
                    using var frame = await composition.GetThumbnailAsync(TimeSpan.Zero,
                        Math.Max(1, (int)(encoding.Width * scale)), Math.Max(1, (int)(encoding.Height * scale)),
                        VideoFramePrecision.NearestFrame);
                    return (await Decode(frame), false);
                }
                catch (Exception) { /* Keep the shell icon if there is no decoder for the video. */ }
            }
            if (thumbnail is null || thumbnail.Size == 0) return null;
            return (await Decode(thumbnail), thumbnail.Type == ThumbnailType.Icon);
        }
        catch (Exception)
        {
            return null;
        }
    }

    static async Task<PixelImage> Decode(IRandomAccessStream stream)
    {
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var data = await decoder.GetPixelDataAsync(
            BitmapPixelFormat.Rgba8, BitmapAlphaMode.Premultiplied, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        return new PixelImage((int)decoder.PixelWidth, (int)decoder.PixelHeight, data.DetachPixelData());
    }
}

/// <summary>One preview, as made.</summary>
sealed class Made(PixelImage pixels, bool isIcon, PreviewRequest request, DateTime? modified)
{
    public PixelImage Pixels { get; } = pixels;
    /// <summary>
    /// True when no preview could be made and this is the file's icon, which is shown whole and
    /// never cut to fill a cell.
    /// </summary>
    public bool IsIcon { get; } = isIcon;
    /// <summary>
    /// What was asked for. A bigger cell or a sharper screen needs a new preview; a smaller one
    /// reuses this.
    /// </summary>
    public PreviewRequest Request { get; } = request;
    /// <summary>When the file was last changed, as the preview was made.</summary>
    public DateTime? Modified { get; } = modified;

    /// <summary>The memory its pixels take, in bytes.</summary>
    public long Cost => 4L * Pixels.Width * Pixels.Height;
    /// <summary>When it was last asked for, so the cache lets go of what was not looked at the longest.</summary>
    public long LastUsed { get; set; }

    ImageSource? image;
    /// <summary>The picture XAML draws. Ask on the UI thread.</summary>
    public ImageSource Image => image ??= Bitmaps.From(Pixels);

    /// <summary>Width over height.</summary>
    public double Aspect => Pixels.Height > 0 ? (double)Pixels.Width / Pixels.Height : 1;
}

/// <summary>What it takes to make one preview.</summary>
/// <param name="Hiding">Parts of the picture to cover, so the shelf never shows what was hidden.</param>
sealed record PreviewRequest(string Url, ShelfItem.Kinds Kind, HiddenArea[] Hiding, int Pixels)
{
    /// <summary>Names one preview: the file, and the parts of it that are covered.</summary>
    public string Key
    {
        get
        {
            if (Hiding.Length == 0) return Url;
            var hash = new HashCode();
            foreach (var area in Hiding) hash.Add(area);
            return $"{Url}#{hash.ToHashCode()}";
        }
    }

    /// <summary>The same file with the same parts covered. The hash in the key alone could be another's.</summary>
    public bool Shows(PreviewRequest other) => Url == other.Url && Hiding.SequenceEqual(other.Hiding);
}

/// <summary>Makes and keeps file previews. Use it from the UI thread.</summary>
sealed class ThumbnailCache
{
    public static ThumbnailCache Shared { get; } = new();

    const int Capacity = 128;
    const long MemoryLimit = 32 * 1024 * 1024;
    readonly Dictionary<string, Made> cache = [];
    long uses;
    /// <summary>Previews being made now, so two askers share one piece of work.</summary>
    readonly Dictionary<string, Task<Made>> making = [];
    /// <summary>Four at a time: a shelf of fifty pictures should not wake fifty decoders.</summary>
    static readonly SemaphoreSlim busy = new(4);

    /// <summary>
    /// Goes up when files may have changed behind the shelf's back, so each picture on screen
    /// checks its file again.
    /// </summary>
    public int Epoch { get; private set; }

    /// <summary>How long to wait before each new look at a file that may still be arriving.</summary>
    public static readonly TimeSpan[] Rechecks = [TimeSpan.FromMilliseconds(400), TimeSpan.FromMilliseconds(1500), TimeSpan.FromSeconds(4)];
    /// <summary>A file changed this short a time ago may still be being written.</summary>
    static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Call when files may have been edited or replaced while nothing was looking, such as each
    /// time the shelf is shown.
    /// </summary>
    public void FilesMayHaveChanged() => Epoch++;

    public static PreviewRequest Request(ShelfItem item, int pixels) => new(item.Url, item.Kind, item.Covered, pixels);

    /// <summary>
    /// A preview that is already made, for use where waiting is not possible. It may be a little
    /// out of date; <see cref="Preview"/> checks.
    /// </summary>
    public Made? Cached(string url, HiddenArea[] hiding) => Hit(new PreviewRequest(url, ShelfItem.Kinds.Image, hiding, 0));

    Made? Hit(PreviewRequest request)
    {
        if (!cache.TryGetValue(request.Key, out var hit) || !hit.Request.Shows(request)) return null;
        hit.LastUsed = ++uses;
        return hit;
    }

    /// <summary>True when a preview should be asked for again soon: the file may still be arriving.</summary>
    public bool IsUnsettled(Made made, PreviewRequest request)
    {
        if (made.IsIcon && request.Kind != ShelfItem.Kinds.File) return true;
        return made.Modified is DateTime modified && DateTime.UtcNow - modified < SettleTime;
    }

    static DateTime? ModifiedAt(string path)
    {
        try { return File.Exists(path) ? File.GetLastWriteTimeUtc(path) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>
    /// The preview of a file, with the hidden parts covered the way they are when sent. One made
    /// earlier is used again unless the file has changed since, more pixels are needed now, or it
    /// is an icon standing in for a picture that could not be read then.
    /// </summary>
    public async Task<Made> Preview(PreviewRequest request)
    {
        var key = request.Key;
        // A dropped file can live on a network drive. Even checking its date can block.
        var modified = await Task.Run(() => ModifiedAt(request.Url));
        if (Hit(request) is { } hit && hit.Request.Pixels >= request.Pixels && hit.Modified == modified
            && !(hit.IsIcon && request.Kind != ShelfItem.Kinds.File))
            return hit;
        if (making.TryGetValue(key, out var running) && await running is { } current
            && current.Request.Pixels >= request.Pixels && current.Request.Shows(request)) return current;
        var task = Task.Run(() => Make(request, modified));
        making[key] = task;
        Made made;
        try { made = await task; }
        finally { if (making.GetValueOrDefault(key) == task) making.Remove(key); }
        // A small selection preview can finish after the full cell.
        if (Hit(request) is { IsIcon: false } larger && larger.Modified == modified && larger.Request.Pixels >= request.Pixels) return larger;
        made.LastUsed = ++uses;
        cache[key] = made;
        // Cells keep what they show, so letting go of it here takes nothing off the screen.
        while (cache.Count > 1 && (cache.Count > Capacity || cache.Values.Sum(m => m.Cost) > MemoryLimit))
            cache.Remove(cache.MinBy(entry => entry.Value.LastUsed).Key);
        return made;
    }

    static async Task<Made> Make(PreviewRequest request, DateTime? modified)
    {
        await busy.WaitAsync();
        try
        {
            PixelImage? image = null;
            var icon = false;
            if (request.Kind == ShelfItem.Kinds.Image)
                image = Redactor.Picture(request.Url, request.Hiding, request.Pixels);
            // Windows draws what the picture decoder cannot read: videos, documents, odd formats.
            // Never for a picture with hidden parts: its preview would show them.
            if (image is null && request.Hiding.Length == 0 &&
                await Bitmaps.OfFile(request.Url, request.Pixels, request.Kind == ShelfItem.Kinds.Video) is { } shown)
                (image, icon) = (shown.Image, shown.IsIcon);
            if (request.Kind == ShelfItem.Kinds.File && request.Hiding.Length == 0 &&
                (image is null || icon && PlainPage(image)))
                (image, icon) = (DocumentIcon(request.Url), true);
            // Nothing is drawn for a picture that cannot be covered: a clear stand-in keeps its place.
            if (image is null) (image, icon) = (new PixelImage(1, 1, new byte[4]), true);
            return new Made(image, icon, request, modified);
        }
        finally
        {
            busy.Release();
        }
    }

    // Keep Windows' page previews and app-specific artwork. The shell's unassociated
    // document is a nearly white page with a thin grey outline.
    static bool PlainPage(PixelImage image)
    {
        var pixels = image.RgbaBytes(24, 24);
        int solid = 0, white = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] < 220) continue;
            solid++;
            if (pixels[i] >= 213 && pixels[i + 1] >= 213 && pixels[i + 2] >= 213) white++;
        }
        return solid == 0 || white >= solid * 0.8;
    }

    static PixelImage DocumentIcon(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        var label = ext switch { "MARKDOWN" => "MD", _ when ext.Length is > 0 and <= 4 && ext.All(char.IsAsciiLetterOrDigit) => ext, _ => "FILE" };
        var tint = SKColor.Parse(ext switch
        {
            "CSV" or "XLS" or "XLSX" or "TSV" => "#0C8767",
            "PDF" => "#D4423B",
            "ZIP" or "7Z" or "RAR" => "#AB6313",
            "MD" or "MARKDOWN" or "JSON" => "#7553CB",
            _ => "#316AC5",
        });
        return PixelImage.Draw(128, 128, canvas =>
        {
            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White };
            using var page = SKPath.ParseSvgPathData("M29 4 H78 L110 36 V112 Q110 123 99 123 H29 Q18 123 18 112 V15 Q18 4 29 4Z");
            canvas.DrawPath(page, paint);
            paint.Color = tint.WithAlpha(65);
            using var fold = SKPath.ParseSvgPathData("M78 4 L110 36 H87 Q78 36 78 27Z");
            canvas.DrawPath(fold, paint);
            canvas.DrawRoundRect(32, 29, 34, 6, 3, 3, paint);
            canvas.DrawRoundRect(32, 45, 59, 6, 3, 3, paint);
            paint.Color = tint;
            canvas.DrawRoundRect(6, 63, 107, 48, 10, 10, paint);
            using var font = Fonts.System(label.Length == 4 ? 29 : 35, SKFontStyleWeight.Bold);
            paint.Color = SKColors.White;
            canvas.DrawText(label, 59, (float)Capture.Drawing.Middle(font, 63, 48), SKTextAlign.Center, font, paint);
        });
    }

    /// <summary>Compare a small, low-pass version in memory. Never read a protected original.</summary>
    public static HashSet<Guid> Similar(IReadOnlyList<ShelfItem> items, CancellationToken cancel)
    {
        return Grouper.Stacked(items, item =>
        {
            cancel.ThrowIfCancellationRequested();
            return Upright.Image(item.Url, 96)?.RgbaBytes(32, 32, Quality.High);
        });
    }
}
