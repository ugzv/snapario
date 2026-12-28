using System.Diagnostics;
using System.Text.Json.Nodes;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Conditions;
using FlaUI.Core.Definitions;
using FlaUI.Core.Input;
using FlaUI.Core.WindowsAPI;
using FlaUI.UIA3;
using Snapario.ClickCheck;
using static FlaUI.Core.WindowsAPI.VirtualKeyShort;

// Clicks through Snapario for Windows the way a person would: real keys, a real mouse, real drags
// between windows. It starts the app on a made-up shelf, captures and records only a window of its
// own, and judges each step by what lands on the shelf, on disk and on the clipboard. It needs the
// screen and the keyboard, so it runs in CI, where the runner has a desktop of its own.
//
//   Snapario.ClickCheck <Snapario.exe> [folder for pictures]
//
// Each line says what was checked. The exit code is the number of checks that failed.

if (args.Length < 1)
{
    Console.Error.WriteLine("Usage: Snapario.ClickCheck <Snapario.exe> [folder for pictures]");
    return 2;
}
Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
var check = new Check(Path.GetFullPath(args[0]), Path.GetFullPath(args.Length > 1 ? args[1] : "look"));
return check.Run();

sealed partial class Check(string exe, string look)
{
    // Software CPU emulation also slows the driver and Windows UI Automation.
    // Native runs keep their original response limits.
    static readonly bool Emulated = Environment.GetEnvironmentVariable("SNAPARIO_EMULATED") == "1";
    internal static TimeSpan Deadline(double seconds) => TimeSpan.FromSeconds(seconds * (Emulated ? 8 : 1));

    readonly string data = Path.Combine(Path.GetTempPath(), "snapario-clicks-" + Guid.NewGuid().ToString("N")[..8]);
    readonly UIA3Automation automation = new();
    ConditionFactory Find => automation.ConditionFactory;
    readonly List<string> failed = [];
    readonly List<string> lines = [];
    Process app = null!;
    Card card = null!;

    public int Run()
    {
        Directory.CreateDirectory(data);
        Directory.CreateDirectory(look);
        Mouse.MovePixelsPerMillisecond = 2;
        if (Emulated)
        {
            Say("Running under CPU emulation with longer UI Automation and input waits.");
            automation.ConnectionTimeout = Deadline(2);
        }
        var actions = Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true";
        if (actions && Environment.GetEnvironmentVariable("SNAPARIO_WAIT_FOR_WSL_PROMPT") == "true") WaitForFirstLogon();
        card = Card.Open();
        if (actions)
        {
            if (Environment.GetEnvironmentVariable("SNAPARIO_VISUAL_CHECK") == "1") EnableRunnerAnimations();
            // Windows 11 can open Start over a newly installed app on first logon.
            Keyboard.Type(ESCAPE);
        }
        card.Front();
        if (!Wait(() => card.Covers(card.At(40, 100))))
            throw new InvalidOperationException("The test desktop is covered before setup.");
        Mouse.Click(card.At(40, 100));
        Pause(0.5);
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        start.Environment["SNAPARIO_DATA"] = data;
        // Has it note what it does, and leave its windows in screen captures, so the pictures here
        // show them. Not with SNAPARIO_REAL_CAPTURE=1, which it gets from here as well.
        start.Environment["SNAPARIO_CHECK"] = "clicks";
        app = Process.Start(start) ?? throw new InvalidOperationException("Snapario did not start.");
        Say($"Started Snapario {app.Id} on {data}");

        Scenario("welcome", Welcome);
        if (Environment.GetEnvironmentVariable("SNAPARIO_UPDATE_TO") is { Length: > 0 } to) return LiveUpdate(start, to);
        if (Environment.GetEnvironmentVariable("SNAPARIO_TILE_CHECK") == "1")
        {
            Scenario("tiles", RestoreFileTiles);
            return Finish();
        }
        if (Environment.GetEnvironmentVariable("SNAPARIO_VISUAL_CHECK") == "1")
        {
            Scenario("browser", CaptureBrowserPages);
            return Finish();
        }
        Scenario("selection", SelectionOpensAndEscapeCloses);
        Scenario("slow clipboard", SlowClipboardDoesNotBlockCapture);
        Scenario("click", () => ClickTakesWhatIsUnderIt(mark: false));
        Scenario("drag", CtrlDragTakesTheArea);
        Scenario("window", SpaceTakesTheWindow);
        Scenario("held keys", ClickBeforeTheShortcutIsLetGo);
        Scenario("right click", RightClickOnlyCancels);
        Scenario("shelf", ShelfShowsThePictures);
        Scenario("menu", MenuClosesOnAClickElsewhere);
        Scenario("drag out", PictureDragsOut);
        Scenario("look closer", SpaceLooksCloser);
        Scenario("editor", EditorMarksAndKeeps);
        Scenario("compare", TwoPicturesCompared);
        Scenario("recording", RecordingLands);
        Scenario("busy window", BusyWindowStillCaptures);
        Scenario("locked clipboard", CaptureWithoutClipboard);
        Scenario("sources", OtherSourcesLand);
        Scenario("mark selection", () => ClickTakesWhatIsUnderIt(mark: true));
        Scenario("mark tools", EveryToolMarks);
        Scenario("vanish", AThingVanishesFromAPhoto);
        Scenario("vanish first", ThingsVanishBeforeThePicture);
        Scenario("scroll on", ScrollingOnMakesItLonger);
        Scenario("scrolling page", () => AskedForAScrollingPage(itself: false));
        Scenario("scroll key", SFollowsWhatIsLit);
        Scenario("scrolls itself", () => AskedForAScrollingPage(itself: true));
        Scenario("shortcuts", ShortcutCanBeChanged);
        Scenario("relaunch", SecondLaunchShowsExistingShelf);
        Scenario("saved shelf", RestoreAndDragSeveral);
        return Finish();
    }

    // MARK: Scrolling

    /// <summary>A screenshot of the page, then a few turns of the wheel: one long picture takes its place.</summary>
    void ScrollingOnMakesItLonger()
    {
        static bool Tells(string line) => line.Contains("[scroll] Watching") || line.Contains("[scroll] Ready to follow");
        int Watches() => Noted().Count(l => l.Contains("[scroll] Watching"));
        using var page = OpenPage();
        var before = Ids();
        var watches = Watches();
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
        if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "the selection opens")) return;
        Pause(0.6);
        Keyboard.Press(SPACE);
        Pause(0.3);
        Mouse.MoveTo(page.Middle);
        Pause(0.3);
        Mouse.Click();
        Keyboard.Release(SPACE);
        // Right away, as a person would: a little later it is only reading on. An emulated PC needs
        // seconds to start following, and the page would be out of reach by then.
        if (Emulated) Wait(() => Watches() > watches && Noted().Last(Tells).Contains("Ready to follow"), 1);
        else Pause(0.5);
        Scroll(10);
        var taken = WaitForNew(before);
        if (!Expect(taken is not null, "the screenshot lands as always")) return;
        var done = Wait(() => InApp("longDone"), 5);
        if (!Expect(done is not null, "scrolling on brings up the strip")) return;
        Shot("scrolling");
        Click(done);
        var longer = Wait(() => Items().FirstOrDefault(i => !before.Contains(i.Id) && i.Height > taken!.Height + 500), 15);
        Expect(longer is not null && longer.Width == taken!.Width, $"Done keeps one long picture ({longer?.Width}×{longer?.Height} from {taken!.Width}×{taken.Height})");
        Expect(Wait(() => Items().All(i => i.Id != taken!.Id), 5), "in the place of the short one");
    }

    /// <summary>With the shortcut: a click takes the whole window, and the picture ends with Enter, or at the page's end.</summary>
    void AskedForAScrollingPage(bool itself)
    {
        if (itself) Restart("autoScroll", true);
        using var page = OpenPage();
        var before = Ids();
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_5);
        if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "Ctrl+Shift+5 opens the selection with Scroll on")) return;
        Pause(0.6);
        Mouse.MoveTo(page.Middle);
        Pause(0.5);
        Shot("choosing-a-scrolling-page");
        Mouse.Click();
        if (!Expect(Wait(() => InApp("longDone"), 5) is not null, "the strip is up at once")) return;
        Expect(Items().Count == before.Count, "and the short picture is held back");
        if (!itself)
        {
            Pause(1);
            Scroll(10);
            Pause(1);
            Keyboard.Type(RETURN);
        }
        // Scrolling itself, it ends at the bottom with the pointer left on the page.
        var item = Wait(() => Items().FirstOrDefault(i => !before.Contains(i.Id)), itself ? 40 : 15);
        var full = page.Height + page.Most;
        Expect(item?.Height is int height && (itself ? Math.Abs(height - full) <= 12 : height > page.Height + 500 && height <= full + 12),
            itself ? $"it scrolls to the end by itself ({item?.Height} of {full} high)" : $"Enter keeps the long picture ({item?.Height} high)");
        Pause(1);
        Expect(Items().Count == before.Count + 1, "and only the long one is kept");
    }

    /// <summary>S in the picker needs no click after it.</summary>
    void SFollowsWhatIsLit()
    {
        using var page = OpenPage();
        var before = Ids();
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
        if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "the selection opens on a page")) return;
        Pause(0.6);
        Mouse.MoveTo(page.Middle);
        Pause(0.8);
        Shot("before-s");
        Keyboard.Type(KEY_S);
        Expect(Wait(() => InApp("longDone"), 5) is not null, "S starts following it at once");
        Shot("after-s");
        Keyboard.Type(ESCAPE);
        Pause(1);
        Expect(Items().Count == before.Count, "and Escape leaves nothing behind");
    }

    sealed record Scrollable(Card Card, Page Form, Point Middle, int Height, int Most) : IDisposable
    {
        public void Dispose() => Card.Run(Form.Close);
    }

    /// <summary>The page to scroll, in front, with the pointer not yet on it.</summary>
    Scrollable OpenPage()
    {
        card.Front();
        var page = card.Run(() =>
        {
            var page = new Page();
            page.Show();
            page.Activate();
            return page;
        });
        Pause(0.8);
        return card.Run(() => new Scrollable(card, page, page.PointToScreen(new Point(230, 250)), Native.VisibleBounds(page.Handle).Height, page.Most));
    }

    static void Scroll(int notches)
    {
        for (var i = 0; i < notches; i++)
        {
            Mouse.Scroll(-1);
            Pause(0.25);
        }
    }

    /// <summary>Starts the app again with a setting changed, which it reads only as it starts.</summary>
    void Restart(string setting, bool on)
    {
        app.Kill();
        app.WaitForExit();
        var settings = Settings() ?? [];
        settings[setting] = on;
        File.WriteAllText(Path.Combine(data, "settings.json"), settings.ToJsonString());
        app = Process.Start(app.StartInfo)!;
        // The shelf comes up with what was kept, once the shortcuts are there.
        Wait(() => AppWindow("Snapario") is not null, 15);
        Pause(2);
    }

    // On the hosted ARM image a delayed WSL install prompt can steal a drag or accept
    // a test keystroke as consent. Keep the keyboard idle until first logon settles.
    void WaitForFirstLogon()
    {
        Say("Waiting for the ARM runner's first-logon prompt before using the keyboard.");
        var title = Path.Combine(Environment.SystemDirectory, "wsl.exe");
        bool IsWsl(IntPtr window) => Native.Title(window).EndsWith(title, StringComparison.OrdinalIgnoreCase);
        // The prompt appeared nearly three minutes into the job, irrespective of how long the build took.
        using var worker = Process.GetProcessesByName("Runner.Worker").FirstOrDefault();
        var deadline = (worker?.StartTime.ToUniversalTime() ?? DateTime.UtcNow).AddSeconds(200);
        var window = Wait(() =>
        {
            var front = Native.GetForegroundWindow();
            return IsWsl(front) ? front : IntPtr.Zero;
        }, (deadline - DateTime.UtcNow).TotalSeconds);
        if (window == IntPtr.Zero) return;
        const string prompt = "Press any key to install Windows Subsystem for Linux.";
        try
        {
            if (Wait(() => IsWsl(window) && automation.FromHandle(window).FindAllDescendants()
                .Any(e => e.Patterns.Text.PatternOrDefault?.DocumentRange.GetText(2048).Contains(prompt) == true), 5))
            {
                Say("Closing the WSL installation prompt.");
                automation.FromHandle(window).AsWindow().Close();
            }
        }
        catch (System.Runtime.InteropServices.COMException) { Say("Windows could not read or close the prompt."); }
        // If UI Automation cannot read the console, let its 60-second countdown cancel it.
        if (!Wait(() => !IsWsl(window), 70)) throw new InvalidOperationException("The WSL prompt still covers the desktop.");
    }

    int Finish()
    {
        var trail = Path.Combine(data, "check.log");
        if (File.Exists(trail)) Say("What Snapario noted:\n" + File.ReadAllText(trail));
        var crash = Path.Combine(data, "crash.log");
        Expect(!File.Exists(crash) && !app.HasExited, "Snapario is still running and wrote no crash.log");
        if (File.Exists(crash)) Say(File.ReadAllText(crash));
        if (!app.HasExited) app.Kill();
        card.Run(card.Close);

        Say(failed.Count == 0 ? $"All {lines.Count} checks passed." : $"{failed.Count} of {lines.Count} checks failed.");
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
            File.AppendAllLines(summary, ["### Click-through check", "", .. lines.Select(l => "- " + l), ""]);
        return failed.Count;
    }

    // MARK: Scenarios

    void Welcome()
    {
        var setup = Wait(() => AppWindow("Set Up Snapario"), 30);
        if (!Expect(setup is not null, "a new PC gets the welcome window")) return;
        setup!.SetForeground();
        var done = Wait(() => setup.FindFirstDescendant(Find.ByAutomationId("setupDone")));
        Picture("welcome", setup);
        Click(done);
        Expect(Wait(() => AppWindow("Set Up Snapario") is null), "Done closes it");
        Expect(Wait(() => Settings()?["setup"]?.ToString() == "done"), "and the setup is kept as done");
    }

    void SelectionOpensAndEscapeCloses()
    {
        var before = Items().Count;
        card.Front();
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
        var overlay = Wait(Overlay, 5);
        if (!Expect(overlay != IntPtr.Zero, "Ctrl+Shift+3 opens the selection")) return;
        Expect(Native.Bounds(overlay) == Screen.PrimaryScreen!.Bounds, $"it covers the whole screen, taskbar too ({Native.Bounds(overlay)})");
        Expect(Wait(() => Native.GetForegroundWindow() == overlay, 1), "it has the keyboard at once");
        Shot("selecting");
        Keyboard.Type(ESCAPE);
        Expect(Wait(() => Overlay() == IntPtr.Zero, 3), "Escape right after the shortcut closes it");
        Pause(0.5);
        Expect(Items().Count == before, "and nothing lands");
    }

    void SlowClipboardDoesNotBlockCapture()
    {
        card.Front();
        IntPtr picker;
        try
        {
            if (!Expect(card.DelayPicture(), "Windows requests the delayed clipboard picture")) return;
            Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
            picker = Wait(Overlay, 3);
            if (!Expect(picker != IntPtr.Zero, "the picker opens while the other app is still busy")) return;
        }
        finally { card.Resume(); }
        // The overlay can become visible before Windows gives it the keyboard.
        if (!Expect(Wait(() => Native.GetForegroundWindow() == picker),
            "the picker has the keyboard after the delayed copy")) return;
        Keyboard.Type(ESCAPE);
        Expect(Wait(() => Overlay() == IntPtr.Zero), "the picker closes after the slow copy");
    }

    void SecondLaunchShowsExistingShelf()
    {
        if (AppWindow("Snapario") is not null)
        {
            Keyboard.TypeSimultaneously(CONTROL, ALT, SHIFT, KEY_S);
            if (!Expect(Wait(() => AppWindow("Snapario") is null), "the shelf hides before relaunch")) return;
        }
        using var again = Process.Start(app.StartInfo)!;
        Expect(again.WaitForExit(Deadline(15)) && again.ExitCode == 0, "the second launch hands over to the first");
        Expect(Wait(() => AppWindow("Snapario") is not null), "the original process brings the shelf back");
    }

    // A cold start with real photos exercises multiple rows, thumbnail decoding and Ctrl-click.
    void RestoreAndDragSeveral()
    {
        app.Kill();
        app.WaitForExit();
        // Keep the test recording as evidence. Otherwise Snapario recovers it as an
        // orphaned capture when we replace the list below.
        foreach (var video in Items().Where(i => i.Kind == "video"))
            File.Move(video.Url, Path.Combine(look, "check-card.mp4"), overwrite: true);
        var saved = new JsonArray();
        void Set(string name, int minutes, params string[] photos)
        {
            var group = Guid.NewGuid();
            var at = DateTimeOffset.Now.AddMinutes(-minutes);
            foreach (var photo in photos)
            {
                var path = Path.Combine(AppContext.BaseDirectory, "photos", photo + ".jpg");
                using var image = Image.FromFile(path);
                saved.Add(new JsonObject
                {
                    ["id"] = Guid.NewGuid(), ["setID"] = group, ["url"] = path, ["ownsFile"] = false,
                    ["kind"] = "image", ["source"] = "snapario", ["createdAt"] = at,
                    ["title"] = name, ["sourceApp"] = name, ["pixelWidth"] = image.Width, ["pixelHeight"] = image.Height,
                });
                at = at.AddSeconds(1);
            }
        }
        Set("Lisbon at sunset", 14, "viewpoint");
        Set("City guide", 7, "tram", "sardines", "tarts");
        Set("Places to stay", 1, "loft", "flat", "room");
        File.WriteAllText(Path.Combine(data, "items.json"), saved.ToJsonString());
        Mouse.MoveTo(card.At(40, 100));
        app = Process.Start(app.StartInfo)!;
        var shelf = Wait(() => AppWindow("Snapario"), 15);
        if (!Expect(shelf is not null && AppWindow("Set Up Snapario") is null, "saved sets reopen without setup")) return;
        var restored = Wait(() => shelf!.FindAllDescendants(Find.ByAutomationId("item")) is { Length: 7 } items ? items : null, 10);
        if (!Expect(restored is not null, "all seven saved pictures are back")) return;
        Expect(Wait(() => restored!.All(p => p.Properties.ItemStatus.ValueOrDefault == "Preview" && p.BoundingRectangle.Height > 0), 8),
            "each saved photo has a decoded preview");
        Pause(0.5);
        Picture("shelf-photos", shelf!);
        var first = restored!.Where(p => p.Name == "Places to stay").OrderBy(p => p.BoundingRectangle.Left).Take(2).ToList();
        if (!Expect(first.Count == 2, "the most recent set has selectable photos")) return;
        Say($"Dragging from {first[0].BoundingRectangle} and {first[1].BoundingRectangle}");
        card.Front();
        Keyboard.Press(CONTROL);
        try { foreach (var photo in first) Click(photo); }
        finally { Keyboard.Release(CONTROL); }
        Picture("shelf-selected", shelf!);
        lock (card.Dropped) card.Dropped.Clear();
        Drag(Middle(first[0]), card.At(430, 225), hold: true);
        Expect(Wait(() => { lock (card.Dropped) return card.Dropped.Count == 2 && card.Dropped.All(File.Exists); }),
            "Ctrl-click and drag delivers just the two selected photos");
    }

    void ClickTakesWhatIsUnderIt(bool mark)
    {
        var before = Ids();
        if (!OpenSelection()) return;
        if (mark)
        {
            if (!ClickBar("Mark")) return;
            Shot("mark-next");
        }
        var badge = card.BadgeOnScreen;
        var middle = new Point(badge.X + badge.Width / 2, badge.Y + badge.Height / 2);
        Mouse.MoveTo(middle with { Y = middle.Y - 20 });
        Mouse.MoveTo(middle);
        // A real capture excludes the picker, so screen sampling cannot see its highlight.
        // Give the emulated CPU time to find the badge. Check the actual saved pixels below.
        Thread.Sleep(Emulated ? Deadline(4) : TimeSpan.FromSeconds(0.4));
        Mouse.Click();
        if (mark)
        {
            Pause(0.3);
            Drag(new Point(middle.X - 50, middle.Y - 12), new Point(middle.X - 15, middle.Y + 12));
            Keyboard.Type(RETURN);
        }
        var item = WaitForNew(before);
        if (!Expect(item is not null, "a click takes what is under it")) return;
        if (mark) Expect(item is { Window: null, Marks: 1 }, "Enter keeps one mark on the selected area");
        Expect(File.Exists(item!.Url), "its file is there");
        var slack = 3 * card.PixelsPerPoint;
        Expect(Math.Abs((item.Width ?? 0) - badge.Width) <= slack && Math.Abs((item.Height ?? 0) - badge.Height) <= slack,
            $"the click took the badge: {item.Width}×{item.Height} for a {badge.Width}×{badge.Height} badge");
        using (var picture = new Bitmap(item.Url))
        {
            var center = picture.GetPixel(picture.Width / 2, picture.Height / 2);
            Expect(center.ToArgb() == Color.Indigo.ToArgb(), $"the saved pixels show the indigo badge ({center})");
        }
        Expect(Wait(card.ClipboardHasPicture, 3), "the capture is on the clipboard");
        Expect(Wait(card.CanPastePng, 3), "another program can open the captured file from the clipboard");
        Pause(1.5);
        Expect(Items().Count == before.Count + 1, "only once: the clipboard watch knows Snapario's own copy");
    }

    /// <summary>
    /// A button of the bar in the picker, by its name. Snapario draws it, so UI Automation sees nothing
    /// inside it: under this check the app writes down where each button is.
    /// </summary>
    Point? OnBar(string title)
    {
        var last = Noted().LastOrDefault(l => l.Contains("[bar] "));
        var button = last?[(last.IndexOf("[bar] ") + 6)..].Trim().Split('|').Select(b => b.Split(',')).FirstOrDefault(b => b[0] == title);
        return button is null ? null : new Point(int.Parse(button[1]), int.Parse(button[2]));
    }

    /// <summary>What the app wrote down so far. None while the file cannot be read.</summary>
    string[] Noted()
    {
        try
        {
            using var stream = File.Open(Path.Combine(data, "check.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd().Split('\n');
        }
        catch (IOException) { return []; }
    }

    bool ClickBar(string title)
    {
        Point? at = null;
        if (!Expect(Wait(() => (at = OnBar(title)) is not null, 3), $"the bar has {title}")) return false;
        Mouse.MoveTo(at!.Value);
        Pause(0.2);
        Mouse.Click();
        Pause(0.4);
        return true;
    }

    /// <summary>The marks of a picture as they were saved.</summary>
    JsonObject[] MarksOf(Guid item) => Saved(item, "markers");

    JsonObject[] Saved(Guid item, string what) =>
        ((ReadJson("items.json") as JsonArray)?.OfType<JsonObject>().FirstOrDefault(i => i["id"]?.ToString() == item.ToString())?[what] as JsonArray)?
            .OfType<JsonObject>().ToArray() ?? [];

    /// <summary>Ctrl+Shift+6, a pick, then each tool of the bar once, a colour, the numbers, a note and a mark moved.</summary>
    void EveryToolMarks()
    {
        var before = Ids();
        card.Front();
        Pause(0.3);
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_6);
        if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "Ctrl+Shift+6 opens the picker")) return;
        Pause(0.6);
        Keyboard.Press(CONTROL);
        Drag(card.At(20, 10), card.At(500, 290));
        Keyboard.Release(CONTROL);
        if (!Expect(Wait(() => OnBar("Pencil") is not null, 5), "the picked area stays, to be marked")) return;
        Pause(0.8);
        Shot("mark-ready");
        Expect(Items().Count == before.Count, "the first click only takes the picture");

        if (!ClickBar("Arrow")) return;
        Mouse.MoveTo(card.At(260, 60));
        Pause(0.8);
        Shot("mark-preview");
        Mouse.Click();
        Pause(0.5);
        Keyboard.Type("Too bright");
        Pause(0.3);
        Keyboard.TypeSimultaneously(CONTROL, KEY_Z);
        Pause(0.3);
        Keyboard.Type("Too dark 🎉");
        Pause(0.5);
        Shot("mark-note");
        if (!ClickBar("Box")) return;
        Drag(card.At(60, 150), card.At(150, 200));
        Pause(0.4);
        Drag(card.At(150, 200), card.At(180, 220));
        if (!ClickBar("Highlight")) return;
        Drag(card.At(220, 150), card.At(320, 175));
        if (!ClickBar("Pencil")) return;
        Drag(card.At(380, 150), card.At(460, 200));
        if (!ClickBar("Color")) return;
        Shot("mark-colors");
        if (!ClickBar("Color Blue")) return;
        Drag(card.At(380, 220), card.At(460, 225));
        if (!ClickBar("Numbers")) return;
        Pause(0.6);
        Shot("mark-all");
        if (!ClickBar("Undo")) return;
        Pause(0.4);
        Shot("mark-undone");
        Keyboard.TypeSimultaneously(CONTROL, RETURN);
        var item = WaitForNew(before);
        if (!Expect(item is not null, "Ctrl+Enter keeps the marked picture")) return;
        var marks = MarksOf(item!.Id);
        Say("Marks: " + string.Join(" ", marks.Select(m => m.ToJsonString())));
        Expect(marks.Length == 4, $"every tool left its mark, and Undo took back the last: {marks.Length}");
        Expect(marks.Length > 0 && marks[0]["note"]?.ToString() == "Too dark 🎉", "the note stayed with its arrow, and Ctrl+Z took back what was typed first");
        Expect(Wait(card.ClipboardHasPicture, 3), "the marked picture is on the clipboard");
    }

    /// <summary>The armchair goes from a photo, painted over by the network and not by the fallback, and the rest stays.</summary>
    void AThingVanishesFromAPhoto()
    {
        const int left = 20, top = 200;
        var chair = new Rectangle(400, 292, 90, 72);
        using var photo = new Bitmap(Path.Combine(AppContext.BaseDirectory, "photos", "loft.jpg"));
        card.Front();
        var window = card.Run(() =>
        {
            var form = new Form
            {
                Text = "Snapario check photo", StartPosition = FormStartPosition.Manual, Location = new Point(60, 60),
                ClientSize = photo.Size, FormBorderStyle = FormBorderStyle.FixedSingle, MaximizeBox = false, BackColor = Color.White,
            };
            form.Paint += (_, e) => e.Graphics.DrawImage(photo, new Rectangle(Point.Empty, photo.Size));
            form.Show();
            form.Activate();
            return form;
        });
        try
        {
            Pause(0.8);
            Point On(int x, int y) => card.Run(() => window.PointToScreen(new Point(x, y)));
            var before = Ids();
            var painted = Noted().Count(l => l.Contains("[erase]"));
            Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_6);
            if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "Ctrl+Shift+6 opens the picker over a photo")) return;
            Pause(0.6);
            Keyboard.Press(CONTROL);
            Drag(On(left, top), On(740, 490));
            Keyboard.Release(CONTROL);
            if (!Expect(Wait(() => OnBar("Copy") is not null && OnBar("Vanish") is not null, 5), "the bar offers Vanish")) return;
            Pause(0.8);
            if (!ClickBar("Vanish")) return;
            Drag(On(chair.Left, chair.Top), On(chair.Right, chair.Bottom), during: () => Shot("vanish-aim"));
            var said = Wait(() => Noted().Where(l => l.Contains("[erase]")).Skip(painted).FirstOrDefault(), 20);
            Expect(said?.Contains("The network painted") == true, $"the network paints what was behind it ({said ?? "it never ran"})");
            Pause(1.5);
            Shot("vanish-gone");
            Keyboard.TypeSimultaneously(CONTROL, RETURN);
            var item = WaitForNew(before);
            if (!Expect(item is not null, "the photo is kept without it")) return;
            var hidden = Saved(item!.Id, "hidden");
            Say("Hidden: " + string.Join(" ", hidden.Select(m => m.ToJsonString())));
            Expect(hidden.Length == 1 && hidden[0]["erased"]?.GetValue<bool>() == true, "one part of it is erased");
            Expect(Wait(card.ClipboardHasPicture, 20), "and it is on the clipboard");
            Pause(1);
            var times = Noted().Count(l => l.Contains("[erase]")) - painted;
            Expect(times == 1, $"what was painted once is used again, and not painted anew ({times})");
        }
        finally { card.Run(window.Close); }
    }

    /// <summary>
    /// V while picking: a notification over the window goes and the window itself shows there, and a
    /// thing in the window is erased, comes back with Ctrl+Z, and goes along with the picture.
    /// </summary>
    void ThingsVanishBeforeThePicture()
    {
        var badge = card.BadgeOnScreen;
        var middle = new Point(badge.X + badge.Width / 2, badge.Y + badge.Height / 2);
        Point from = card.At(10, 10), to = card.At(510, 290);
        // How many of the things that vanished were really behind something, and how many are erased.
        string? Last() => Noted().LastOrDefault(l => l.Contains("[vanish] "))?.Split("[vanish] ")[1].Trim();
        void Take()
        {
            Keyboard.Press(CONTROL);
            Drag(from, to);
            Keyboard.Release(CONTROL);
        }

        var before = Ids();
        var over = card.Run(() =>
        {
            var form = new Form
            {
                Text = "Snapario check notification", StartPosition = FormStartPosition.Manual, FormBorderStyle = FormBorderStyle.None,
                TopMost = true, ShowInTaskbar = false, BackColor = Color.FromArgb(45, 45, 48), Bounds = Rectangle.Inflate(badge, 30, 16),
            };
            form.Controls.Add(new Panel { BackColor = Color.Orange, Bounds = new Rectangle(16, 16, 40, 40) });
            form.Show();
            return form;
        });
        try
        {
            Pause(0.5);
            if (!OpenSelection()) return;
            Mouse.MoveTo(middle);
            Pause(1);
            Keyboard.Type(KEY_V);
            Expect(Wait(() => Last() == "1 behind, 0 erased", 6), $"the notification gives way to the window behind it ({Last() ?? "nothing vanished"})");
            Shot("vanish-notification");
            Take();
            var clear = WaitForNew(before);
            if (!Expect(clear is not null, "the window is taken without it")) return;
            using var picture = new Bitmap(clear!.Url);
            var there = picture.GetPixel(middle.X - from.X, middle.Y - from.Y);
            Expect(Math.Abs(there.R - Color.Indigo.R) + Math.Abs(there.G - Color.Indigo.G) + Math.Abs(there.B - Color.Indigo.B) < 12, $"what was behind it is in the picture ({there})");
            Expect(Saved(clear.Id, "hidden").Length == 0, "and nothing is painted over");
        }
        finally { card.Run(over.Close); }

        before = Ids();
        if (!OpenSelection()) return;
        Mouse.MoveTo(middle with { Y = middle.Y - 20 });
        Mouse.MoveTo(middle);
        Pause(1);
        Keyboard.Type(KEY_V);
        Expect(Wait(() => Last() == "0 behind, 1 erased", 6), $"the badge in the window is erased ({Last()})");
        Shot("vanish-first");
        Keyboard.TypeSimultaneously(CONTROL, KEY_Z);
        Expect(Wait(() => Last() == "0 behind, 0 erased", 6), $"Ctrl+Z brings it back ({Last()})");
        Pause(0.5);
        Keyboard.Type(KEY_V);
        Expect(Wait(() => Last() == "0 behind, 1 erased", 6), "and V takes it again");
        Take();
        var item = WaitForNew(before);
        if (!Expect(item is not null, "the window is taken without the badge")) return;
        var hidden = Saved(item!.Id, "hidden");
        Say("Hidden: " + string.Join(" ", hidden.Select(m => m.ToJsonString())));
        if (!Expect(hidden.Length == 1 && hidden[0]["erased"]?.GetValue<bool>() == true, "the picture knows what was erased, so it can come back")) return;
        double Of(string side) => hidden[0][side]!.GetValue<double>();
        var x = (Of("x") + Of("width") / 2) * (to.X - from.X) + from.X;
        var y = (Of("y") + Of("height") / 2) * (to.Y - from.Y) + from.Y;
        Expect(Math.Abs(x - middle.X) < 6 && Math.Abs(y - middle.Y) < 6, $"and it is the badge ({x:0}, {y:0} for {middle.X}, {middle.Y})");
    }

    void CtrlDragTakesTheArea()
    {
        var before = Ids();
        if (!OpenSelection()) return;
        var origin = card.At(20, 130);
        var from = new Point(origin.X | 1, origin.Y | 1);
        var to = new Point(from.X + 241, from.Y + 111);
        Keyboard.Press(CONTROL);
        Drag(from, to);
        Keyboard.Release(CONTROL);
        var item = WaitForNew(before);
        if (!Expect(item is not null, "a Ctrl-drag takes an area")) return;
        Expect(item!.Width == 241 && item.Height == 111,
            $"exactly the area dragged: {item.Width}×{item.Height} for 241×111");
    }

    void SpaceTakesTheWindow()
    {
        var before = Ids();
        if (!OpenSelection()) return;
        Keyboard.Press(SPACE);
        Pause(0.3);
        Mouse.MoveTo(card.At(400, 250));
        Pause(0.3);
        Mouse.Click();
        Keyboard.Release(SPACE);
        var item = WaitForNew(before);
        if (!Expect(item is not null, "holding Space and clicking takes a window")) return;
        var outer = card.Outer;
        Expect(item!.Window is not null && Math.Abs((item.Width ?? 0) - outer.Width) <= 4 && Math.Abs((item.Height ?? 0) - outer.Height) <= 4,
            $"the whole window: {item.Width}×{item.Height} for a {outer.Width}×{outer.Height} window");
    }

    /// <summary>Ctrl and Shift also mean something in the picker, but not while still down from the shortcut.</summary>
    void ClickBeforeTheShortcutIsLetGo()
    {
        var before = Ids();
        card.Front();
        Mouse.MoveTo(card.At(400, 250));
        Pause(0.3);
        Keyboard.Press(CONTROL);
        Keyboard.Press(SHIFT);
        try
        {
            Keyboard.Type(KEY_3);
            if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "the selection opens with the keys still down")) return;
            Pause(0.6);
            Mouse.Click();
        }
        finally
        {
            Keyboard.Release(SHIFT);
            Keyboard.Release(CONTROL);
        }
        if (!Expect(WaitForNew(before) is not null, "and a click takes the picture at once")) Keyboard.Type(ESCAPE);
    }

    void RightClickOnlyCancels()
    {
        var before = Ids();
        if (!OpenSelection()) return;
        var clicks = card.RightClicks;
        Mouse.MoveTo(card.At(400, 250));
        Mouse.Down(MouseButton.Right);
        Pause(0.12);
        Mouse.Up(MouseButton.Right);
        Expect(Wait(() => Overlay() == IntPtr.Zero, 3), "a right-click cancels");
        Pause(0.5);
        Expect(card.RightClicks == clicks && Ids().Count == before.Count, "and the window below hears nothing of it");
    }

    void BusyWindowStillCaptures()
    {
        var before = Ids();
        var outer = card.Outer;
        var target = card.At(400, 250);
        card.Front();
        Mouse.MoveTo(target);
        Pause(0.3);
        card.WhileBusy(() =>
        {
            Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
            var picker = Wait(Overlay, 3);
            if (!Expect(picker != IntPtr.Zero, "a busy window does not block the picker")) return;
            if (!Expect(Wait(() => Native.GetForegroundWindow() == picker, 3),
                "the picker takes the keyboard while the window is busy")) return;
            Keyboard.Press(SPACE);
            try
            {
                Pause(0.3);
                Mouse.Click();
            }
            finally { Keyboard.Release(SPACE); }
            var item = Wait(() => Items().FirstOrDefault(i => i.Kind == "image" && !before.Contains(i.Id)), 3);
            Expect(item?.Window is not null && item.Width == outer.Width && item.Height == outer.Height,
                $"Space-click takes the visible window before its app answers ({item?.Width}×{item?.Height} for {outer.Width}×{outer.Height})");
        });
    }

    void CaptureWithoutClipboard()
    {
        var before = Ids();
        if (!OpenSelection()) return;
        var from = card.At(45, 70);
        card.WithClipboardOpen(() =>
        {
            Keyboard.Press(CONTROL);
            try { Drag(from, new Point(from.X + 195, from.Y + 103)); }
            finally { Keyboard.Release(CONTROL); }
            var item = WaitForNew(before);
            Expect(item is { Width: 195, Height: 103 } && File.Exists(item.Url),
                "the screenshot is saved while another program holds the clipboard open");
        });
    }

    void ShelfShowsThePictures()
    {
        Expect(Items().All(i => !i.Used), "no capture counts as used before it is pasted or dragged");
        var shelf = Shelf();
        if (!Expect(shelf is not null, "the shelf is up")) return;
        int count = 0;
        var pictures = Wait(() => (count = shelf!.FindAllDescendants(Find.ByAutomationId("item")).Length) >= 3, 3);
        Picture("shelf", shelf!);
        Expect(pictures, $"it shows each picture ({count} of 3)");
        var work = Screen.PrimaryScreen!.WorkingArea;
        var frame = ShelfFrame();
        Expect(work.Contains(frame), $"it is wholly on screen, clear of the taskbar ({frame} in {work})");
    }

    void MenuClosesOnAClickElsewhere()
    {
        var picture = TallestPicture();
        if (!Expect(picture is not null, "the shelf has a picture to right-click")) return;
        // At a person's pace: a click without time between press and release is no one's.
        Mouse.MoveTo(OnPicture(picture!));
        Pause(0.2);
        Mouse.Down(MouseButton.Right);
        Pause(0.12);
        Mouse.Up(MouseButton.Right);
        var menu = Wait(Menu, 3);
        if (!Expect(menu is not null, "a right-click opens a menu")) return;
        Shot("item-menu");
        var entries = menu!.FindAllDescendants(Find.ByControlType(ControlType.MenuItem)).Select(m => m.Name).ToList();
        Say($"The menu says: {string.Join(", ", entries)}");
        // The set's menu copies all of its items; one picture's offers to edit it.
        Expect(entries.Contains("Edit"), "the one for that picture, not its set");
        var r = menu!.BoundingRectangle;
        var away = new[] { card.At(30, 280), card.At(30, 20), card.At(490, 280) }.FirstOrDefault(p => !r.Contains(p));
        Mouse.Click(away);
        Expect(Wait(() => Menu() is null, 3), "a click elsewhere closes it");
    }

    void PictureDragsOut()
    {
        var picture = TallestPicture();
        if (!Expect(picture is not null, "the shelf has a picture to drag")) return;
        lock (card.Dropped) card.Dropped.Clear();
        Drag(Middle(picture!), card.At(440, 240), hold: true, during: () => Shot("drag-out-over"));
        var dropped = Wait(() => { lock (card.Dropped) return card.Dropped.FirstOrDefault(); }, 5);
        if (!Expect(dropped is not null, "a picture drags out of the shelf into another window")) return;
        Expect(File.Exists(dropped) && Path.GetExtension(dropped).Equals(".png", StringComparison.OrdinalIgnoreCase),
            $"as a picture file ({Path.GetFileName(dropped)})");
        Expect(Wait(() => Items().Any(i => i.Used), 3), "and it counts as used");
    }

    void EditorMarksAndKeeps()
    {
        // The shelf hides six seconds after a drop. In the VM that can be mid-aim.
        if (Emulated) Wait(() => ShelfHandle() == IntPtr.Zero, 1.5);
        var picture = TallestPicture();
        if (!Expect(picture is not null, "the shelf has a picture to open")) return;
        var known = AppWindows().Select(w => w.Properties.NativeWindowHandle.ValueOrDefault).ToHashSet();
        Mouse.MoveTo(Middle(picture!));
        Pause(0.3);
        Shot("shelf-hover");
        Mouse.DoubleClick();
        var editor = Wait(() => AppWindows().FirstOrDefault(w => !known.Contains(w.Properties.NativeWindowHandle.ValueOrDefault)), 5);
        if (!Expect(editor is not null, "a double-click opens the editor")) return;
        var handle = editor!.Properties.NativeWindowHandle.ValueOrDefault;
        // The window can appear before its drawing surface is ready, or stay blank if it failed.
        if (!Expect(Wait(() => ShowsBadge(editor.BoundingRectangle)), "the editor draws the captured indigo badge")) return;
        Picture("editor", editor);
        Expect(ShelfIsClearOf(editor), "the shelf leaves the editor unobstructed");
        var r = editor.BoundingRectangle;
        var middle = new Point(r.X + r.Width / 2, r.Y + r.Height / 2 - 40);
        var from = new Point(middle.X - 160, middle.Y + 30);
        Mouse.MoveTo(from);
        if (!Expect(Wait(() => Native.GetForegroundWindow() == handle && Native.OwnsPoint(app.Id, from)),
            "the editor has focus at the start of the drag"))
        {
            Say($"In front: {Native.Title(Native.GetForegroundWindow())}. Under the pointer: {Native.Title(Native.WindowFromPoint(from))}.");
            return;
        }
        Drag(from, new Point(middle.X - 40, middle.Y + 90), during: () => Shot("editor-drawing"));
        Expect(Wait(() => Items().Any(i => i.Marks > 0), 3), "a drag on the picture boxes what it went round, and the box is kept");
        Shot("editor-dragged");
        var marks = Items().Sum(i => i.Marks);
        var marked = Items().First(i => i.Marks > 0).Id;
        string? Box() => MarksOf(marked).FirstOrDefault()?.ToJsonString();
        var drawn = Box();
        // By its left edge, which is where the drag began: the box had nothing to catch on there.
        Drag(new Point(from.X, middle.Y + 60), new Point(from.X - 40, middle.Y + 60));
        Expect(Wait(() => Box() != drawn, 3) && Items().Sum(i => i.Marks) == marks, "a drag on its edge moves the box, and leaves no second one");
        Shot("editor-moved");
        // Beside the picture, which closes the new mark's note, as a person would.
        Mouse.MoveTo(new Point(r.X + 40, middle.Y));
        Pause(0.2);
        Mouse.Click();
        Pause(0.3);
        Mouse.MoveTo(new Point(middle.X + 120, middle.Y - 60));
        Pause(0.3);
        Mouse.Click();
        Expect(Wait(() => Items().Sum(i => i.Marks) > marks, 3), "a click on it marks what is under it");
        Shot("editor-clicked");
        // The close button in the title bar's top right, as a person closes it.
        Mouse.MoveTo(new Point(r.Right - 22, r.Top + 16));
        Pause(0.2);
        Mouse.Click();
        Expect(Wait(() => AppWindows().All(w => w.Properties.NativeWindowHandle.ValueOrDefault != handle), 3), "its close button closes it");
    }

    /// <summary>Space over a picture on the shelf opens it large, and Escape puts it away.</summary>
    void SpaceLooksCloser()
    {
        var picture = TallestPicture();
        if (!Expect(picture is not null, "the shelf has a picture to look at")) return;
        var known = AppWindows().Select(w => w.Properties.NativeWindowHandle.ValueOrDefault).ToHashSet();
        Glide(Middle(picture!));
        Pause(0.4);
        Keyboard.Type(SPACE);
        var large = Wait(() => AppWindows().FirstOrDefault(w => !known.Contains(w.Properties.NativeWindowHandle.ValueOrDefault)), 5);
        if (!Expect(large is not null, "Space over a picture opens it large")) return;
        var handle = large!.Properties.NativeWindowHandle.ValueOrDefault;
        Expect(Wait(() => ShowsBadge(large.BoundingRectangle)), "it shows the captured indigo badge");
        Picture("look-closer", large);
        Keyboard.Type(ESCAPE);
        Expect(Wait(() => AppWindows().All(w => w.Properties.NativeWindowHandle.ValueOrDefault != handle), 3), "Escape puts it away");
    }

    /// <summary>Two pictures picked on the shelf, compared, and copied as the one picture that was on screen.</summary>
    void TwoPicturesCompared()
    {
        var shelf = SettledShelf();
        AutomationElement[] Pictures() => shelf!.FindAllDescendants(Find.ByAutomationId("item"))
            .Where(p => !p.IsOffscreen && shelf.BoundingRectangle.Contains(Middle(p))).Take(2).ToArray();
        if (!Expect(shelf is not null && Wait(() => Pictures().Length == 2, 3), "the shelf has two pictures to compare")) return;
        Keyboard.Press(CONTROL);
        try { foreach (var picture in Pictures()) Click(picture); }
        finally { Keyboard.Release(CONTROL); }
        Mouse.MoveTo(Middle(Pictures()[0]));
        Pause(0.2);
        Mouse.Down(MouseButton.Right);
        Pause(0.12);
        Mouse.Up(MouseButton.Right);
        var compare = Wait(() => Menu()?.FindFirstDescendant(Find.ByName("Compare…")), 3);
        if (!Expect(compare is not null, "a right-click on two picked pictures offers to compare them")) return;
        Click(compare);
        var copy = Wait(() => InApp("boardCopy") is { IsEnabled: true } ready ? ready : null, 10);
        if (!Expect(copy is not null, "they open together, ready to copy")) return;
        Pause(0.8);
        Shot("compare");
        // What was copied before must not pass for this.
        card.ClearClipboard();
        var before = Ids();
        Click(copy);
        var item = WaitForNew(before);
        if (!Expect(item is { Kind: "image", Source: "snapario" } && File.Exists(item.Url), "Copy & Close keeps one picture on the shelf")) return;
        Expect(Wait(card.CanPastePng, 5), "and it is on the clipboard");
        Expect(Wait(() => InApp("boardCopy") is null, 3), "and the window closes");
        Expect(Ids().Count == before.Count + 1, "and nothing else joins the shelf");
    }

    static bool ShowsBadge(Rectangle editor)
    {
        if (editor.Height < 4 || editor.Width < 1) return false;
        using var strip = new Bitmap(1, editor.Height / 2);
        using (var graphics = Graphics.FromImage(strip))
            graphics.CopyFromScreen(editor.Left + editor.Width / 2, editor.Top + editor.Height / 4, 0, 0, strip.Size);
        for (int y = 0; y < strip.Height; y++)
            if (strip.GetPixel(0, y).ToArgb() == Color.Indigo.ToArgb()) return true;
        return false;
    }

    void RecordingLands()
    {
        var before = Ids();
        card.Front();
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_4);
        if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, "Ctrl+Shift+4 opens the recording picker")) return;
        Pause(0.5);
        Drag(card.At(30, 20), card.At(490, 280));
        var start = Wait(() => InApp("recordStart"), 5);
        if (!Expect(start is not null, "a drag gets a Start button")) return;
        // The bar finds its place once its size is known.
        Pause(0.5);
        start = InApp("recordStart");
        Shot("record-ready");
        Say($"Start is at {start?.BoundingRectangle}; in front: {Native.Title(Native.GetForegroundWindow())}");
        Click(start);
        Expect(Wait(() => app.Id is var id && Native.Windows(id, "SnaparioLayer").Count > 0, 3), "the recorded area is outlined");
        // Recorder allows five seconds for the first frame and fifteen for the encoder.
        var stop = Wait(() => InApp("recordStop"), 20);
        if (!Expect(stop is not null, "a Stop button shows while recording"))
        {
            Say("Snapario's windows say: " + string.Join(" | ", AppWindows().SelectMany(w => w.FindAllDescendants(Find.ByControlType(ControlType.Text)))
                .Select(t => t.Name).Where(n => !string.IsNullOrWhiteSpace(n))));
            return;
        }
        Expect(Native.GetForegroundWindow() == card.Run(() => card.Handle), "the recorded app keeps the keyboard");
        // Change the card during the actual recording, even when the encoder starts slowly.
        for (var step = 1; step <= 6; step++)
        {
            card.Turn(step);
            Pause(0.4);
            if (step == 3) Shot("recording");
        }
        Click(stop);
        // The encoder has up to 20 seconds to finish, then Windows reads the file's dimensions.
        var video = Wait(() => Items().FirstOrDefault(i => !before.Contains(i.Id) && i.Kind == "video"), 25);
        if (!Expect(video is not null, "a stopped recording lands on the shelf")) return;
        var file = new FileInfo(video!.Url);
        Expect(file.Exists && file.Length > 10_000 && IsMp4(file.FullName), $"as an MP4 with something in it ({(file.Exists ? file.Length : 0)} bytes)");
        // An agent cannot watch a video, so it is given these.
        var frames = Path.Combine(data, "Frames", video.Id.ToString().ToUpperInvariant());
        Expect(Wait(() => File.Exists(Path.Combine(frames, "frames.json")), 30) && Directory.GetFiles(frames, "*.png").Length > 1,
            "with still frames for agents");
    }

    void OtherSourcesLand()
    {
        var before = Ids();
        try { card.CopyPicture(); }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            Expect(false, $"the check can copy a picture: the clipboard is held by {Native.ClipboardHolder()}");
            return;
        }
        Expect(Wait(() => Items().Any(i => !before.Contains(i.Id) && i.Source == "clipboard"), 5), "a picture copied in another app lands");

        before = Ids();
        var screenshots = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Screenshots");
        Directory.CreateDirectory(screenshots);
        SavePicture(Path.Combine(screenshots, $"Screenshot {DateTime.Now:yyyy-MM-dd HHmmss}.png"));
        Expect(Wait(() => Items().Any(i => !before.Contains(i.Id) && i.Source == "screenshotFolder"), 5), "a Windows screenshot lands");

        before = Ids();
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Directory.CreateDirectory(downloads);
        File.WriteAllText(Path.Combine(downloads, $"Snapario check {Guid.NewGuid():N}.txt"), "A download, as a browser leaves one.");
        Expect(Wait(() => Items().Any(i => !before.Contains(i.Id) && i.Source == "downloads"), 5), "a download lands");

        // Firefox holds the name with an empty file, writes beside it, and puts the whole file in its place.
        before = Ids();
        var whole = Path.Combine(downloads, $"Snapario check {Guid.NewGuid():N}.txt");
        File.WriteAllText(whole, "");
        File.WriteAllText(whole + ".part", "Half");
        Expect(!Wait(() => Items().Any(i => !before.Contains(i.Id)), 2), "a download under way stays off the shelf");
        File.Move(whole + ".part", whole, overwrite: true);
        Expect(Wait(() => Items().Any(i => !before.Contains(i.Id) && i.Source == "downloads"), 5), "a download lands once it is whole");
    }

    void ShortcutCanBeChanged()
    {
        var shelf = SettledShelf();
        if (!Expect(shelf is not null, "the shelf is up for its menu")) return;
        var more = shelf!.FindFirstDescendant(Find.ByName("More"));
        if (!Expect(more is not null, "the More button is on the shelf")) return;
        Click(more);
        var entry = Wait(() => automation.GetDesktop().FindAllDescendants(Find.ByControlType(ControlType.MenuItem))
            .FirstOrDefault(m => m.Name.Contains("Settings")), 3);
        if (!Expect(entry is not null, "the shelf's More menu has Settings")) return;
        Click(entry);
        var settings = Wait(() => AppWindow("Settings"), 5);
        if (!Expect(settings is not null, "Settings opens")) return;
        Expect(Wait(() => ShelfIsClearOf(settings!)), "the shelf leaves Settings unobstructed");
        Click(settings!.FindFirstDescendant(Find.ByAutomationId("settingsShortcuts")));
        var field = Wait(() => settings.FindFirstDescendant(Find.ByName("Area or window").And(Find.ByControlType(ControlType.Button))), 3);
        if (!Expect(field is not null, "the Shortcuts page lists Area or window")) return;
        // Alone it goes last, so that the keys after it have to give it back to the Snipping Tool.
        foreach (var (label, keys) in new (string, VirtualKeyShort[])[]
        {
            ("Ctrl+Print Screen", [CONTROL, SNAPSHOT]), ("Shift+Print Screen", [SHIFT, SNAPSHOT]), ("Print Screen", [SNAPSHOT]),
        })
        {
            var before = Ids();
            Click(field);
            // Pressed before the field listens, Print Screen alone still opens the Snipping Tool.
            if (!Expect(Wait(() => settings.FindFirstDescendant(Find.ByName("Delete turns it off. Esc keeps it.")) is not null, 3),
                $"the field waits for {label}")) return;
            Keyboard.TypeSimultaneously(keys);
            if (!Expect(Wait(() => field!.Properties.ItemStatus.ValueOrDefault == label, 3),
                $"Settings records {label} ({field!.Properties.ItemStatus.ValueOrDefault})")) return;
            if (!OpensPicker(label, keys)) return;
            Expect(Items().All(i => before.Contains(i.Id)), $"{label} did not also save a desktop screenshot");
            settings.SetForeground();
        }
        Picture("settings-print-screen", settings);
        Expect(SnippingToolKey() == 0, "Windows no longer opens the Snipping Tool with Print Screen");
        Click(field);
        Pause(0.4);
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_7);
        Expect(Wait(() => field!.Properties.ItemStatus.ValueOrDefault == "Ctrl+Shift+7", 3),
            $"typing Ctrl+Shift+7 changes it ({field!.Properties.ItemStatus.ValueOrDefault})");
        Expect(Wait(() => SnippingToolKey() == 1, 3), "Print Screen opens the Snipping Tool again once Snapario has other keys");
        Picture("settings-shortcuts", settings);
        ChangeDefaultBackground(settings);
        settings.AsWindow().Close();
        Wait(() => AppWindow("Settings") is null, 3);

        if (!OpensPicker("Ctrl+Shift+7", CONTROL, SHIFT, KEY_7)) return;
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
        Pause(1.5);
        Expect(Overlay() == IntPtr.Zero, "the old keys no longer do");
        if (Overlay() != IntPtr.Zero) Keyboard.Type(ESCAPE);
    }

    static int? SnippingToolKey() =>
        Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Keyboard", "PrintScreenKeyForSnippingEnabled", null) as int?;

    bool OpensPicker(string label, params VirtualKeyShort[] keys)
    {
        card.Front();
        Keyboard.TypeSimultaneously(keys);
        var picker = Wait(Overlay, 5);
        // The overlay is visible just before it takes keyboard focus.
        if (!Expect(picker != IntPtr.Zero && Wait(() => Native.GetForegroundWindow() == picker),
            $"{label} opens the picker outside Settings and gives it the keyboard")) return false;
        Keyboard.Type(ESCAPE);
        return Expect(Wait(() => Overlay() == IntPtr.Zero, 3), "Escape closes the new shortcut's selection");
    }

    void ChangeDefaultBackground(AutomationElement settings)
    {
        AutomationElement? Button(string id) => Wait(() => settings.FindFirstDescendant(Find.ByAutomationId(id)), 3);
        AutomationElement? Entry(string id) => Wait(() => automation.GetDesktop()
            .FindFirstDescendant(Find.ByAutomationId(id).And(Find.ByProcessId(app.Id))), 3);
        JsonObject? Defaults() => Settings("styles.json")?["defaults"] as JsonObject;

        Click(Button("settingsStyle"));
        Click(Button("backgroundSelection"));
        var customize = Entry("customizeSelection");
        if (!Expect(customize is not null, "Style can customize the default for cards and controls")) return;
        Click(customize);
        var ember = Wait(() => settings.FindFirstDescendant(Find.ByName("Ember").And(Find.ByControlType(ControlType.Button))), 3);
        if (!Expect(ember is not null, "the default editor offers Ember")) return;
        var save = Button("setDefault");
        if (!Expect(save is not null && Wait(() => save.IsEnabled), "the initial preview is ready")) return;
        Click(ember);
        if (!Expect(Wait(() => ember!.Properties.ItemStatus.ValueOrDefault == "Selected" && save!.IsEnabled),
            "Ember is selected and its preview is ready before saving")) return;
        Picture("settings-default", settings);
        Expect(Defaults()?["Selection"] is null, "previewing a look leaves the default alone");
        Click(save);
        string? Background() => Defaults()?["Selection"]?["background"]?.ToString();
        if (!Expect(Wait(() => Background() == "ember"), "Use for New Ones saves Ember for future selections"))
            Say($"Saved background: {Background() ?? "(none)"}");
        Picture("settings-style", settings);
        Click(Button("backgroundSelection"));
        Click(Entry("automaticSelection"));
        Expect(Wait(() => Defaults() is { } saved && !saved.ContainsKey("Selection")), "choosing the look it started with clears the saved default");
    }

    // MARK: The app's state

    sealed record Item(Guid Id, string Kind, string Source, string Url, int? Width, int? Height, bool Used, int Marks, long? Window);

    // Let Snapario replace the file while the check reads the previous version.
    JsonNode? ReadJson(string name)
    {
        using var stream = File.Open(Path.Combine(data, name), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonNode.Parse(stream);
    }

    /// <summary>The shelf as Snapario saved it last.</summary>
    List<Item> Items()
    {
        var file = Path.Combine(data, "items.json");
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(file)) return [];
                if (ReadJson("items.json") is not JsonArray all) return [];
                return all.OfType<JsonObject>().Select(i => new Item(
                    Guid.Parse(i["id"]!.ToString()), i["kind"]?.ToString() ?? "", i["source"]?.ToString() ?? "", i["url"]?.ToString() ?? "",
                    (int?)i["pixelWidth"], (int?)i["pixelHeight"], i["usedAt"] is not null,
                    (i["markers"] as JsonArray)?.Count ?? 0, (long?)i["capturedWindow"])).ToList();
            }
            catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { Pause(0.1); }
        }
        return [];
    }

    HashSet<Guid> Ids() => Items().Select(i => i.Id).ToHashSet();
    Item? WaitForNew(HashSet<Guid> before) => Wait(() => Items().FirstOrDefault(i => !before.Contains(i.Id)), 6);

    JsonObject? Settings(string file = "settings.json")
    {
        try { return ReadJson(file) as JsonObject; }
        catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return null; }
    }

    // MARK: Its windows

    /// <summary>The selection over the screen. It is drawn by Snapario, so UI Automation sees nothing inside it.</summary>
    IntPtr Overlay() => Native.Windows(app.Id, "SnaparioSelection").FirstOrDefault();

    AutomationElement[] AppWindows() => automation.GetDesktop().FindAllChildren(Find.ByProcessId(app.Id));
    AutomationElement? AppWindow(string title) => AppWindows().FirstOrDefault(w => w.Name == title);
    bool ShelfIsClearOf(AutomationElement window) =>
        AppWindow("Snapario") is not { } shelf || !window.BoundingRectangle.IntersectsWith(shelf.BoundingRectangle);
    AutomationElement? InApp(string id) => AppWindows().Select(w => w.FindFirstDescendant(Find.ByAutomationId(id))).FirstOrDefault(e => e is not null);

    AutomationElement? Menu() => automation.GetDesktop().FindFirstDescendant(Find.ByControlType(ControlType.Menu).And(Find.ByProcessId(app.Id)));

    /// <summary>The shelf, brought up with its shortcut when it has gone.</summary>
    AutomationElement? Shelf()
    {
        // A shelf can be visible while WinUI replaces its accessibility tree during a landing.
        // Check the window itself before deciding to send the toggle shortcut.
        var handle = Wait(ShelfHandle, 0.3);
        if (handle == IntPtr.Zero)
        {
            Keyboard.TypeSimultaneously(CONTROL, ALT, SHIFT, KEY_S);
            handle = Wait(ShelfHandle, 3);
        }
        // It can be replaced or gone at any moment while a capture lands, so each try looks anew.
        return handle == IntPtr.Zero ? null : Wait(FindShelf, 3);
    }

    AutomationElement? FindShelf() => ShelfHandle() is var handle && handle != IntPtr.Zero ? automation.FromHandle(handle) : null;

    /// <summary>Where the shelf is, asked again while it is changing.</summary>
    Rectangle ShelfFrame() => Wait(() => FindShelf()?.BoundingRectangle ?? Rectangle.Empty, 1);

    IntPtr ShelfHandle() => Native.Windows(app.Id).FirstOrDefault(w => Native.Title(w) == "Snapario");

    /// <summary>
    /// The tallest picture on the shelf, which leaves the most room beside its buttons, once the
    /// shelf holds still: it settles a moment after a new item, and a person aims at what has.
    /// </summary>
    AutomationElement? TallestPicture()
    {
        var shelf = SettledShelf();
        var reopened = false;
        return Wait(() =>
        {
            // After a drop the shelf can finish hiding just as we start aiming for the next picture.
            if (!reopened && ShelfHandle() == IntPtr.Zero)
            {
                reopened = true;
                shelf = SettledShelf();
            }
            if (shelf is null) return null;
            var bounds = shelf.BoundingRectangle;
            return shelf.FindAllDescendants(Find.ByAutomationId("item"))
                .Where(p => p.BoundingRectangle.Height > 0 && bounds.Contains(Middle(p)))
                .OrderByDescending(p => p.BoundingRectangle.Height).FirstOrDefault();
        }, 3);
    }

    AutomationElement? SettledShelf()
    {
        var shelf = Shelf();
        if (shelf is null) return null;
        var still = Stopwatch.StartNew();
        var waited = Stopwatch.StartNew();
        var last = ShelfFrame();
        while (still.Elapsed < TimeSpan.FromSeconds(0.5) && waited.Elapsed < TimeSpan.FromSeconds(3))
        {
            Thread.Sleep(100);
            if (ShelfFrame() is var now && now != last) { last = now; still.Restart(); }
        }
        return shelf;
    }

    bool OpenSelection()
    {
        card.Front();
        Pause(0.3);
        Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
        var open = Expect(Wait(Overlay, 5) != IntPtr.Zero, "the selection opens");
        // The screen dims in, and the windows under the pointer are read, before a click means something.
        Pause(0.6);
        return open;
    }

    // MARK: Hands

    /// <summary>
    /// A place on a shelf picture clear of the buttons that show on it while it is pointed at:
    /// a bar about 26 points tall along its bottom, and remove in its top right corner.
    /// </summary>
    static Point OnPicture(AutomationElement picture)
    {
        var r = picture.BoundingRectangle;
        return new Point(r.X + r.Width / 4, r.Y + Math.Max(3, (r.Height - 26) / 2));
    }

    static Point Middle(AutomationElement element)
    {
        var r = element.BoundingRectangle;
        return new Point(r.X + r.Width / 2, r.Y + r.Height / 2);
    }

    void Click(AutomationElement? element)
    {
        if (element is null) throw new InvalidOperationException("The control never appeared.");
        if (!Wait(() => element.IsEnabled && !element.IsOffscreen && !element.BoundingRectangle.IsEmpty &&
            Native.OwnsPoint(element.Properties.ProcessId.Value, Middle(element)), 3))
            throw new InvalidOperationException($"Cannot click {element.Name} at {element.BoundingRectangle}. " +
                $"The window at its center is {Native.Title(Native.WindowFromPoint(Middle(element)))}.");
        // A menu slides open: measured on the way, its commands are no longer there when the click comes.
        var last = Rectangle.Empty;
        Wait(() => { var was = last; Pause(0.05); return (last = element.BoundingRectangle) == was; }, 2);
        Mouse.MoveTo(Middle(element));
        Pause(0.2);
        if (!element.BoundingRectangle.Contains(Mouse.Position)) Mouse.MoveTo(Middle(element));
        Mouse.Click();
        Pause(0.3);
    }

    /// <summary>
    /// A drag a person would make: press, a short move that starts it, then on to the end. With
    /// <paramref name="hold"/> it waits over the target before letting go, as a drop between apps needs.
    /// </summary>
    /// <summary>To a point in small steps of real input, as a hand moves a mouse.</summary>
    static void Glide(Point to)
    {
        var from = Mouse.Position;
        var steps = Math.Max(1, (int)(Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)) / 8));
        for (var i = 1; i <= steps; i++)
        {
            Native.MovePointer(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps);
            Thread.Sleep(Emulated ? 32 : 6);
        }
    }

    void Drag(Point from, Point to, bool hold = false, Action? during = null)
    {
        if (hold)
        {
            if (!Wait(() => card.Covers(to), 2))
                throw new InvalidOperationException($"The drop point is covered by {Native.Title(Native.WindowFromPoint(to))}.");
            card.AcceptsDrop.Reset();
        }
        Mouse.MoveTo(from);
        Pause(0.2);
        Mouse.Down(MouseButton.Left);
        Pause(0.15);
        Glide(new Point(from.X + Math.Sign(to.X - from.X) * 12, from.Y + Math.Sign(to.Y - from.Y) * 12));
        Pause(hold ? 0.5 : 0.1);
        Glide(to);
        // Wait for the receiving app to show the copy cursor before releasing the file.
        if (hold) card.AcceptsDrop.Wait(Deadline(4));
        Pause(hold ? 0.4 : 0.2);
        during?.Invoke();
        Mouse.Up(MouseButton.Left);
        Pause(0.2);
    }

    // MARK: Pictures

    /// <summary>The desktop as it is.</summary>
    void Shot(string name)
    {
        try { FlaUI.Core.Capturing.Capture.Screen().ToFile(Path.Combine(look, name + ".png")); }
        catch (Exception e) { Say($"No picture of {name}: {e.Message}"); }
    }

    /// <summary>One window, as it is on the desktop.</summary>
    void Picture(string name, AutomationElement window)
    {
        try { FlaUI.Core.Capturing.Capture.Element(window).ToFile(Path.Combine(look, name + ".png")); }
        catch (Exception e) { Say($"No picture of {name}: {e.Message}"); }
    }

    static void SavePicture(string path)
    {
        using var picture = new Bitmap(400, 260);
        using (var g = Graphics.FromImage(picture)) g.Clear(Color.SteelBlue);
        picture.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    static bool IsMp4(string path)
    {
        var head = new byte[12];
        using var stream = File.OpenRead(path);
        return stream.Read(head, 0, 12) == 12 && System.Text.Encoding.ASCII.GetString(head, 4, 4) == "ftyp";
    }

    // MARK: Checking

    void Scenario(string name, Action run)
    {
        // The welcome has to be closed whatever comes next.
        if (Environment.GetEnvironmentVariable("SNAPARIO_ONLY") is { Length: > 0 } only && name != "welcome" && !only.Split(',').Contains(name)) return;
        Say($"— {name}");
        try { run(); }
        catch (Exception e) { Expect(false, $"{name} stopped: {e.GetType().Name}: {e.Message}"); }
        Shot(name.Replace(' ', '-') + "-after");
        // Leave nothing open for the next one.
        if (Overlay() != IntPtr.Zero)
        {
            Keyboard.Type(ESCAPE);
            Wait(() => Overlay() == IntPtr.Zero, 2);
        }
        if (app.HasExited) throw new InvalidOperationException($"Snapario quit during {name}.");
    }

    bool Expect(bool ok, string what)
    {
        var line = (ok ? "✓ " : "✗ ") + what;
        lines.Add(line);
        if (!ok) failed.Add(what);
        Say(line);
        if (!ok && Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == "true") Console.WriteLine($"::error::{what}");
        return ok;
    }

    static T? Wait<T>(Func<T?> until, double seconds = 5)
    {
        var elapsed = Stopwatch.StartNew();
        var timeout = Deadline(seconds);
        while (true)
        {
            T? value;
            try { value = until(); }
            // UI Automation can lose a provider while a shelf row or popup is replaced.
            catch (System.Runtime.InteropServices.COMException) when (elapsed.Elapsed < timeout)
            {
                Pause(0.1);
                continue;
            }
            if (value is not null && !value.Equals(default(T))) return value;
            if (elapsed.Elapsed >= timeout) return value;
            Pause(0.1);
        }
    }

    static bool Wait(Func<bool> until, double seconds = 5) => Wait<object>(() => until() ? true : null, seconds) is not null;

    static void Pause(double seconds) => Thread.Sleep(TimeSpan.FromSeconds(seconds * (Emulated ? 2 : 1)));

    static void Say(string line) => Console.WriteLine($"{DateTime.Now:HH:mm:ss.f} {line}");
}
