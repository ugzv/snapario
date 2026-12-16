using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using FlaUI.Core.Input;
using Snapario.ClickCheck;
using static FlaUI.Core.WindowsAPI.VirtualKeyShort;

sealed partial class Check
{
    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    static extern bool SetParameter(uint action, uint param, IntPtr value, uint flags);

    // The disposable hosted desktop can start with Windows animations off.
    static void EnableRunnerAnimations()
    {
        SetParameter(0x103F /* SPI_SETUIEFFECTS */, 0, 1, 2);
        SetParameter(0x1043 /* SPI_SETCLIENTAREAANIMATION */, 0, 1, 2);
    }

    // Optional network check. Use a disposable desktop and clean browser profiles.
    void CaptureBrowserPages()
    {
        var edge = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Microsoft\Edge\Application\msedge.exe");
        var chrome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Google\Chrome\Application\chrome.exe");
        BrowserCapture(edge, "https://snapario.com/", "Snapario", film: true);
        BrowserCapture(chrome, "https://github.com/ugzv/snapario", "snapario", cover: true);
        BrowserCapture(edge, "https://www.python.org/", "Python.org");
        BrowserCapture(chrome, "https://go.dev/", "Go Programming Language");
        BrowserCapture(edge, "https://www.wikipedia.org/", "Wikipedia");
        var shelf = Shelf();
        if (shelf is not null) Picture("browser-shelf", shelf);
        app.Kill();
        app.WaitForExit();
        app = Process.Start(app.StartInfo)!;
        var saved = Wait(() => AppWindow("Snapario"), 15);
        if (Expect(saved is not null, "website captures survive a restart"))
        {
            var sites = new[] { "snapario.com", "github.com", "python.org", "go.dev", "wikipedia.org" };
            Expect(Wait(() => sites.All(host => saved!.FindFirstDescendant(Find.ByAutomationId("sourceFavicon").And(Find.ByName(host))) is not null)),
                "all five website icons return on the restored shelf");
            Pause(0.5);
            Picture("web-restored", saved!);
        }
        card.Front();
        PictureDragsOut();
    }

    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    void BrowserCapture(string browser, string url, string title, bool film = false, bool cover = false)
    {
        var host = new Uri(url).Host;
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        var start = new ProcessStartInfo(browser) { UseShellExecute = false };
        foreach (var argument in new[] { "--no-first-run", "--no-default-browser-check", "--disable-sync",
            "--start-maximized", "--user-data-dir=" + Path.Combine(data, host), url }) start.ArgumentList.Add(argument);
        using var session = Process.Start(start)!;
        try
        {
            var window = Wait(() => Native.Windows(session.Id, "Chrome_WidgetWin_1")
                .FirstOrDefault(w => Native.Title(w).Contains(title, StringComparison.OrdinalIgnoreCase)), 20);
            if (!Expect(window != IntPtr.Zero, $"{Path.GetFileName(browser)} opens {host}"))
            {
                Shot(host + "-browser");
                return;
            }
            var area = Native.VisibleBounds(window);
            var from = new Point(area.Left + 70, area.Top + 175);
            if (film) from = new Point(area.Left + 492, area.Top + 152);
            var end = new Point(Math.Min(area.Right - 40, from.X + (film ? 420 : 562)), Math.Min(area.Bottom - 30, from.Y + 315));
            // A tab can already have its title while its page is still blank.
            var painted = Wait(() => HasContent(from, end), 15);
            if (painted) Pause(film ? 3 : 1);
            Shot(host + "-browser");
            if (!Expect(painted, $"the selected area of {host} has painted")) return;
            Mouse.Click(new Point(area.Left + area.Width / 2, area.Top + 16));
            Mouse.MoveTo(from);
            var before = Ids();
            Keyboard.TypeSimultaneously(CONTROL, SHIFT, KEY_3);
            if (!Expect(Wait(Overlay, 5) != IntPtr.Zero, $"capture opens on {host}")) return;
            Pause(0.5);
            if (cover)
            {
                // A window can appear after the picker freezes the tab. The capture still belongs to the tab.
                const uint noSizeOrActivation = 0x0001 | 0x0010;
                var picker = Overlay();
                Expect(card.Run(() => SetWindowPos(card.Handle, picker, from.X, from.Y, 0, 0, noSizeOrActivation)
                       && Native.Above(card.Handle, window)),
                    "another window covers the browser behind the picker");
            }
            var recording = film ? Task.Run(RecordMotion) : Task.CompletedTask;
            Keyboard.Press(CONTROL);
            try { Drag(from, end); }
            finally { Keyboard.Release(CONTROL); }
            var item = WaitForNew(before);
            recording.GetAwaiter().GetResult();
            if (!Expect(item is not null, $"a capture of {host} lands on the shelf")) return;
            bool Identified()
            {
                try
                {
                    var all = JsonNode.Parse(File.ReadAllText(Path.Combine(data, "items.json")))!.AsArray();
                    var saved = all.OfType<JsonObject>().FirstOrDefault(i => Guid.Parse(i["id"]!.ToString()) == item!.Id);
                    return saved?["sourceHost"]?.ToString() == host;
                }
                catch (Exception e) when (e is IOException or System.Text.Json.JsonException) { return false; }
            }
            Expect(Wait(Identified, 6), $"Snapario identifies {host} from the active tab");
            var file = Path.Combine(data, "Favicons", host);
            Expect(Wait(() => File.Exists(file) && new FileInfo(file).Length > 0, 15), $"the site icon for {host} is cached");
            // Wait for the shelf itself. A browser popup can briefly interrupt UI Automation.
            var shelf = Wait(() => AppWindow("Snapario"), 5);
            if (shelf is null) { Expect(false, "the browser capture has a shelf"); return; }
            Expect(Wait(() => shelf.FindFirstDescendant(Find.ByAutomationId("sourceFavicon").And(Find.ByName(host))) is not null),
                $"the shelf displays the site icon for {host}");
            // The icon can load while the picture is still flying over the shelf.
            if (!film) Pause(1);
            Picture(host + "-shelf", shelf);
            Shot(host + "-capture");
        }
        finally
        {
            if (cover) card.Front();
            if (!session.HasExited) session.Kill(entireProcessTree: true);
            session.WaitForExit(5000);
        }
    }

    static bool HasContent(Point from, Point end)
    {
        using var sample = new Bitmap(end.X - from.X, end.Y - from.Y);
        using (var graphics = Graphics.FromImage(sample))
            graphics.CopyFromScreen(from, Point.Empty, sample.Size);
        var background = sample.GetPixel(0, 0).GetBrightness();
        int different = 0;
        for (int y = 0; y < sample.Height; y += 6)
            for (int x = 0; x < sample.Width; x += 6)
                if (Math.Abs(sample.GetPixel(x, y).GetBrightness() - background) > 0.15 && ++different >= 30)
                    return true;
        return false;
    }

    // Sample the real desktop during the pick, flight and landing. Save timestamps
    // so playback can show pauses even when the runner cannot sample at a steady rate.
    void RecordMotion()
    {
        var area = Screen.PrimaryScreen!.Bounds;
        var folder = Path.Combine(look, "motion");
        Directory.CreateDirectory(folder);
        using var image = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb);
        using var graphics = Graphics.FromImage(image);
        var clock = Stopwatch.StartNew();
        var times = new List<long>();
        while (clock.Elapsed.TotalSeconds < 4)
        {
            var at = clock.ElapsedMilliseconds;
            graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
            image.Save(Path.Combine(folder, $"{times.Count:000}.jpg"), ImageFormat.Jpeg);
            times.Add(at);
            var remaining = 32 - (int)(clock.ElapsedMilliseconds - at);
            if (remaining > 0) Thread.Sleep(remaining);
        }
        File.WriteAllLines(Path.Combine(folder, "times.txt"), times.Select(t => t.ToString()));
        Say($"Captured {times.Count} frames in {clock.ElapsedMilliseconds} ms");
    }
}
