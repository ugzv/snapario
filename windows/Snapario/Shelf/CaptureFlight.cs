using SkiaSharp;
using Snapario.Core;
using Snapario.Platform;
using Snapario.Capture;
using static Snapario.Platform.Native;

namespace Snapario.Shelf;

/// <summary>
/// Carries a fresh capture from where it was taken into its cell on the shelf, lifting off the
/// page as the mark shows. It flies in a see-through window of its own that takes no clicks,
/// while the cell waits empty. With Windows' animation effects off, the picture simply appears.
///
/// It goes in two steps, so that saving the capture never holds the card back: <see cref="Lift"/>
/// as soon as there is a picture, then <see cref="Land"/> once it is on the shelf.
/// </summary>
sealed class CaptureFlight
{
    /// <summary>Time for the shelf to appear and lay out its rows before the cell's place is read.</summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(280);

    readonly FlightCard card;
    readonly LayeredWindow layer;
    readonly Screen screen;
    /// <summary>The picture's size in desktop pixels.</summary>
    readonly Size size;

    CaptureFlight(FlightCard card, LayeredWindow layer, Screen screen, Size size)
    {
        this.card = card;
        this.layer = layer;
        this.screen = screen;
        this.size = size;
    }

    static ShelfOpening Opening =>
        Enum.TryParse<ShelfOpening>(Setting.Get<string>(Setting.Opening), ignoreCase: true, out var opening) ? opening : ShelfOpening.All;

    /// <summary>
    /// Takes the picture off the page. <paramref name="area"/> is what was captured, in desktop
    /// pixels, and <paramref name="scale"/> the pixels in a point where it was taken. The card is as
    /// big as the picture's pixels. With a release, light runs over it from the hand. Null when
    /// there is to be no flight.
    /// </summary>
    public static CaptureFlight? Lift(PixelImage image, double scale, Rect area, Release? from = null)
    {
        if (!Opening.Shows(ShelfItem.Sources.Snapario) || !Setting.On(Setting.Flight) || Calm.On) return null;
        // The picture can be larger than the area, as a window capture with wallpaper round it is.
        var size = new Size(image.Width, image.Height);
        var middle = area.Center;
        if (Screen.All().FirstOrDefault(s => s.Bounds.Contains(middle)) is not { } screen) return null;
        var whole = new Rect(middle.X - size.Width / 2, middle.Y - size.Height / 2, size.Width, size.Height);

        var layer = new LayeredWindow();
        var card = new FlightCard(layer, image, area, whole, screen.Scale, from?.Corner ?? 0);
        var colors = Glow(image);
        card.Lift(colors[0]);
        if (from is not null) card.Shine(from, colors);
        return new CaptureFlight(card, layer, screen, size);
    }

    /// <summary>
    /// Flies the card into the cell of the item just put on the shelf. With no item, or no cell in
    /// sight, it is simply gone.
    /// </summary>
    public void Land(Guid? id, ShelfStore store, ShelfPanel panel)
    {
        var item = id is Guid wanted ? store.Item(wanted) : null;
        if (item is ShelfItem arriving) store.Arriving = [.. store.Arriving, arriving.Id];
        _ = Fly(item, store, panel);
    }

    async Task Fly(ShelfItem? item, ShelfStore store, ShelfPanel panel)
    {
        try
        {
            await Task.Delay(Settle);
            // No place to land when the shelf was closed or scrolled away, or is on another display.
            if (Calm.On) return;
            if (item is ShelfItem landing && panel.PlaceOf(landing.Id) is Rect cell && screen.Bounds.Intersects(cell))
            {
                // Above the shelf, which came up after this window did.
                SetWindowPos(layer.Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                var shape = new CellShape(size.Width / size.Height, landing.TrueSize(1));
                var edge = Ui.Dark ? new SKColor(255, 255, 255, 38) : new SKColor(0, 0, 0, 38);
                var flying = card.Fly(cell, Cells.Frame(shape, cell.Size), edge);
                await Task.Delay(TimeSpan.FromSeconds(flying));
                if (panel.PlaceOf(landing.Id) is not Rect target || !screen.Bounds.Intersects(target)) return;
                card.SetDown(target, Cells.Frame(shape, target.Size), new SKColor(Brand.Orange.R, Brand.Orange.G, Brand.Orange.B));
                await Task.Delay(TimeSpan.FromSeconds(FlightCard.SetDownTime));
                // The cell comes back under the card before the card goes, so it never blinks.
                Arrived(store, landing.Id);
                await Task.Delay(50);
                card.Leave();
            }
            else
            {
                card.Vanish();
            }
            await Task.Delay(TimeSpan.FromSeconds(FlightCard.LeaveTime));
        }
        finally
        {
            if (item is ShelfItem done && store.Arriving.Contains(done.Id)) Arrived(store, done.Id);
            card.Dispose();
        }
    }

    static void Arrived(ShelfStore store, Guid id) => store.Arriving = store.Arriving.Where(a => a != id).ToList();

    /// <summary>Carry the distance between the picture's two strongest hues one step further, as on Mac.</summary>
    static SKColor[] Glow(PixelImage image)
    {
        const int side = 48;
        var palette = new AdaptivePalette(image.RgbaBytes(side, side), side);
        var step = palette.Secondary - palette.Hue;
        var next = palette.Secondary + step - Math.Round(step);
        var hues = palette.Intensity < 0.15 ? new[] { 0.045, 0.93, 0.76 } : [palette.Hue, palette.Secondary, next - Math.Floor(next)];
        return hues.Select(h => SKColor.FromHsv((float)(h * 360), 80, 100)).ToArray();
    }
}
