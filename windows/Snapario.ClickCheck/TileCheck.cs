using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;

sealed partial class Check
{
    // SNAPARIO_TILE_CHECK=1 runs this shelf alone, without a network or installed document apps.
    void RestoreFileTiles()
    {
        app.Kill();
        app.WaitForExit();
        var saved = new JsonArray();
        var files = Guid.NewGuid();
        var mixed = Guid.NewGuid();
        const string notes = "Notes.txt", itinerary = "Lisbon walking itinerary and hotel reservations.markdown";
        const string tram = "Yellow tram.jpg", view = "Miradouro at sunset.jpeg", costs = "Trip costs.csv";
        void Add(Guid set, string name, string? photo = null)
        {
            var path = Path.Combine(data, name);
            var item = new JsonObject
            {
                ["id"] = Guid.NewGuid(), ["setID"] = set, ["url"] = path, ["ownsFile"] = false,
                ["kind"] = photo is null ? "file" : "image", ["source"] = "dropped",
                ["sourceApp"] = "File Explorer", ["sourceBundleID"] = "explorer.exe",
                ["createdAt"] = DateTimeOffset.Now.AddMinutes(set == files ? -5 : -1).AddSeconds(saved.Count),
            };
            if (photo is null) File.WriteAllText(path, name == costs ? "Item,EUR\nTram,3" : "Meet in the square at ten.");
            else
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, "photos", photo + ".jpg"), path);
                using var image = Image.FromFile(path);
                item["pixelWidth"] = image.Width;
                item["pixelHeight"] = image.Height;
            }
            saved.Add(item);
        }
        Add(files, notes);
        Add(files, itinerary);
        Add(mixed, costs);
        Add(mixed, tram, "tram");
        Add(mixed, view, "viewpoint");
        File.WriteAllText(Path.Combine(data, "items.json"), saved.ToJsonString());
        Mouse.MoveTo(card.At(40, 100));
        app = Process.Start(app.StartInfo)!;
        var shelf = Wait(() => AppWindow("Snapario"), 15);
        if (!Expect(shelf is not null, "the saved file and photo sets reopen")) return;
        bool Visible(AutomationElement e) => !e.IsOffscreen && e.BoundingRectangle.Width > 0 && shelf!.BoundingRectangle.Contains(Middle(e));
        AutomationElement? Tile(string name) => shelf!.FindFirstDescendant(Find.ByAutomationId("item").And(Find.ByName(name)));
        foreach (var name in new[] { notes, itinerary, costs, tram, view })
        {
            var photo = name == tram || name == view;
            if (!Expect(Wait(() => Tile(name) is { } tile && Visible(tile) &&
                tile.Properties.ItemStatus.ValueOrDefault is string status &&
                (status == "Preview" || (!photo && status == "Icon")) && Drawn(tile), 8),
                $"{name} has a visible {(photo ? "photo preview" : "file icon or preview")}"))
            {
                Say($"Shelf at {shelf!.BoundingRectangle}");
                foreach (var item in shelf.FindAllDescendants(Find.ByAutomationId("item")))
                    Say($"Tile {item.Name} at {item.BoundingRectangle} status {item.Properties.ItemStatus.ValueOrDefault}, offscreen {item.IsOffscreen}");
            }
        }
        foreach (var name in new[] { notes, itinerary, costs })
            Expect(Wait(() => shelf!.FindAllDescendants(Find.ByAutomationId("fileName").And(Find.ByName(name))).Any(Visible)),
                $"the document label includes the full name and extension of {name}");
        Expect(Wait(() => shelf!.FindAllDescendants(Find.ByAutomationId("sourceAppIcon").And(Find.ByName("File Explorer")))
            .Any(icon => Visible(icon) && Drawn(icon))),
            "File Explorer's own app icon is visible");
        Pause(0.5);
        Picture("shelf-files", shelf!);
        if (Tile(itinerary) is { } document)
        {
            Glide(Middle(document));
            Pause(0.5);
            // The thumbnail can be smaller than its row. Use a single-line name as the
            // reference for line height and the shelf width for the inset at any scale.
            Rectangle Label(string name) => shelf!.FindAllDescendants(Find.ByAutomationId("fileName").And(Find.ByName(name)))
                .Where(Visible).Select(e => e.BoundingRectangle).OrderByDescending(rect => rect.Height).FirstOrDefault();
            var one = Label(notes);
            var wrapped = Label(itinerary);
            var inset = shelf!.BoundingRectangle.Right - wrapped.Right;
            Say($"One line {one}, itinerary {wrapped}, right inset {inset}");
            Expect(one.Height > 0 && wrapped.Height >= one.Height * 1.5 && inset >= shelf.BoundingRectangle.Width / 6,
                "the long document name uses two lines and stays clear of the remove button on hover");
            Picture("shelf-hover-document", shelf!);
        }
        foreach (var name in new[] { tram, view })
        {
            if (Tile(name) is not { } photo) continue;
            Glide(Middle(photo));
            Say($"Pointing at {name} at {Mouse.Position} in {photo.BoundingRectangle}");
            Expect(Wait(() => shelf!.FindAllDescendants(Find.ByControlType(ControlType.Text).And(Find.ByName(name)))
                .Any(label => Visible(label) && label.BoundingRectangle.Bottom <= photo.BoundingRectangle.Top)),
                $"hovering the photo shows {name} in the mixed set heading");
            Pause(0.3);
            Picture("shelf-hover-" + Path.GetExtension(name)[1..], shelf!);
        }
    }

    // A transparent placeholder can have the same size and automation status as a real icon.
    // Check inside its rim, without depending on the theme or the Windows file association.
    static bool Drawn(AutomationElement image)
    {
        using var capture = FlaUI.Core.Capturing.Capture.Element(image);
        var bitmap = capture.Bitmap;
        var light = 0;
        var dark = 765;
        for (var y = 2; y < bitmap.Height - 2; y += 2)
        for (var x = 2; x < bitmap.Width - 2; x += 2)
        {
            var c = bitmap.GetPixel(x, y);
            light = Math.Max(light, c.R + c.G + c.B);
            dark = Math.Min(dark, c.R + c.G + c.B);
        }
        return light - dark > 48;
    }
}
