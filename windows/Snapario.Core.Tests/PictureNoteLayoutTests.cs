using SkiaSharp;

namespace Snapario.Core.Tests;

public class PictureNoteLayoutTests
{
    static PixelImage White(int w = 600, int h = 300) => Pictures.Flat(w, h, SKColors.White);

    static Marker Note(double x, double y, string note, Marker.Sides? side = null)
    {
        var marker = new Marker(x, y, note);
        marker.Side = side;
        return marker;
    }

    static NoteLayout Layout(IReadOnlyList<Marker> markers, PixelImage image, double scale = 1, bool numbered = true) =>
        new(markers, image, image.Width, image.Height, scale, numbered);

    [Fact]
    public void TheFirstColourThePictureHasLittleOfWins()
    {
        Assert.Equal(NoteLayout.Palette[0], Layout([Note(0.5, 0.5, "x")], White()).Color);
        Assert.Equal(NoteLayout.Palette[1], Layout([Note(0.5, 0.5, "x")], Pictures.Flat(600, 300, NoteLayout.Palette[0])).Color);
        // With every colour in it, the one it has least of is taken.
        var all = PixelImage.Draw(600, 300, c =>
        {
            using var paint = new SKPaint();
            for (var i = 0; i < NoteLayout.Palette.Length; i++)
            {
                paint.Color = NoteLayout.Palette[i];
                c.DrawRect(i * 120 + (i == 2 ? 0 : 0), 0, i == 3 ? 100 : 120, 300, paint);
            }
        });
        Assert.Contains(Layout([Note(0.5, 0.5, "x")], all).Color, NoteLayout.Palette);
    }

    [Fact]
    public void TypeStaysReadableAfterShrinkingAndTheFinishedSizeIsKept()
    {
        Assert.Equal(22, NoteLayout.FontSizeFor(100, 1));
        Assert.Equal(30, NoteLayout.FontSizeFor(5000, 1));
        Assert.Equal(26, NoteLayout.FontSizeFor(1352, 1));
        // Shrunk to half, the size is chosen for the finished picture and scaled back to the full one.
        Assert.Equal(60, NoteLayout.FontSizeFor(4000, 0.5));
    }

    [Fact]
    public void NotesStayInsideThePictureOffTheirMarksAndOffEachOther()
    {
        var image = White();
        var box = new Marker(new Rect(40, 40, 120, 60), new Rect(0, 0, 600, 300), 8) { Note = "Make this one green please" };
        var corner = Note(0.985, 0.6, "Right edge");
        var low = Note(0.3, 0.97, "Right at the bottom edge");
        var arrow = Marker.Pointing(new Point(300, 100), new Size(600, 300), new Point(380, 200));
        arrow.Note = "Newest first?";
        Marker[] markers = [box, corner, low, arrow];
        var layout = Layout(markers, image);
        var bounds = new Rect(0, 0, 600, 300);
        var labels = layout.Notes.Where(n => n.Label is not null).ToList();
        Assert.Equal(4, labels.Count);
        foreach (var note in labels) Assert.True(bounds.Contains(note.Label!.Value), $"note {note.Number} inside");
        for (var a = 0; a < labels.Count; a++)
        {
            for (var b = a + 1; b < labels.Count; b++) Assert.False(labels[a].Label!.Value.Intersects(labels[b].Label!.Value), $"{a + 1} and {b + 1} apart");
            var number = new Rect(labels[a].Center.X - layout.Radius, labels[a].Center.Y - layout.Radius, layout.Radius * 2, layout.Radius * 2);
            Assert.False(labels[a].Label!.Value.Intersects(number), $"note {a + 1} off its number");
            if (labels[a].Box is Rect inside) Assert.False(labels[a].Label!.Value.Intersects(inside));
        }
    }

    [Fact]
    public void ANoteGoesToTheCalmSideAndKeepsASideThatWasChosen()
    {
        // Writing fills the right half, so the note beside a mark in the middle goes left.
        var image = PictureDrawing.Canvas(pen => pen.Grain(new Rect(300, 0, 300, 300)));
        Assert.Equal(Marker.Sides.Left, Layout([Note(0.5, 0.5, "A note")], image).Notes[0].Side);
        Assert.Equal(Marker.Sides.Right, Layout([Note(0.5, 0.5, "A note")], White()).Notes[0].Side);
        // The side it was typed on or dragged to stays.
        Assert.Equal(Marker.Sides.Below, Layout([Note(0.5, 0.5, "A note", Marker.Sides.Below)], image).Notes[0].Side);
    }

    [Fact]
    public void AMarkWithoutWordsGetsNoLabelAndAWideNoteWrapsToItsWidth()
    {
        var layout = Layout([Note(0.5, 0.5, "  \n "), Note(0.2, 0.2, string.Join(' ', Enumerable.Repeat("word", 80)))], White(300, 150));
        Assert.Null(layout.Notes[0].Label);
        var label = layout.Notes[1].Label!.Value;
        Assert.True(label.Width <= layout.Widest + layout.Inset.Width * 2 + 1);
        Assert.True(label.Height > layout.Radius * 4, "it wrapped");
    }

    [Fact]
    public void TheEditorAsksForTheLayoutOfTheSizeTheFinishedPictureHas()
    {
        var item = new ShelfItem("/x.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now, null, 4000, 2000);
        var options = new Annotator.Options(context: false, shrink: true);
        var layout = Annotator.NoteLayout([Note(0.5, 0.5, "a")], true, item, White(240, 120), options)!;
        Assert.Equal(NoteLayout.FontSizeFor(4000, 0.5), layout.FontSize);
        item.PixelWidth = null;
        Assert.Null(Annotator.NoteLayout([Note(0.5, 0.5, "a")], true, item, White(240, 120), options));
    }
}
