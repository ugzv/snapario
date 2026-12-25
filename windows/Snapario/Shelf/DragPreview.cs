using SkiaSharp;
using Snapario.Core;
using Snapario.Platform;
using Windows.Graphics.Imaging;

namespace Snapario.Shelf;

/// <summary>
/// The pictures that go with the pointer while items are dragged out. Windows takes one picture
/// for the whole drag, so they are in the hand from the start; the Mac grows them out of their
/// thumbnails on the way.
/// </summary>
static class DragPreview
{
    /// <summary>How long a drag waits for the small faces. After that it goes on with what the cells show.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(150);
    const int Kept = 24;
    static readonly Dictionary<string, Task<PixelImage?>> faces = [];
    static readonly Queue<string> order = new();

    /// <summary>
    /// The finished picture, small. Null for one that goes out as it is, or is not made yet. Ask as
    /// the pointer comes near, so it is there once the drag starts.
    /// </summary>
    public static Task<PixelImage?>? Face(ShelfItem item, ShelfStore store)
    {
        if (!item.IsReadyPicture || !Annotator.HasAdditions(item, store.Exports.Options) || store.Exports.Lacks(item)
            || store.Exports.IsRemaking(item.Id) || store.FileFor(item) is not string file) return null;
        if (faces.TryGetValue(file, out var known)) return known;
        order.Enqueue(file);
        if (order.Count > Kept) faces.Remove(order.Dequeue());
        return faces[file] = Task.Run(() => Upright.Image(file, DragLift.FacePixels));
    }

    /// <param name="press">Where the press was, in the row's drag layer.</param>
    public static async Task<List<DragLift>> Lift(IReadOnlyList<ShelfItem> items, SetRow row, ShelfStore store, Windows.Foundation.Point press)
    {
        var shown = items.Take(DragLift.Behind + 1).ToList();
        var made = shown.Select(i => Face(i, store)).ToList();
        await Task.WhenAny(Task.WhenAll(made.OfType<Task<PixelImage?>>()), Task.Delay(Patience));
        var scale = Math.Max(Ui.Scale, 1);
        var pointer = new Point(press.X, press.Y);
        return shown.Select((item, place) =>
        {
            const double size = SetRow.FallbackSize;
            // One in another row of the shelf is held by its middle.
            var start = row.CellFrameInSurface(item.Id) ?? new Rect(pointer.X - size / 2, pointer.Y - size / 2, size, size);
            var face = made[place] is { IsCompletedSuccessfully: true } done ? done.Result : null;
            return new DragLift(start, Thumbnail(item, row.Shown(item.Id), start.Size, scale), face, place, items.Count, pointer, scale);
        }).ToList();
    }

    /// <summary>The stack as it is held, and where on it the pointer is, in pixels.</summary>
    public static (SoftwareBitmap Image, Windows.Foundation.Point Anchor)? Held(IReadOnlyList<DragLift> lifts)
    {
        if (lifts.Count == 0) return null;
        var scale = Math.Max(Ui.Scale, 1);
        var frames = lifts.Select(l => l.Frame(Point.Zero)).ToList();
        var whole = Around(frames);
        var image = PixelImage.Draw((int)Math.Ceiling(whole.Width * scale), (int)Math.Ceiling(whole.Height * scale), canvas =>
        {
            canvas.Scale((float)scale);
            canvas.Translate((float)-whole.X, (float)-whole.Y);
            for (var k = lifts.Count - 1; k >= 0; k--) lifts[k].Draw(canvas, frames[k], 1);
        });
        return (Bitmaps.Software(image), new Windows.Foundation.Point(-whole.X * scale, -whole.Y * scale));
    }

    static Rect Around(IEnumerable<Rect> frames) =>
        frames.Aggregate((a, b) => a.Union(b)).Inset(-DragLift.Margin, -DragLift.Margin);

    /// <summary>Nothing took them: they go back to their cells. All places are in desktop pixels.</summary>
    public static void Return(IReadOnlyList<DragLift> lifts, IReadOnlyList<Rect?> cells, Point pointer)
    {
        if (Capture.Calm.On) return;
        var scale = Math.Max(Ui.Scale, 1);
        var at = new Point(pointer.X / scale, pointer.Y / scale);
        var ways = lifts.Zip(cells).Where(p => p.Second is not null)
            .Select(p => (Lift: p.First, From: p.First.Frame(at), To: p.Second!.Value)).ToList();
        if (ways.Count == 0) return;
        ways = ways.Select(w => w with { To = new Rect(w.To.X / scale, w.To.Y / scale, w.To.Width / scale, w.To.Height / scale) }).ToList();
        var layer = new LayeredWindow();
        Animator.Run(DragLift.Time, t =>
        {
            var u = Capture.Easing.Out(t);
            double Between(double a, double b) => a + (b - a) * u;
            var frames = ways.Select(w => new Rect(Between(w.From.X, w.To.X), Between(w.From.Y, w.To.Y),
                Between(w.From.Width, w.To.Width), Between(w.From.Height, w.To.Height))).ToList();
            var whole = Around(frames);
            int x = (int)Math.Floor(whole.X * scale), y = (int)Math.Floor(whole.Y * scale);
            layer.Draw((int)Math.Ceiling(whole.Width * scale) + 1, (int)Math.Ceiling(whole.Height * scale) + 1, x, y, 1, canvas =>
            {
                canvas.Translate(-x, -y);
                canvas.Scale((float)scale);
                for (var k = ways.Count - 1; k >= 0; k--) ways[k].Lift.Draw(canvas, frames[k], 1 - u);
            });
        }, layer.Dispose);
    }

    /// <summary>The thumbnail drawn the way the shelf shows it: the same part of the picture.</summary>
    static PixelImage Thumbnail(ShelfItem item, Made? shown, Size size, double scale) =>
        PixelImage.Draw(Math.Max(1, (int)Math.Ceiling(size.Width * scale)), Math.Max(1, (int)Math.Ceiling(size.Height * scale)), canvas =>
        {
            canvas.Scale((float)scale);
            canvas.Clear(new SKColor(140, 140, 140, 70));
            if ((shown ?? ThumbnailCache.Shared.Cached(item.Url, item.Covered)) is not Made made) return;
            var frame = made.IsIcon ? Cells.IconFrame(size) : Cells.Frame(new CellShape(made.Aspect, item.TrueSize(scale)), size);
            using var picture = made.Pixels.ToSkImage();
            canvas.DrawImage(picture, new SKRect((float)frame.X, (float)frame.Y, (float)frame.MaxX, (float)frame.MaxY),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        });
}
