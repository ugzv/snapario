using SkiaSharp;

namespace Snapario.Core.Tests;

/// <summary>Finding private details and naming pictures, with a made-up text reader, face finder and model.</summary>
[Collection("PictureStatics")]
public class PicturePrivateTests : IDisposable
{
    readonly PictureFolder folder = new();
    readonly ITextReader? reader = Reading.Reader;
    readonly IFaceFinder? faces = PrivateDetails.Faces;
    readonly ILanguageModel? model = Namer.Model;
    readonly string? fullName = PrivateDetails.FullUserName;

    public void Dispose()
    {
        (Reading.Reader, PrivateDetails.Faces, Namer.Model, PrivateDetails.FullUserName) = (reader, faces, model, fullName);
        folder.Dispose();
    }

    sealed class Reader(params TextLine[] lines) : ITextReader
    {
        public int Reads;
        public IReadOnlyList<TextLine> Read(PixelImage image)
        {
            Reads++;
            return lines;
        }
    }

    sealed class Model(Func<string, string?> answer, bool ready = true) : ILanguageModel
    {
        public int Calls;
        public bool IsReady => ready;
        public Task<string?> Respond(string instructions, string prompt)
        {
            Calls++;
            return Task.FromResult(answer(prompt));
        }
    }

    sealed class SkinFinder : IFaceFinder
    {
        /// <summary>The face is the one patch of skin colour in the picture it is shown.</summary>
        public IReadOnlyList<Rect> Faces(PixelImage image)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1;
            for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                    if (Pictures.At(image, x, y) == new SKColor(204, 153, 128)) { minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); }
            return maxX < 0 ? [] : [new Rect(minX, minY, maxX - minX + 1, maxY - minY + 1)];
        }
    }

    static TextWord Word(string text, double x, double y, double w, double h = 20) =>
        new(text, new Rect(x / 600, y / 300, w / 600, h / 300));

    /// <summary>A page with dark bars where the words are, so letters can be measured.</summary>
    string Page(params Rect[] bars)
    {
        var image = PictureDrawing.Canvas(pen =>
        {
            pen.FillColor = Pen.Plain(0.1);
            foreach (var bar in bars) pen.Fill(bar);
        });
        return folder.Item(image).Url;
    }

    /// Prevents the same picture being read again for hiding, naming, placing and grouping, and
    /// a picture that was changed on disk being answered from what it said before.
    [Fact]
    public void ThePicturesTextIsReadOnceUntilTheFileChanges()
    {
        var path = Page();
        var reader = new Reader(new TextLine([Word("one", 40, 100, 40)]));
        Reading.Reader = reader;
        Assert.Equal("one", PrivateDetails.Text(path));
        Assert.Equal("one", PrivateDetails.Text(path));
        Assert.Equal(1, reader.Reads);
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddMinutes(1));
        Assert.Equal("one", PrivateDetails.Text(path));
        Assert.Equal(2, reader.Reads);
        // Only the newest forty are kept.
        var others = Enumerable.Range(0, 41).Select(n => Path.Combine(Path.GetDirectoryName(path)!, $"copy{n}.png")).ToList();
        foreach (var other in others) File.Copy(path, other);
        foreach (var other in others) PrivateDetails.Text(other);
        Assert.Equal(43, reader.Reads);
        PrivateDetails.Text(path);
        Assert.Equal(44, reader.Reads);
    }

    [Fact]
    public async Task AnEmailInALineIsFoundWhereItsWordStandsAndShownAsAStandIn()
    {
        var path = Page(new Rect(40, 100, 80, 20), new Rect(140, 100, 200, 20), new Rect(360, 100, 40, 20));
        Reading.Reader = new Reader(new TextLine([Word("Contact", 40, 100, 80), Word("anna@example.com", 140, 100, 200), Word("now", 360, 100, 40)]));
        var found = (await PrivateDetails.Find(PrivacyLevel.Details, path))!;
        var area = Assert.Single(found);
        Assert.Equal("name@example.com", area.StandIn);
        Assert.InRange(area.X * 600, 139, 141);
        Assert.InRange(area.Width * 600, 199, 201);
        // Taller than the letters, so no edge shows above or below it.
        Assert.True(area.Y * 300 < 100 && (area.Y + area.Height) * 300 > 120);
    }

    [Fact]
    public async Task APartOfAWordGetsOnlyThatPartOfItsWidth()
    {
        var path = Page(new Rect(40, 100, 200, 20));
        Reading.Reader = new Reader(new TextLine([Word("name:anna@example.com", 40, 100, 200)]));
        var area = Assert.Single((await PrivateDetails.Find(PrivacyLevel.Details, path))!);
        // "name:" is 5 of 21 letters, so the email starts a fifth of the way in.
        Assert.InRange(area.X * 600, 40 + 200 * 5 / 21.0 - 1, 40 + 200 * 5 / 21.0 + 1);
    }

    [Fact]
    public async Task APictureThatCannotBeReadIsNotTheSameAsOneWithNothingPrivateInIt()
    {
        var path = Page();
        Reading.Reader = null;
        Assert.Null(await PrivateDetails.Find(PrivacyLevel.Details, path));
        Assert.Null(PrivateDetails.Text(path));
        Reading.Reader = new Reader();
        Assert.Empty((await PrivateDetails.Find(PrivacyLevel.Details, path))!);
        Assert.Null(await PrivateDetails.Find(PrivacyLevel.Details, folder.Combine("missing.png")));
        Reading.Reader = new Reader(new TextLine([Word("one", 0, 0, 10), Word("two", 20, 0, 10)]), new TextLine([Word("three", 0, 40, 10)]));
        Assert.Equal("one two\nthree", PrivateDetails.Text(path));
    }

    [Fact]
    public async Task TheUsersOwnNameIsFoundAndNotCountedAsAnotherPerson()
    {
        PrivateDetails.FullUserName = "Zed Quux";
        var path = Page(new Rect(40, 100, 80, 20), new Rect(140, 100, 90, 20), new Rect(300, 100, 100, 20));
        Reading.Reader = new Reader(new TextLine([Word("Hello", 40, 100, 80), Word("Zed", 140, 100, 40), Word("Quux", 190, 100, 40), Word("Mira", 300, 100, 50), Word("Stone", 350, 100, 50)]));
        Namer.Model = new Model(_ => """{"names": ["Mira Stone", "Zed Quux"]}""");
        var both = (await PrivateDetails.Find(PrivacyLevel.Details | PrivacyLevel.People, path))!;
        var own = Assert.Single(both, a => a.Person != true);
        Assert.Equal("Your Name", own.StandIn);
        var person = Assert.Single(both, a => a.Person == true);
        Assert.Equal("Person 1", person.StandIn);
        Assert.InRange(person.X * 600, 299, 301);
        // Without a model, a name in running text is not found.
        (Namer.Model, PrivateDetails.Faces) = (null, new SkinFinder());
        Assert.DoesNotContain((await PrivateDetails.Find(PrivacyLevel.People, path))!, a => a.Person == true);
    }

    /// Prevents: a picture nobody could check for names, or could not read, being called clean and let out.
    [Fact]
    public async Task ASearchThatCannotBeMadeIsNotOneThatFoundNothing()
    {
        var path = Page(new Rect(40, 100, 80, 20));
        Reading.Reader = new Reader(new TextLine([Word("Hello", 40, 100, 80)]));
        (Namer.Model, PrivateDetails.Faces) = (null, null);
        Assert.Null(await PrivateDetails.Find(PrivacyLevel.People, path));
        Assert.Null(await PrivateDetails.Find(PrivacyLevel.Details | PrivacyLevel.People, path));
        Assert.Empty((await PrivateDetails.Find(PrivacyLevel.Details, path))!);
        Reading.Reader = new FailingReader();
        Assert.Null(await PrivateDetails.Find(PrivacyLevel.Details, path));
    }

    /// <summary>Reads each dark bar of what it is shown as one address, cut ones too, as a real reader would.</summary>
    sealed class BarReader : ITextReader
    {
        public IReadOnlyList<TextLine> Read(PixelImage image)
        {
            var found = new List<TextLine>();
            var from = -1;
            for (var y = 0; y <= image.Height; y++)
            {
                var dark = y < image.Height && Pictures.At(image, 45, y).Red < 128;
                if (dark && from < 0) from = y;
                if (dark || from < 0) continue;
                found.Add(new TextLine([new TextWord("anna@example.com", new Rect(40.0 / image.Width, (double)from / image.Height, 200.0 / image.Width, (double)(y - from) / image.Height))]));
                from = -1;
            }
            return found;
        }
    }

    // Prevents: addresses in a long page left in sight, or covered twice where two stretches meet.
    [Fact]
    public async Task FindsEveryLineOfALongPageOnce()
    {
        // Well inside a stretch, across the end of one, and in the part two of them share.
        int[] tops = [100, 1490, 2730, 4900];
        var path = folder.Item(PixelImage.Draw(600, 5000, canvas =>
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black };
            foreach (var top in tops) canvas.DrawRect(SKRect.Create(40, top, 200, 20), paint);
        })).Url;
        Reading.Reader = new BarReader();

        var found = await PrivateDetails.Find(PrivacyLevel.Details, path);

        Assert.Equal(tops.Length, found!.Count);
        foreach (var (area, top) in found.OrderBy(a => a.Rect.MinY).Zip(tops))
            Assert.InRange(area.Rect.MidY * 5000, top, top + 20);
    }

    sealed class FailingReader : ITextReader
    {
        public IReadOnlyList<TextLine> Read(PixelImage image) => throw new InvalidOperationException();
    }

    [Fact]
    public void AProfilePictureBesideAHiddenNameIsFoundWhereItsFaceIs()
    {
        PrivateDetails.Faces = new SkinFinder();
        var image = PictureDrawing.Canvas(pen =>
        {
            pen.FillColor = Pen.Srgb(0.2, 0.3, 0.8);
            pen.Fill(100, 100, 48, 48);
            pen.FillColor = Pen.Srgb(0.8, 0.6, 0.5);
            pen.Fill(112, 112, 24, 24);
            pen.FillColor = Pen.Plain(0.1);
            pen.Fill(160, 114, 140, 20);
        });
        var name = new HiddenArea(new Rect(160.0 / 600, 114.0 / 300, 140.0 / 600, 20.0 / 300), "Your Name");
        var pixels = new PrivateDetails.Pixels("unused", image);
        var found = Assert.Single(PrivateDetails.Avatars([name], pixels));
        Assert.True(found.Face == true && found.Person is null);
        Assert.True(found.Rect.ScaledTo(new Size(600, 300)).IsClose(new Rect(100, 100, 48, 48), 1));
        Assert.True(Assert.Single(PrivateDetails.Avatars([name], pixels, person: true)).Person == true);
        Assert.Empty(PrivateDetails.Avatars([], pixels));
        // A face somewhere else on the page is not a profile picture of this name.
        var far = new HiddenArea(new Rect(0.8, 0.8, 0.1, 0.05), "Your Name");
        Assert.Empty(PrivateDetails.Avatars([far], pixels));
        // Without a face finder no photo is found.
        PrivateDetails.Faces = null;
        Assert.Empty(PrivateDetails.Avatars([name], pixels));
    }

    [Fact]
    public void TheSamePhotoShownAgainElsewhereIsHiddenToo()
    {
        PrivateDetails.Faces = new SkinFinder();
        // One avatar beside the name, and the same one in a corner, with no name there.
        var image = PictureDrawing.Canvas(pen =>
        {
            foreach (var (x, y) in new[] { (100, 100), (520, 20) })
            {
                pen.FillColor = Pen.Srgb(0.2, 0.3, 0.8);
                pen.Fill(x, y, 48, 48);
                pen.FillColor = Pen.Srgb(0.8, 0.6, 0.5);
                pen.Fill(x + 12, y + 12, 24, 24);
            }
            pen.FillColor = Pen.Plain(0.1);
            pen.Fill(160, 114, 140, 20);
        });
        var name = new HiddenArea(new Rect(160.0 / 600, 114.0 / 300, 140.0 / 600, 20.0 / 300), "Your Name");
        var found = PrivateDetails.Avatars([name], new PrivateDetails.Pixels("unused", image));
        Assert.Equal(2, found.Count);
        Assert.Contains(found, a => Math.Abs(a.X * 600 - 520) < 2);
    }

    [Fact]
    public async Task AModelThatAnswersInTheWrongShapeIsNotTrustedAndWhatItNamesIsMadeFileSafe()
    {
        var path = Page();
        var shot = new ShelfItem(path, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now, sourceApp: "Safari");
        var bare = new ShelfItem(path, ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario, DateTimeOffset.Now);
        Reading.Reader = new Reader(new TextLine([Word("Orders", 40, 100, 80)]));
        Namer.Model = new Model(_ => """{"name": "Orders: Open/Paid"}""");
        Assert.Equal("Orders - Open Paid", await Namer.Name(shot));
        Namer.Model = new Model(_ => "I would call it Orders");
        Assert.Null(await Namer.Name(bare));
        Namer.Model = new Model(_ => """{"name": 7}""");
        Assert.Null(await Namer.Name(bare));
        Namer.Model = new Model(_ => null);
        Assert.Null(await Namer.Name(bare));
        Namer.Model = new Model(_ => """{"name": "x"}""", ready: false);
        Assert.Null(await Namer.Name(bare));
        Assert.False(Namer.IsReady);
        // A picture with no text has nothing to go by.
        Reading.Reader = new Reader();
        Namer.Model = new Model(_ => """{"name": "x"}""");
        Assert.Null(await Namer.Name(bare));
    }

    [Fact]
    public async Task PeopleAreAskedForInPiecesAndOnlyAWholeFailureIsNull()
    {
        var calls = new List<string>();
        var model = new Model(prompt =>
        {
            calls.Add(prompt);
            return prompt.Contains("FAIL") ? "not json" : """{"names": ["Mira Stone", 5, "", "Jo"]}""";
        });
        Namer.Model = model;
        var line = new string('a', 500);
        // Four lines of 500 characters go in two pieces.
        var names = await Namer.People([line, line, line, line]);
        Assert.Equal(2, model.Calls);
        Assert.Equal(["Mira Stone", "Jo", "Mira Stone", "Jo"], names);
        // One piece failing leaves the rest.
        Assert.Equal(["Mira Stone", "Jo"], await Namer.People(["FAIL " + line, new string('b', 1190)]));
        // All of them failing is not the same as nobody named.
        Assert.Null(await Namer.People(["FAIL"]));
        Assert.Empty((await Namer.People([]))!);
        Namer.Model = new Model(_ => "{}", ready: false);
        Assert.Null(await Namer.People(["Mira Stone"]));
    }

    [Theory]
    [InlineData("""{"name": "Orders"}""", "Orders")]
    [InlineData("Here you go:\n```json\n{\"name\": \"Orders page\"}\n```", "Orders page")]
    [InlineData("{\"name\": ", null)]
    [InlineData("{\"nom\": \"x\"}", null)]
    [InlineData("[\"name\"]", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ANameIsOnlyTakenFromAJsonObjectWithAString(string? answer, string? expected) =>
        Assert.Equal(expected, Namer.ParseName(answer));

    [Fact]
    public void PeopleAreOnlyTakenFromAListOfShortPlainStrings()
    {
        Assert.Equal(["Anna", "@anna"], Namer.ParsePeople("""{"names": [" Anna ", "@anna", "", 3, null]}"""));
        Assert.Null(Namer.ParsePeople("""{"names": "Anna"}"""));
        Assert.Null(Namer.ParsePeople("{"));
        Assert.Empty(Namer.ParsePeople("""{"names": [""" + $"\"{new string('x', 200)}\"" + "]}")!);
    }
}
