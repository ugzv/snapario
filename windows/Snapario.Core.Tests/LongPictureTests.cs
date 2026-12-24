using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>A made-up window to scroll: a page of uneven lines under a header, with what else is asked for.</summary>
internal sealed record ScrollWindow
{
    public const int Width = 640, Height = 480;

    public int Header, Footer, Side;
    /// <summary>A round button that floats over the page, and a scroll bar that shows while it moves.</summary>
    public bool Button, ScrollBar;
    /// <summary>Wide gray stretches that go all the way across, as where an ad is to come.</summary>
    public bool Bands;
    /// <summary>Each line of the page looks like the next but for a number.</summary>
    public bool Alike;
    public int Page = 3000;

    /// <summary>
    /// The window drawn <paramref name="height"/> high, with the page scrolled by <paramref name="offset"/>.
    /// <paramref name="drawer"/> is how far a panel of its own has slid in over the page from the right.
    /// </summary>
    public PixelImage Draw(int height, int offset, bool moving = false, bool late = false, int? lit = null, int drawer = 0,
        Action<Action<double, double, double, double, double>>? over = null) =>
        PixelImage.Draw(Width, height, canvas =>
        {
            const float width = Width;
            using var paint = new SKPaint { IsAntialias = false };
            void Fill(double gray, double x, double y, double wide, double high)
            {
                var tone = (byte)(gray * 255).Rounded();
                paint.Color = new SKColor(tone, tone, tone);
                canvas.DrawRect(SKRect.Create((float)x, (float)y, (float)wide, (float)high), paint);
            }
            Fill(1, 0, 0, width, height);
            if (Bands)
                for (var band = 0; band < Page / 300; band++) Fill(0.9, 0, band * 300 + 120 + Header - offset, width, 130);
            for (var line = 0; line < Page / 24; line++)
            {
                double y = line * 24 + 8 + Header - offset;
                if (lit == line) Fill(0.9, Side, y - 8, width, 24);
                var seed = (ulong)(Alike ? 7 : line + 1);
                double x = Side + 24;
                for (var word = 0; word < 9; word++)
                {
                    seed = unchecked(seed * 6364136223846793005UL + 1442695040888963407UL);
                    double length = (seed >> 58) + 8;
                    if (x + length < width - 24) Fill((seed >> 40 & 63) / 160.0, x, y, length, 10);
                    x += length + 7;
                    if (Alike && word == 1) { Fill(line % 11 / 14.0, x, y, 16, 10); x += 24; }
                }
                // A picture further down, which arrives after the words around it.
                if (line == 40 && !late) Fill(0.3, width - 200, y, 120, 96);
            }
            if (Side > 0)
            {
                Fill(0.93, 0, 0, Side, height);
                for (var item = 0; item < 8; item++) Fill(0.4, 16, Header + 20 + item * 28, 40 + item * 5, 9);
            }
            if (Header > 0) { Fill(0.2, 0, 0, width, Header); Fill(0.8, 20, 12, 90, 12); }
            if (Footer > 0) { Fill(0.85, 0, height - Footer, width, Footer); Fill(0.1, 60, height - Footer + 14, 200, 8); }
            if (Button) { Fill(0.45, width - 80, height - Footer - 90, 40, 40); Fill(1, width - 68, height - Footer - 74, 16, 8); }
            if (ScrollBar && moving)
            {
                double room = height - Header - Footer, length = room * room / Page;
                // What passes under it shows through.
                paint.Color = new SKColor(0, 0, 0, 115);
                canvas.DrawRect(SKRect.Create(width - 9, (float)(Header + offset / (double)Page * room), 6, (float)length), paint);
            }
            if (drawer > 0)
            {
                var left = width - drawer;
                // A soft shadow, a plain ground, and something written on it.
                for (var step = 0; step < 12; step++) Fill(0.98 - step * 0.02, left - 12 + step, 130, 1, 220);
                Fill(0.7, left, 130, width, 220);
                for (var item = 0; item < 3; item++) Fill(0.2, left + 14, 150 + item * 64, 60, 40);
            }
            over?.Invoke(Fill);
        });

    public ScrollFrame Frame(int offset, bool moving = false, bool late = false, int? lit = null, int drawer = 0) =>
        new(Draw(Height, offset, moving, late, lit, drawer));

    public LongPicture Start(int offset = 0) => new(Frame(offset), 1);

    /// <summary>Scrolls through these places, and rests at the last.</summary>
    public List<LongPicture.Progress> Scroll(LongPicture picture, IReadOnlyList<int> offsets, double time = 0)
    {
        var now = time;
        var said = offsets.Select(offset =>
        {
            now += 1.0 / 30;
            return picture.Add(Frame(offset, moving: true), now);
        }).ToList();
        said.Add(picture.Add(Frame(offsets[^1]), now + 1));
        return said;
    }
}

public class LongPictureTests
{
    const int Height = ScrollWindow.Height;

    /// <summary>Rows in which the two differ, to say where a picture went wrong.</summary>
    static List<int> RowsApart(PixelImage image, PixelImage other)
    {
        if (image.Width != other.Width || image.Height != other.Height) return [-1, image.Height, other.Height];
        var row = image.Width * 4;
        return Enumerable.Range(0, image.Height)
            .Where(y => Enumerable.Range(y * row, row).Any(i => Math.Abs(image.Pixels[i] - other.Pixels[i]) > 2))
            .ToList();
    }

    static List<int> Through(int from, int to, int step)
    {
        var found = new List<int>();
        for (var at = from; step > 0 ? at <= to : at >= to; at += step) found.Add(at);
        return found;
    }

    /// <summary>The picture must be the one a taller window would have shown, whatever stays put in it.</summary>
    [Theory]
    [InlineData(0, 0, 0, false, false, false)]
    [InlineData(56, 0, 0, false, false, false)]
    [InlineData(56, 44, 0, false, false, false)]
    [InlineData(40, 40, 150, false, false, false)]
    [InlineData(56, 0, 0, true, true, false)]
    [InlineData(30, 0, 0, false, false, true)]
    public void LooksLikeATallerWindow(int header, int footer, int side, bool button, bool scrollBar, bool alike)
    {
        var window = new ScrollWindow { Header = header, Footer = footer, Side = side, Button = button, ScrollBar = scrollBar, Alike = alike };
        var picture = window.Start();
        window.Scroll(picture, Through(7, 900, 31));
        const int end = 7 + 31 * 28;
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + end, 0)));
    }

    [Fact]
    public void LeavesNoTraceOfTheScrollBarOverSomethingWide()
    {
        var window = new ScrollWindow { Header = 56, ScrollBar = true, Bands = true, Page = 1500 };
        var picture = window.Start();
        window.Scroll(picture, Through(9, 900, 11));
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 900, 0)));
    }

    /// <summary>A scroll bar that comes up as the page starts to move left its tip on the page.</summary>
    [Fact]
    public void LeavesNoTraceOfTheScrollBar()
    {
        var window = new ScrollWindow { Header = 56, ScrollBar = true };
        var picture = window.Start();
        window.Scroll(picture, [40, 150, 270, 400, 520, 600]);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 600, 0)));
    }

    /// <summary>A small shelf that slides in and out while the page moves was stamped all down its side.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeavesOutWhatFloatsOverThePage(bool up)
    {
        var window = new ScrollWindow { Header = 56 };
        var start = up ? 1200 : 0;
        var picture = window.Start(start);
        var time = 0.0;
        for (var step = 1; step <= 40; step++)
        {
            time += 1.0 / 30;
            // It comes and goes, stays a while, and is gone before the end.
            var drawer = step switch { >= 4 and < 12 => (step - 4) * 14, >= 12 and < 26 => 100, >= 26 and < 34 => (34 - step) * 12, _ => 0 };
            picture.Add(window.Frame(start + (up ? -29 : 29) * step, drawer: drawer), time);
        }
        picture.Add(window.Frame(start + (up ? -1160 : 1160)), time + 1);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 1160, up ? 40 : 0)));
    }

    /// <summary>One that never leaves shows once, whole, where it was at the end.</summary>
    [Fact]
    public void ShowsWhatStaysOnce()
    {
        var window = new ScrollWindow { Header = 56 };
        var picture = window.Start();
        var time = 0.0;
        for (var step = 1; step <= 30; step++) picture.Add(window.Frame(29 * step, drawer: 90), time += 1.0 / 30);
        picture.Add(window.Frame(870, drawer: 90), time + 1);
        var rows = RowsApart(picture.Picture(), window.Draw(Height + 870, 0));
        Assert.True(rows.Count > 200 && rows.All(y => y >= 870 + 130 && y < 870 + 350), $"{rows.Count} rows, {rows.FirstOrDefault()}...{rows.LastOrDefault()}");
    }

    /// <summary>
    /// A page that changed fits nowhere, and then one button that looked like another far away was
    /// taken for a jump there. All that followed was written over the top of the page.
    /// </summary>
    [Fact]
    public void AFewSpotsThatFitFarAwayAreNoJump()
    {
        static ScrollFrame Frame(double strength, int buttonAt)
        {
            using var page = new ScrollWindow { Page = 360 }.Draw(Height, -60).ToSkImage();
            return new ScrollFrame(PixelImage.Draw(ScrollWindow.Width, Height, canvas =>
            {
                canvas.Clear(SKColors.White);
                using var paint = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * strength)) };
                canvas.DrawImage(page, 0, 0, paint);
                paint.Color = new SKColor(51, 51, 51);
                canvas.DrawRect(SKRect.Create(32, buttonAt, 320, 12), paint);
                // Something at the very top that went as well.
                if (strength == 1) canvas.DrawRect(SKRect.Create(400, 2, 40, 4), paint);
            }));
        }
        var step = Frame(0.5, 456).Step(Frame(1, 40), 4);
        Assert.False(step.Kind == ScrollStep.Kinds.Moved, $"It jumped by {step.Shift}");
    }

    /// <summary>
    /// A menu that stays at first, and then slides away under a logo that gets smaller, left bits of
    /// both where the menu had been.
    /// </summary>
    [Fact]
    public void KeepsAMenuThatShrinksAsItWas()
    {
        PixelImage Image(int offset) => new ScrollWindow().Draw(Height, offset - 250, over: fill =>
        {
            int gone = Math.Max(0, offset - 100), bar = Math.Max(48, 70 - gone / 4);
            fill(0.95, 0, 140 - offset, ScrollWindow.Width, 100);
            fill(1, 0, -gone, ScrollWindow.Width, 140);
            for (var x = 40; x <= 560; x += 90) { fill(0.3, x, 80 - gone, 60, 14); fill(0.5, x + 20, 112 - gone, 50, 10); }
            fill(1, 0, 0, ScrollWindow.Width, bar);
            foreach (var x in new[] { 20, 290, 540 }) fill(0.1, x, bar / 2 - 14, 70, 28);
        });
        ScrollFrame Frame(int offset) => new(Image(offset));
        var picture = new LongPicture(Frame(0), 1);
        for (var step = 1; step <= 80; step++) picture.Add(Frame(step * 9), step / 60.0);
        picture.Add(Frame(720), 3);
        var first = new Rect(0, 0, ScrollWindow.Width, 480);
        Assert.Empty(RowsApart(picture.Picture().Cropping(first)!, Image(0)));
    }

    /// <summary>A side menu that goes along at first and then sticks was there twice at the top.</summary>
    [Fact]
    public void ShowsAMenuThatSticksOnce()
    {
        var window = new ScrollWindow { Header = 56 };
        PixelImage Image(int offset) => window.Draw(Height, offset, over: fill =>
        {
            var top = Math.Max(80, 170 - offset);
            fill(1, 0, top - 10, 170, 230);
            for (var item = 0; item < 9; item++) fill(0.3, 16, top + item * 24, 50 + item * 37 % 80, 9);
        });
        ScrollFrame Frame(int offset) => new(Image(offset));
        var picture = new LongPicture(Frame(0), 1);
        for (var step = 1; step <= 30; step++) picture.Add(Frame(step * 27), step / 30.0);
        picture.Add(Frame(810), 3);
        // The first screenful is as it was, down to where the page went under the menu.
        var top = new Rect(0, 0, ScrollWindow.Width, 390);
        Assert.Empty(RowsApart(picture.Picture().Cropping(top)!, Image(0).Cropping(top)!));
    }

    [Fact]
    public void GrowsUpwardsToo()
    {
        var window = new ScrollWindow { Header = 56, Footer = 44 };
        var picture = window.Start(800);
        window.Scroll(picture, [780, 700, 610, 500, 430, 520, 640, 760, 850, 900]);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 470, 430)));
    }

    /// <summary>A flick too fast to follow leaves no hole: it waits for the page to come back.</summary>
    [Fact]
    public void WaitsWhenItLosesItsPlace()
    {
        var window = new ScrollWindow { Header = 56 };
        var picture = window.Start();
        window.Scroll(picture, [40, 90, 150]);
        Assert.Equal(LongPicture.Progress.Lost, picture.Add(window.Frame(1400), 2));
        Assert.Equal(Height + 150, picture.Rows);
        window.Scroll(picture, [260, 330, 400], 3);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 400, 0)));
    }

    /// <summary>Lost far down, it goes on from any part of the page it knows, not only from the last one.</summary>
    [Fact]
    public void FindsItsPlaceAnywhereItHasBeen()
    {
        var window = new ScrollWindow { Header = 56 };
        var picture = window.Start(1200);
        window.Scroll(picture, Through(1240, 2600, 40));
        var time = 3.0;
        for (var i = 0; i < 4; i++) picture.Add(window.Frame(1330), time += 0.02);
        window.Scroll(picture, Through(1290, 1090, -40), 4);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 1510, 1090)));
    }

    /// <summary>Past its end a page shows bare ground for a moment, which is not part of it.</summary>
    [Fact]
    public void LeavesOutTheBounce()
    {
        var window = new ScrollWindow { Header = 56, Page = 1200 };
        var picture = window.Start();
        const int end = 1200 - (Height - 56);
        window.Scroll(picture, [.. Through(30, end - 1, 40), end + 30, end + 60, end + 40, end + 12, end]);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + end, 0)));
    }

    [Fact]
    public void TakesAPictureThatLoadsLate()
    {
        var window = new ScrollWindow();
        var picture = window.Start();
        var time = 0.0;
        foreach (var offset in Through(30, 720, 30)) picture.Add(window.Frame(offset, late: true), time += 0.03);
        picture.Add(window.Frame(720), time + 0.5);
        foreach (var offset in Through(750, 990, 30)) picture.Add(window.Frame(offset), (time += 0.03) + 1);
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 990, 0)));
    }

    [Fact]
    public void LeavesOutWhatLightsUpUnderThePointer()
    {
        var window = new ScrollWindow();
        var picture = window.Start();
        window.Scroll(picture, [30, 80, 140, 200]);
        // Line 18 lies 232 to 256 pixels down.
        picture.Add(window.Frame(200, lit: 18), 3, new Point(300, 244));
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 200, 0)));
    }

    /// <summary>Something that plays on a page nobody scrolls must not start a long picture.</summary>
    [Fact]
    public void StaysAsItIsWhenNothingScrolls()
    {
        var window = new ScrollWindow { Header = 56 };
        var picture = window.Start();
        Assert.Equal(LongPicture.Progress.Still, picture.Add(window.Frame(0, late: true), 1));
        Assert.Equal(LongPicture.Progress.Still, picture.Add(window.Frame(0, lit: 5), 2));
        Assert.Equal(0, picture.Grown);
    }

    [Fact]
    public void StopsAtItsLimit()
    {
        var window = new ScrollWindow();
        var picture = new LongPicture(window.Frame(0), 1, limit: 700);
        Assert.Equal(LongPicture.Progress.Followed, window.Scroll(picture, [100, 200])[0]);
        Assert.Equal(LongPicture.Progress.Full, picture.Add(window.Frame(300), 5));
        Assert.Equal(680, picture.Rows);
    }

    /// <summary>
    /// Windows hands frames over as blue, green, red. Taken the wrong way round, every long picture
    /// came out with its colours swapped.
    /// </summary>
    [Fact]
    public void TakesFramesAsTheScreenHandsThemOver()
    {
        var image = Pictures.Noise(70, 65);
        var bgra = new byte[image.Pixels.Length + 65 * 8];
        for (var y = 0; y < 65; y++)
            for (var x = 0; x < 70; x++)
            {
                var from = (y * 70 + x) * 4;
                var to = y * (70 * 4 + 8) + x * 4;
                (bgra[to], bgra[to + 1], bgra[to + 2], bgra[to + 3]) = (image.Pixels[from + 2], image.Pixels[from + 1], image.Pixels[from], image.Pixels[from + 3]);
            }
        var held = System.Runtime.InteropServices.GCHandle.Alloc(bgra, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { Assert.True(ScrollFrame.FromBgra(held.AddrOfPinnedObject(), 70 * 4 + 8, 70, 65).Same(new ScrollFrame(image))); }
        finally { held.Free(); }
    }
}
