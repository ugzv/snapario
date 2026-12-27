using SkiaSharp;
using Snapario.Core;
using Snapario.Notes;
using Snapario.Platform;

namespace Snapario.Capture;

/// <summary>
/// Makes things vanish from the frozen screen while picking what to capture. What was lying over a
/// window, such as a notification, gives way to what is really behind it. Anything else is erased as
/// in the editor, and goes along with the picture, so it can be brought back there.
/// </summary>
sealed class SelectionVanish(SelectionState state, Size size, double scale, PixelImage screen, Func<uint, Task<Shot?>> picture, Action onChange)
{
    readonly PixelImage frozen = screen;

    /// <summary>Something to be gone from the screen.</summary>
    /// <param name="Spot">In shares of the screen.</param>
    /// <param name="Window">The window it is in, or null for one that is itself to go.</param>
    /// <param name="Closes">The window that goes, a whole one.</param>
    /// <param name="Behind">The window that can be behind it, and where that is, in the overlay's points.</param>
    public sealed record Thing(Rect Spot, uint? Window = null, uint? Closes = null, (uint Id, Rect Bounds)? Behind = null);

    sealed class Gone(HiddenArea area, Thing thing)
    {
        public readonly HiddenArea Area = area;
        public readonly Thing Thing = thing;
        /// <summary>What is behind it, once that is known.</summary>
        public PixelImage? Real;
        public bool IsLookedUp = thing.Behind is null;
    }

    readonly List<Gone> gone = [];
    /// <summary>What was put in the place of each that is erased, and where, in pixels of the screen.</summary>
    Dictionary<Guid, (PixelImage Image, Rect At)> painted = [];

    /// <summary>The screen as it was frozen, with what is behind the things taken off its windows.</summary>
    public PixelImage Image { get; private set; } = screen;
    /// <summary>The picture without what is gone is being made.</summary>
    public Task Work { get; private set; } = Task.CompletedTask;
    /// <summary>The windows that are gone.</summary>
    public HashSet<uint> Closed => gone.Select(g => g.Thing.Closes).OfType<uint>().ToHashSet();

    /// <summary>Whether what was seen at <paramref name="rect"/>, in the overlay's points, is gone.</summary>
    public bool IsGone(Rect rect) => gone.Any(one =>
    {
        var shared = one.Area.Rect.ScaledTo(size).Intersection(rect);
        return !shared.IsNull && shared.Width * shared.Height > rect.Width * rect.Height * 0.7;
    });

    public void Add(Thing thing)
    {
        var erases = Setting.On(Setting.EraseHidden) || thing.Closes is not null;
        gone.Add(new Gone(new HiddenArea(thing.Spot, erased: erases ? true : null), thing));
        Update();
    }

    /// <summary>Brings back what went last. False when nothing is gone.</summary>
    public bool Undo()
    {
        if (gone.Count == 0) return false;
        gone.RemoveAt(gone.Count - 1);
        Update();
        return true;
    }

    /// <summary>Brings everything back, for what is taken from the live screen.</summary>
    public void Clear()
    {
        if (gone.Count == 0) return;
        gone.Clear();
        Update();
    }

    void Update()
    {
        var areas = gone.Select(g => g.Area).ToArray();
        state.Vanished = (areas, state.Vanished.Covered);
        onChange();
        Work = Make(gone.ToList(), areas);
    }

    async Task Make(List<Gone> now, HiddenArea[] areas)
    {
        try
        {
            foreach (var one in now.Where(g => !g.IsLookedUp))
            {
                var real = await BehindOf(one);
                if (!state.Vanished.Hidden.SequenceEqual(areas)) return;
                (one.Real, one.IsLookedUp) = (real, true);
            }
            var laid = now.Where(g => g.Real is not null).Select(g => (g.Real!, Place(g).Origin)).ToList();
            var rest = now.Where(g => g.Real is null).Select(g => g.Area).ToArray();
            var (seen, covered, parts) = await Task.Run(() =>
            {
                var shown = frozen.With(laid);
                var made = new Dictionary<Guid, (PixelImage, Rect)>();
                return (shown, rest.Length == 0 ? shown : Redactor.Hiding(rest, shown, (area, image, at) => made[area.Id] = (image, at)), made);
            });
            if (covered is null || !state.Vanished.Hidden.SequenceEqual(areas)) return;
            (Image, painted) = (seen, parts);
            state.Vanished = (areas, areas.Length == 0 ? null : (covered, areas));
            onChange();
            Trail.Note($"[vanish] {laid.Count} behind, {rest.Length} erased");
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or OutOfMemoryException) { }
    }

    Rect Place(Gone one) => Pick.Pixels(one.Area.Rect.ScaledTo(frozen.Size)).Intersection(frozen.Bounds);

    /// <summary>What the window behind something shows there, when it does lie over it.</summary>
    async Task<PixelImage?> BehindOf(Gone one)
    {
        if (one.Thing.Behind is not var (id, bounds) || await picture(id) is not { } shot) return null;
        var window = Pick.Pixels(new Rect(bounds.X * scale, bounds.Y * scale, bounds.Width * scale, bounds.Height * scale));
        var place = Place(one);
        if (shot.Portion(place, window)?.Image is not { } part) return null;
        // A whole window is known to be in front.
        if (one.Thing.Closes is not null) return part;
        var room = Math.Max(10, Math.Min(place.Width, place.Height) * 0.2);
        var wide = Pick.Pixels(place.Inset(-room, -room)).Intersection(window).Intersection(frozen.Bounds);
        if (frozen.Cropping(wide) is not { } seen || shot.Portion(wide, window)?.Image is not { } own) return null;
        var box = place.Offset(-wide.MinX, -wide.MinY).SharesOf(wide.Size);
        return await Task.Run(() => seen.IsCovered(own, box)) ? part : null;
    }

    /// <summary>
    /// What is to be hidden in a picture of <paramref name="place"/>, in the overlay's points. One that comes
    /// from a window's own picture has only that window's things in it. A part of the screen keeps what was
    /// painted there: it has less round it to make that from. A <paramref name="whole"/> window has all of its own.
    /// </summary>
    public HiddenArea[] Hidden(Rect place, uint? window, bool whole = false)
    {
        var pixels = Pick.Pixels(place.SharesOf(size).ScaledTo(frozen.Size));
        return gone.Where(g => g.Real is null && (window is null || g.Thing.Window == window)).Select(g =>
        {
            if (g.Area.Inside(place.SharesOf(size)) is not { } area) return (HiddenArea?)null;
            if (!whole && painted.TryGetValue(g.Area.Id, out var part)) area.Painted = PaintedPart.Of(part.Image, part.At, pixels);
            return area;
        }).OfType<HiddenArea>().ToArray();
    }
}
