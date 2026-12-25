using static Snapario.Core.ScreenBox;
using static Snapario.Core.Tests.PictureDrawing;

namespace Snapario.Core.Tests;

[Collection("PictureStatics")]
public class ReadingTests
{
    /// <summary>Lines of words 8 points a letter, one under the other.</summary>
    static List<Reading.Line> Lines(string[] texts, double step = 20, double size = 16) =>
        texts.Select((text, row) =>
        {
            double x = 40;
            var words = text.Split(' ');
            var rects = words.Select(word =>
            {
                var rect = new Rect(x, 100 + row * step, word.Length * 8, 12);
                x += word.Length * 8 + 5;
                return rect;
            }).ToList();
            return new Reading.Line(rects.Skip(1).Aggregate(rects[0], (all, r) => all.Union(r)), rects)
            {
                Shapes = words.Select(w => new Reading.Shape(w)).ToList(),
                Size = size,
                Letters = words.Sum(w => w.Length),
            };
        }).ToList();

    static List<int> Parts(List<Reading.Line> lines) => Reading.Paragraphs(lines, []).Select(p => p.Count).ToList();

    [Fact]
    public void LinesThatRanOutOfRoomAreOneParagraphAndAListIsNot()
    {
        Assert.Equal([3], Parts(Lines(["Some sentence goes on until there", "is no more room for another word", "and then it ends."])));
        Assert.Equal([1, 1, 1, 1], Parts(Lines(["Getting started", "Installation guide", "Frequently asked questions", "Release notes"], step: 26)));
    }

    [Fact]
    public void FigureSetApartFromTheLineAboveIsAFactOfItsOwn()
    {
        Assert.Equal([1, 1], Parts(Lines(["Ciao Florentina", "2 hrs 17 mins"], step: 26)));
        // A price under the name of what it is for, which a click on it used to take along.
        Assert.Equal([1, 1], Parts(Lines(["Archive crew", "€60 EUR"], step: 26)));
    }

    [Fact]
    public void LineBehindAnIconDoesNotGoOnFromTheOneAbove()
    {
        var rows = Lines(["One shared agent for marketing teams", "design tools and marketing"]);
        rows[1] = rows[1] with { Marked = true };
        Assert.Equal([1, 1], Parts(rows));
    }

    /// <summary>Links of a menu stand only a little further apart than the words of one of them.</summary>
    [Fact]
    public void LinksOfAMenuArePartedAndWordsAreNot()
    {
        (Rect Rect, int Letters)[] menu = [(new Rect(0, 0, 40, 12), 5), (new Rect(44, 0, 47, 12), 6), (new Rect(107, 0, 62, 12), 7)];
        var widest = Reading.WidestGap(menu, size: 16);
        Assert.Equal([2, 1], Reading.Split(menu.Select(m => m.Rect).ToList(), widest).Select(p => p.Count));
    }

    [Fact]
    public void WritingTakesOnlyTheRoomThereIs()
    {
        var block = new Rect(100, 100, 200, 14);
        Assert.Equal(SmartSelect.Air, Reading.Room(block, [block]));
        var near = Reading.Room(block, [block, new Rect(100, 118, 200, 14)]);
        Assert.True(near < 4 && near >= 1);
    }

    /// <summary>A card whose photo fills its top has no edge of one colour. Its sides go on below the photo.</summary>
    [Fact]
    public void CardIsFoundFromThePhotoOnTopOfIt()
    {
        Rect card = new(60, 20, 240, 250), photo = new(60, 20, 240, 110);
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.95);
            pen.Fill(0, 0, 600, 300);
            pen.FillColor = Pen.Gray(1);
            pen.Fill(card);
            pen.Grain(photo, baseLevel: 0.45);
        });
        var page = Reading.Page.Make(image, new Size(image.Width, image.Height))!;
        Assert.Contains(page.Cards([new ScreenBox(photo, Kinds.Picture)]), b => b.Rect.IsClose(card, 2));
        // The blank above a card has no sides, so it is not the top of one.
        Assert.Empty(page.Cards([new ScreenBox(new Rect(320, 20, 200, 60), Kinds.Surface)]));
    }

    /// <summary>
    /// In a terminal the blank between words is wider than in other writing, so every word was
    /// picked by itself. The ink of narrow letters leaves it uneven, the steps from word to word do not.
    /// </summary>
    [Fact]
    public void WordsOfATerminalLineStayTogetherAndItsColumnsDoNot()
    {
        static (Rect Rect, int Letters)[] Row(int[] letters, int[] starts) =>
            letters.Zip(starts, (l, s) => (new Rect(s * 8 + 1, 0, l * 8 - 2.5, 12), l)).ToArray();
        static List<int> Parts((Rect Rect, int Letters)[] words, double? cell = null) =>
            Reading.Split(words.Select(w => w.Rect).ToList(), Reading.WidestGap(words, size: 15, cell: cell)).Select(p => p.Count).ToList();
        var line = Row([3, 4, 2, 6, 5], [0, 4, 9, 12, 19]);
        Assert.Equal(8, Reading.EvenStep(line));
        Assert.Equal([5], Parts(line));
        Assert.Equal([5, 1], Parts(Row([3, 4, 2, 6, 5, 4], [0, 4, 9, 12, 19, 29])));
        // Too short to tell by itself, so it goes by the lines round it.
        Assert.Null(Reading.EvenStep(Row([6, 4], [0, 7])));
        Assert.Equal([2], Parts(Row([6, 4], [0, 7]), cell: 8));
    }

    /// <summary>
    /// Prevents: the screen of a computer picked without the stand it is drawn on, since only the
    /// screen has the grain of a photo. A caption right under a photo must stay its own.
    /// </summary>
    [Fact]
    public void APictureTakesWhatIsDrawnAgainstIt()
    {
        static ScreenBox Box(Rect rect, Kinds kind, bool? writing = null) => new(rect, kind) { IsWriting = writing };
        Rect screen = new(100, 100, 80, 50), neck = new(132, 152, 16, 10), foot = new(120, 163, 40, 5);
        var drawn = Reading.Whole([Box(screen, Kinds.Picture), Box(neck, Kinds.Content, false), Box(foot, Kinds.Content, false)]);
        Assert.Equal([screen.Union(neck).Union(foot)], drawn.Select(b => b.Rect));
        Assert.Equal(Kinds.Picture, drawn[0].Kind);

        var caption = Box(new Rect(100, 152, 70, 12), Kinds.Content, true);
        var beside = Box(new Rect(182, 100, 60, 50), Kinds.Content, false);
        var apart = Reading.Whole([Box(screen, Kinds.Picture), caption, beside]);
        Assert.Contains(apart, b => b.Kind == Kinds.Picture && b.Rect == screen);
        Assert.Equal(3, apart.Count);
    }

    /// <summary>
    /// Prevents: a wall or a window in a photo picked as a button, because it is flat and has
    /// straight edges. A tag with a word on it and a round button stay.
    /// </summary>
    [Fact]
    public void AFlatPatchOfAPhotoIsNoButton()
    {
        static ScreenBox Flat(Rect rect, double radius) => new(rect, Kinds.Surface) { CornerRadius = radius };
        ScreenBox wall = Flat(new(100, 90, 74, 43), 0), tag = Flat(new(48, 228, 90, 22), 0);
        ScreenBox pill = Flat(new(60, 54, 120, 32), 16), outside = Flat(new(360, 90, 74, 43), 0);
        var kept = Reading.WithoutPatches([wall, tag, pill, outside], [new(40, 40, 300, 220)], [new(54, 232, 40, 12)]);
        Assert.Equal([tag.Rect, pill.Rect, outside.Rect], kept.Select(b => b.Rect));
    }

    /// <summary>A text reader that says where the words are, as the system's reader would.</summary>
    sealed class FakeReader(params TextLine[] lines) : ITextReader
    {
        public IReadOnlyList<TextLine> Read(PixelImage image) => lines;
    }

    /// <summary>Not in the Mac tests, which cannot run the system's reader off a made-up picture: the words come from a fake one.</summary>
    [Fact]
    public async Task WordsFromATextReaderBecomeOneLineWithItsRoom()
    {
        // Three words of thin strokes, 8 points to a letter, on a line of their own.
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            double at = 40;
            foreach (var letters in new[] { 5, 5, 3 })
            {
                for (var i = 0; i < letters; i++) pen.Fill(at + i * 8, 40, 2, 12);
                at += letters * 8;
            }
        });
        var size = new Size(600, 300);
        TextWord Word(string text, double x, double width) => new(text, new Rect(x / 600, 40.0 / 300, width / 600, 12.0 / 300));
        var previous = Reading.Reader;
        Reading.Reader = new FakeReader(new TextLine([Word("Hello", 40, 34), Word("world", 80, 34), Word("foo", 120, 18)]));
        try
        {
            var boxes = ScreenBoxes.Find(image, size);
            var read = await ScreenBoxes.Read(boxes, image, size);
            var line = read.FirstOrDefault(b => b.Kind == Kinds.Content && b.Room != null);
            Assert.True(line.Rect.IsClose(new Rect(40, 40, 98, 12), 3), string.Join(", ", read.Select(b => b.Rect)));
        }
        finally
        {
            Reading.Reader = previous;
        }
    }

    [Fact]
    public async Task WithNoTextReaderTheBoxesStayAsTheGapsMadeThem()
    {
        var image = Canvas(pen =>
        {
            pen.FillColor = Pen.Gray(0.1);
            for (var i = 0; i < 12; i++) pen.Fill(40 + i * 8, 40, 5, 12);
        });
        var previous = Reading.Reader;
        Reading.Reader = null;
        try
        {
            var boxes = ScreenBoxes.Find(image, new Size(600, 300));
            Assert.Equal(boxes, await ScreenBoxes.Read(boxes, image, new Size(600, 300)));
        }
        finally
        {
            Reading.Reader = previous;
        }
    }
}
