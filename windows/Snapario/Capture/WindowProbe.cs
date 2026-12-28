using System.Diagnostics;
using Snapario.Core;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>What sits under a captured area.</summary>
sealed record CapturedWindow(
    uint ProcessId,
    string? AppName,
    /// <summary>The program's file name in lower case, such as "chrome.exe": Windows' bundle identifier.</summary>
    string? AppId,
    /// <summary>The window's title with the app's own name trimmed off the end.</summary>
    string? Title,
    /// <summary>True when this is the app's frontmost window, the one a browser reports its address for.</summary>
    bool IsFrontWindow,
    IntPtr Handle)
{
    /// <summary>False when what was picked is a menu or a panel, whichever window it is named after.</summary>
    public bool IsOrdinary { get; init; } = true;
}

static class WindowProbe
{
    /// <summary>An ordinary app window on screen, in desktop pixels.</summary>
    public sealed record AppWindow(IntPtr Handle, Rect Bounds, uint ProcessId, string? Path, string? Title, bool IsOrdinary)
    {
        public string? AppId => Path is null ? null : System.IO.Path.GetFileName(Path).ToLowerInvariant();
    }

    /// <summary>The taskbars, the desktop and the shell's own layers are not things to point at.</summary>
    static readonly HashSet<string> shellClasses =
        ["Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow"];

    /// <summary>
    /// Other apps' windows on screen, front to back. With <paramref name="popups"/>, also their
    /// menus, drop-downs and floating panels, which hold things to point at.
    /// </summary>
    public static List<AppWindow> AppWindows(bool popups = false)
    {
        var own = (uint)Environment.ProcessId;
        var screens = Platform.Screen.All();
        var windows = new List<AppWindow>();
        var paths = new Dictionary<uint, string?>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == own || shellClasses.Contains(ClassName(hwnd))) return true;
            var bounds = Frame(hwnd);
            if (bounds.Width < 2 || bounds.Height < 2) return true;
            var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE);
            // Dictation and screen-control tools keep a clear window over the whole screen, which
            // lets every click through to what is under it. The Mac has to look at its picture to tell.
            if ((ex & WS_EX_TRANSPARENT) != 0 && (ex & WS_EX_LAYERED) != 0) return true;
            var owned = GetWindow(hwnd, GW_OWNER) != IntPtr.Zero;
            var ordinary = (ex & WS_EX_TOOLWINDOW) == 0 && (!owned || (ex & WS_EX_APPWINDOW) != 0);
            if (!ordinary)
            {
                if (!popups) return true;
                // A see-through sheet over a whole display is not a thing to point at.
                if (screens.Any(s => bounds.Width >= s.Bounds.Width * 0.9 && bounds.Height >= s.Bounds.Height * 0.9)) return true;
            }
            if (!paths.TryGetValue(pid, out var path)) paths[pid] = path = ProcessPath(pid);
            var title = WindowText(hwnd);
            windows.Add(new AppWindow(hwnd, bounds, pid, path, title.Length == 0 ? null : title, ordinary));
            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>The part of a window that shows, in desktop pixels: without the invisible borders it is resized by.</summary>
    public static Rect Frame(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, System.Runtime.InteropServices.Marshal.SizeOf<RECT>()) == 0)
            return frame.ToRect();
        return GetWindowRect(hwnd, out var outer) ? outer.ToRect() : Rect.Null;
    }

    /// <summary>Where a window is now, in desktop pixels, or null once it has closed.</summary>
    public static Rect? Bounds(IntPtr hwnd) => IsWindow(hwnd) && IsWindowVisible(hwnd) ? Frame(hwnd) : null;

    static bool IsCloaked(IntPtr hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool IsZoomed(IntPtr hwnd);

    /// <summary>Windows 11 rounds the corners of a window that fills less than its display, by 8 points.</summary>
    public static double CornerRadius(IntPtr hwnd)
    {
        if (Environment.OSVersion.Version.Build < 22000 || IsZoomed(hwnd)) return 0;
        // 1 is "do not round".
        if (DwmGetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, out int preference, sizeof(int)) == 0 && preference == 1) return 0;
        return 8;
    }

    /// <summary>
    /// The window a captured area belongs to: the frontmost one covering at least half of it, or
    /// else the one covering the most. <paramref name="area"/> is in desktop pixels.
    /// </summary>
    public static CapturedWindow? Under(Rect area, IEnumerable<AppWindow>? snapshot = null)
    {
        var windows = snapshot?.Where(w => w.IsOrdinary) ?? AppWindows();
        double Overlap(AppWindow window)
        {
            var shared = window.Bounds.Intersection(area);
            return shared.IsNull ? 0 : shared.Width * shared.Height;
        }
        var half = area.Width * area.Height / 2;
        var hit = windows.FirstOrDefault(w => Overlap(w) >= half) ?? windows.MaxBy(Overlap);
        return hit is null || Overlap(hit) <= 0 ? null : Describe(hit, windows);
    }

    /// <summary>
    /// The program whose window is at this place on the desktop, such as "chrome.exe": where a drop
    /// landed. The bare desktop is Explorer's. Null on the taskbar, where what is under the pointer
    /// is not a window to be found.
    /// </summary>
    public static string? AppAt(Point desktop) =>
        AppWindows(popups: true).FirstOrDefault(w => w.Bounds.Contains(desktop)) is { } window ? window.AppId
            : Platform.Screen.All().Any(s => s.WorkArea.Contains(desktop)) ? "explorer.exe" : null;

    /// <summary>
    /// The window a pick was made in, among those on screen then. A menu or a panel says little
    /// itself, so its app's own window under it is named, which has the title and the page. A menu
    /// with none is named after the app that shows it.
    /// </summary>
    public static CapturedWindow Of(AppWindow source, Rect area, IReadOnlyCollection<AppWindow> snapshot)
    {
        if (source.IsOrdinary) return Describe(source, snapshot);
        var under = Under(area, snapshot.Where(w => w.ProcessId == source.ProcessId));
        return (under ?? Describe(source, snapshot)) with { IsOrdinary = false };
    }

    /// <summary>The window with this handle, for a capture of one picked window.</summary>
    public static CapturedWindow? Window(IntPtr hwnd)
    {
        var windows = AppWindows(popups: true);
        return windows.FirstOrDefault(w => w.Handle == hwnd) is AppWindow window ? Describe(window, windows) : null;
    }

    public static CapturedWindow Describe(AppWindow window, IEnumerable<AppWindow> windows)
    {
        var appName = AppName(window.Path);
        return new CapturedWindow(
            window.ProcessId, appName, window.AppId, Trimmed(window.Title, appName),
            windows.FirstOrDefault(w => w.ProcessId == window.ProcessId && w.IsOrdinary)?.Handle == window.Handle,
            window.Handle) { IsOrdinary = window.IsOrdinary };
    }

    /// <summary>A closed window's handle can be reused by an unrelated process.</summary>
    public static bool StillOpen(IntPtr handle, uint process) =>
        GetWindowThreadProcessId(handle, out var owner) != 0 && owner == process;

    /// <summary>Do not attach an address from a tab opened after the screen froze.</summary>
    public static bool SamePage(CapturedWindow window) =>
        StillOpen(window.Handle, window.ProcessId) && Naming.IsSamePage(window.Title, Trimmed(WindowText(window.Handle), window.AppName));

    static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The name a program gives itself, such as "Google Chrome", or its file name without ".exe".</summary>
    public static string? AppName(string? path)
    {
        if (path is null) return null;
        if (names.TryGetValue(path, out var known)) return known;
        string? name = null;
        try { name = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
        catch (FileNotFoundException) { }
        // Some Store apps give only their file's name there, as Windows Terminal does. Their package has the real one.
        if (string.IsNullOrEmpty(name) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = PackageName(path) ?? System.IO.Path.GetFileNameWithoutExtension(path);
        return names[path] = name;
    }

    /// <summary>What the Store calls the app a program is part of. Its folder is named after its package.</summary>
    static string? PackageName(string path)
    {
        var folders = path.Split('\\');
        var at = Array.FindIndex(folders, f => f.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 2 >= folders.Length) return null;
        try { return new Windows.Management.Deployment.PackageManager().FindPackageForUser("", folders[at + 1])?.DisplayName is { Length: > 0 } name ? name : null; }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    /// <summary>Many apps end the title with their own name ("Pricing – Stripe - Google Chrome").</summary>
    static string? Trimmed(string? title, string? appName)
    {
        // Edge writes its own name with a zero-width space: "Microsoft\u200B Edge".
        title = title?.Replace("\u200B", "").Trim();
        if (string.IsNullOrEmpty(title)) return null;
        if (appName is not null)
        {
            foreach (var separator in new[] { " - ", " – ", " — " })
            {
                if (title.EndsWith(separator + appName, StringComparison.Ordinal))
                    title = title[..^(separator.Length + appName.Length)];
            }
        }
        return title.Length == 0 ? null : title;
    }
}
