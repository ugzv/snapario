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
    /// <summary>The scroll bar has a strip of its own beside the page.</summary>
    public bool Gutter;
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
            if (Gutter)
            {
                // Dark parts of the page go up to the strip, and the thumb in it goes its own way.
                for (var part = 0; part < Page / 500; part++) Fill(0.1, width - 60, part * 500 + 300 + Header - offset, 60, 160);
                Fill(0.98, width - 15, 0, 15, height);
                Fill(0.93, width - 12, 0, 9, height);
                if (height == Height) Fill(0.5, width - 12, 2 + offset / (double)Page * height, 9, height * height / Page);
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

    /// <summary>
    /// With a mouse the scroll bar is always there, in a strip of its own, and pieces of it were
    /// left all the way down.
    /// </summary>
    [Fact]
    public void LeavesTheStripOfTheScrollBarBare()
    {
        var window = new ScrollWindow { Header = 56, Gutter = true };
        var picture = window.Start();
        window.Scroll(picture, Through(20, 1400, 60));
        Assert.Empty(RowsApart(picture.Picture(), window.Draw(Height + 1400, 0)));
        // A dark part of a page without such a strip is no scroll bar.
        var plain = new ScrollWindow { Page = 1200 };
        var other = plain.Start();
        plain.Scroll(other, Through(20, 700, 40));
        Assert.Empty(RowsApart(other.Picture(), plain.Draw(Height + 700, 0)));
    }

    /// <summary>
    /// The strip was given up for a page when the thumb began against the end of it, and when it jumped
    /// up just as far as the page went, as it can when a page gets longer.
    /// </summary>
    [Theory]
    [InlineData(4, 9, 14, 19, 24, 29)]
    [InlineData(100, 110, 120, 60, 65, 70)]
    public void KnowsTheThumbOfAScrollBar(params int[] thumb)
    {
        ScrollFrame Frame(int i) => new(new ScrollWindow { Header = 56 }.Draw(Height, i * 60, over: fill =>
        {
            // White around a gray track that is round at its ends.
            fill(1, 625, 0, 15, Height);
            fill(0.95, 628, 11, 9, 458);
            fill(0.95, 630, 4, 5, 472);
            fill(0.5, 628, thumb[i] + 7, 9, 62);
            fill(0.5, 630, thumb[i], 5, 76);
        }));
        var gutter = new ScrollGutter(Frame(0), 1);
        for (var i = 1; i < thumb.Length; i++) gutter.Take(Frame(i), 60);
        Assert.All(Enumerable.Range(628, 9), x => Assert.True(gutter.Color(x, 300) != null && gutter.Color(x, 477) != null));
    }

    /// <summary>
    /// Edge lets a box that sticks waver by a pixel while the page moves. It was taken for a part of
    /// the page, and pieces of it were left all the way down.
    /// </summary>
    [Fact]
    public void KnowsABoxThatWavers()
    {
        PixelImage Draw(int height, int offset, int sway) => new ScrollWindow { Header = 56 }.Draw(height, offset, over: fill =>
        {
            fill(1, 470, 56, 170, height);
            fill(0.93, 480, 76 + sway, 140, 110);
            for (var line = 0; line < 4; line++) fill(0.1, 494, 90 + sway + line * 24, 60 + line * 9, 10);
        });
        var picture = new LongPicture(new ScrollFrame(Draw(Height, 0, 0)), 1);
        var offset = 0;
        for (var i = 1; i <= 40; i++) picture.Add(new ScrollFrame(Draw(Height, offset += 11 + i * 17 % 40, i * 7 % 3 == 0 ? 1 : 0)), i / 30.0);
        picture.Add(new ScrollFrame(Draw(Height, offset, 0)), 3);
        Assert.Empty(RowsApart(picture.Picture(), Draw(Height + offset, 0, 0)));
    }

    /// <summary>
    /// On Windows a window has a thin edge all the way down, past the title bar too, which was taken
    /// for the bare strip: the end of the title bar was painted over, half of its close button with it.
    /// </summary>
    [Fact]
    public void KeepsTheTitleBarAboveTheScrollBar()
    {
        PixelImage Draw(int height, int offset) => new ScrollWindow { Header = 56, Gutter = true }.Draw(height, offset, over: fill =>
        {
            fill(0.89, 0, 0, ScrollWindow.Width, 30);
            fill(0.05, 618, 10, 11, 11);
            fill(0.38, 639, 0, 1, height);
        });
        var picture = new LongPicture(new ScrollFrame(Draw(Height, 0)), 1);
        for (var i = 1; i <= 20; i++) picture.Add(new ScrollFrame(Draw(Height, i * 60)), i / 30.0);
        Assert.Empty(RowsApart(picture.Picture(), Draw(Height + 1200, 0)).Where(y => y < 30));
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
    /// The lists beside an article that stay under the header left slices of themselves all the way
    /// down, and with a quick flick they took the lines between them for one thing with themselves.
    /// </summary>
    [Theory]
    [InlineData(23, false)]
    [InlineData(23, true)]
    [InlineData(61, true)]
    [InlineData(97, true)]
    public void LeavesAListThatStaysAtTheTop(int step, bool both)
    {
        const int header = 56;
        PixelImage Image(int offset, bool list = true, int tall = Height) => new ScrollWindow { Header = header }.Draw(tall, offset, over: fill =>
        {
            fill(1, 0, header, 200, tall - header);
            if (both) fill(1, 500, header, 140, tall - header);
            if (!list) return;
            for (var item = 0; item < 22; item++)
                for (var word = 0; word < 1 + item % 3; word++) fill(0.3, 40 + word * 34, 63 + item * 20, 14 + (item * 37 + word * 11) % 18, 9);
            for (var item = 0; both && item < 9; item++) fill(0.3, 520, 63 + item * 24, 40 + item * 37 % 50, 9);
        });
        ScrollFrame Frame(int offset) => new(Image(offset));
        var picture = new LongPicture(Frame(0), 1);
        var end = 1380 / step * step;
        for (var i = 1; i <= end / step; i++) picture.Add(Frame(i * step), i / 60.0);
        picture.Add(Frame(end), 3);
        var below = new Rect(0, Height, ScrollWindow.Width, end - 420);
        Assert.Empty(RowsApart(picture.Picture().Cropping(below)!, Image(0, false, Height + end).Cropping(below)!));
        Assert.Empty(RowsApart(picture.Picture().Cropping(new Rect(0, 0, ScrollWindow.Width, Height))!, Image(0)));
    }

    /// <summary>
    /// A header and lists that go along at first and then stick go less far than the page in the frame
    /// in which they do. Nothing explained that frame, nor any after it. With few words between the
    /// lists, their rows were taken for bars, and words were left out.
    /// </summary>
    [Theory]
    [InlineData(30, 1)]
    [InlineData(50, 1)]
    [InlineData(90, 1)]
    [InlineData(30, 3)]
    [InlineData(50, 3)]
    [InlineData(90, 3)]
    public void FollowsThePageAsItsSidesStick(int step, int every)
    {
        static PixelImage Image(int offset, int every, int tall = Height) => PixelImage.Draw(ScrollWindow.Width, tall, canvas =>
        {
            var stuck = Math.Max(0, 70 - offset);
            using var paint = new SKPaint { IsAntialias = false };
            void Fill(double gray, int x, int y, int width, int height)
            {
                var tone = (byte)(gray * 255);
                paint.Color = new SKColor(tone, tone, tone);
                canvas.DrawRect(SKRect.Create(x, y, width, height), paint);
            }
            Fill(1, 0, 0, 640, tall);
            for (var line = 0; line < 90; line += every)
                for (var word = 0; word < 4; word++)
                    Fill((line * 7 + word * 3) % 8 / 16.0, 220 + word * 62 + line * 5 % 9, 130 + line * 24 - offset, 18 + (line * 13 + word * 29) % 38, 10);
            Fill(1, 0, stuck, 200, tall);
            Fill(1, 490, stuck, 150, tall);
            for (var item = 0; item < 24; item++)
                for (var word = 0; word < 1 + item % 3; word++) Fill(0.3, 30 + word * 44, stuck + 60 + item * 20, 16 + (item * 37 + word * 11) % 24, 9);
            for (var item = 0; item < 10; item++) Fill(0.3, 510, stuck + 60 + item * 22, 40 + item * 37 % 60, 9);
            Fill(0.9, 0, stuck, 640, 44);
            Fill(0.2, 20, stuck + 14, 90, 14);
            Fill(0.2, 300, stuck + 14, 180, 14);
        });
        var picture = new LongPicture(new ScrollFrame(Image(0, every)), 1);
        var end = 900 / step * step;
        for (var i = 1; i <= end / step; i++) Assert.Equal(LongPicture.Progress.Followed, picture.Add(new ScrollFrame(Image(i * step, every)), i / 60.0));
        picture.Add(new ScrollFrame(Image(end, every)), 3);
        Assert.Equal(end, picture.Place);
        var page = new Rect(208, 120, 272, 360 + end);
        Assert.Empty(RowsApart(picture.Picture().Cropping(page)!, Image(0, every, Height + end).Cropping(page)!));
    }

    /// <summary>
    /// A photo that comes in at the bottom has more to go by than all the words above it, and those
    /// were outvoted: a quick flick then lost its place.
    /// </summary>
    [Fact]
    public void FollowsTheWordsWhenAPhotoComesIn()
    {
        static ScrollFrame Frame(int offset) => new(PixelImage.Draw(ScrollWindow.Width, Height, canvas =>
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = new SKColor(51, 51, 51), IsAntialias = false };
            for (var line = 0; line < 7; line++)
                for (var word = 0; word < 5; word++)
                    canvas.DrawRect(SKRect.Create(40 + word * 90 + line * 7, 160 + line * 34 - offset, 20 + (line * 5 + word * 3) % 7 * 7, 9), paint);
            for (var y = 0; y < 100; y++)
                for (var x = 0; x < 80; x++)
                {
                    var tone = (byte)((y * 7919 + x * 104729 + y * x * 31) % 97 * 255 / 97);
                    paint.Color = new SKColor(tone, tone, tone);
                    canvas.DrawRect(SKRect.Create(x * 8, 480 + y * 4 - offset, 8, 4), paint);
                }
        }));
        Assert.Equal(ScrollStep.Moved(130), Frame(130).Step(Frame(0), 60));
        // Once the place is lost, so few words may be others that look the same, further down.
        var picture = new LongPicture(Frame(0), 1);
        Assert.Equal(LongPicture.Progress.Lost, picture.Add(Frame(420), 1));
        Assert.Equal(LongPicture.Progress.Lost, picture.Add(Frame(130), 2));
    }

    /// <summary>
    /// While a page goes fast, a browser puts each photo on the row nearest to it. With some of them a
    /// row further than the words, not enough fitted and the place was lost.
    /// </summary>
    [Fact]
    public void FollowsPhotosThatAreARowOff()
    {
        var number = 7u;
        var tones = Enumerable.Range(0, 8 * 150 * 8).Select(_ => (number = unchecked(number * 1_664_525 + 1_013_904_223)) >> 24).ToArray();
        ScrollFrame Frame(int offset, int off) => new(PixelImage.Draw(ScrollWindow.Width, Height, canvas =>
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { IsAntialias = false };
            for (var photo = 0; photo < 8; photo++)
                for (var y = 0; y < 150; y++)
                    for (var x = 0; x < 8; x++)
                    {
                        var tone = (byte)tones[(photo * 150 + y) * 8 + x];
                        paint.Color = new SKColor(tone, tone, tone);
                        var top = photo / 4 * 320 + 20 + y * 2 - offset + (photo % 2 == 0 ? 0 : off);
                        canvas.DrawRect(SKRect.Create(photo % 4 * 160 + 16 + x * 16, top, 16, 2), paint);
                    }
        }));
        var step = Frame(160, 1).Step(Frame(0, 0), 90);
        Assert.True(step == ScrollStep.Moved(160) || step == ScrollStep.Moved(159), $"{step}");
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

    /// <summary>
    /// An ad that opens pushes everything below it down. Half of the words were kept from before
    /// and half from after.
    /// </summary>
    [Theory]
    [InlineData(9, 14, 0)]
    [InlineData(40, 14, 0)]
    [InlineData(120, 14, 0)]
    [InlineData(120, 90, 0)]
    [InlineData(40, 30, 4)]
    [InlineData(0, 14, 0)]
    [InlineData(0, 90, 0)]
    public void StaysWholeWhenThePageMakesRoom(int speed, int gap, int steps)
    {
        const int ad = 760;
        static PixelImage Image(int offset, int open, int tall = Height)
        {
            var from = ad - offset;
            using var above = new ScrollWindow().Draw(tall, offset).ToSkImage();
            using var below = new ScrollWindow().Draw(tall, offset - 60 - open).ToSkImage();
            return PixelImage.Draw(ScrollWindow.Width, tall, canvas =>
            {
                canvas.DrawImage(above, 0, 0);
                canvas.Save();
                canvas.ClipRect(new SKRect(0, from + 60 + open, ScrollWindow.Width, tall));
                canvas.DrawImage(below, 0, 0);
                canvas.Restore();
                using var paint = new SKPaint { Color = new SKColor(217, 217, 217), IsAntialias = false };
                canvas.DrawRect(SKRect.Create(0, from, ScrollWindow.Width, 60 + open), paint);
            });
        }
        // It opens once the words below it are halfway up the window.
        foreach (var opens in new[] { 500, 560, 640 })
        {
            var picture = new LongPicture(new ScrollFrame(Image(0, 0)), 1);
            int offset = 0, open = 0;
            var now = 0.0;
            void Add() => picture.Add(new ScrollFrame(Image(offset, open)), now += 1.0 / 60);
            while (offset < opens) { offset += Math.Min(Math.Max(speed, 20), opens - offset); Add(); }
            if (speed == 0) for (var i = 0; i < 4; i++) Add();
            for (var step = 1; step <= Math.Max(1, steps); step++) { open = gap * step / Math.Max(1, steps); offset += speed; Add(); }
            if (speed == 0) for (var i = 0; i < 4; i++) Add();
            while (offset < 1400) { offset += Math.Min(Math.Max(speed, 20), 1400 - offset); Add(); }
            now += 1;
            Add();
            // What opened as the last of it left the window may be missing, but never a word.
            var missing = Height + 1400 - picture.Rows;
            Assert.True(missing == 0 || missing <= gap && opens == 640 || opens == 500 && speed == 120, $"{missing} rows missing, opened at {opens}");
            Assert.Empty(RowsApart(picture.Picture(), Image(0, gap - missing, picture.Rows)));
        }
    }

    /// <summary>
    /// A line of news that moves up by itself was taken for the page moving, and all that followed
    /// lay that much too low.
    /// </summary>
    [Fact]
    public void AThingThatMovesOnAPageAtRestIsNotThePage()
    {
        static ScrollFrame Frame(int offset, int news)
        {
            using var page = new ScrollWindow { Header = 40 }.Draw(Height, offset).ToSkImage();
            return new ScrollFrame(PixelImage.Draw(ScrollWindow.Width, Height, canvas =>
            {
                canvas.DrawImage(page, 0, 0);
                canvas.ClipRect(SKRect.Create(300, 628 - offset, 200, 72));
                canvas.Clear(SKColors.White);
                using var paint = new SKPaint { Color = new SKColor(26, 26, 26), IsAntialias = false };
                for (var line = 0; line < 12; line++)
                    canvas.DrawRect(SKRect.Create(304 + line * 31 % 50, 611 - offset + line * 18 - news, 90 + line * 17 % 50, 9), paint);
            }));
        }
        Assert.Equal(ScrollStep.Still, Frame(400, 7).Step(Frame(400, 0), 8));
        // The page itself is followed all the same.
        Assert.Equal(ScrollStep.Moved(12), Frame(412, 7).Step(Frame(400, 0), 8));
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
