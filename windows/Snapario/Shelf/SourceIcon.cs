using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// The icons of the programs captures came from. A program is known by its file name, such as
/// "chrome.exe", and its icon is what Windows draws for the file.
/// </summary>
sealed class ProgramIcons : IAppIcons
{
    public static ProgramIcons Shared { get; } = new();

    readonly ConcurrentDictionary<string, Task<PixelImage?>> icons = [];

    /// <summary>The icon of the app with this file name, found without blocking the caller.</summary>
    public Task<PixelImage?> Find(string appId) => icons.GetOrAdd(appId, id => Task.Run(async () =>
    {
        var path = PathOf(id);
        if (path is null) return null;
        return await Bitmaps.OfFile(path, 64) is { } found ? found.Image : null;
    }));

    /// <summary>For the core, which asks from a thread of its own.</summary>
    public PixelImage? Icon(string appId) => Find(appId).GetAwaiter().GetResult();

    /// <summary>Where the program is: where it is running, or else where Windows was told it is.</summary>
    static string? PathOf(string id)
    {
        if (id.Length == 0 || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        try
        {
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(id)))
            {
                try { if (process.MainModule?.FileName is string running) return running; }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                finally { process.Dispose(); }
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\" + id);
                if (key?.GetValue(null) as string is string registered && File.Exists(registered.Trim('"'))) return registered.Trim('"');
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException) { }
        }
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Append(Environment.GetFolderPath(Environment.SpecialFolder.System));
        foreach (var folder in folders)
        {
            try { if (folder.Length != 0 && File.Exists(Path.Combine(folder, id))) return Path.Combine(folder, id); }
            catch (ArgumentException) { }
        }
        return null;
    }
}

/// <summary>The icon of the site or app a capture came from, or a plain symbol when that is not known.</summary>
sealed class SourceIcon : Grid
{
    static readonly Dictionary<string, ImageSource> appImages = [];

    ShelfItem item;
    readonly Image picture = new() { Width = 16, Height = 16, Stretch = Stretch.Uniform };
    bool attached;

    public SourceIcon(ShelfItem item)
    {
        Width = Height = 16;
        Children.Add(picture);
        Loaded += (_, _) => Attach(true);
        Unloaded += (_, _) => Attach(false);
        Update(item);
    }

    void Attach(bool on)
    {
        if (on == attached) return;
        attached = on;
        if (on) Favicons.Shared.Loaded += SiteLoaded; else Favicons.Shared.Loaded -= SiteLoaded;
        if (on) Update(item);
    }

    void SiteLoaded(string host)
    {
        if (host == item.SourceHost) Update(item);
    }

    public void Update(ShelfItem next)
    {
        item = next;
        var capture = item.Source.IsCapture();
        if (capture && item.SourceHost is string site && Favicons.Shared.Image(site) is ImageSource icon)
        {
            Show(icon);
            return;
        }
        if (capture && item.SourceHost is string wanted) Favicons.Shared.Load(wanted);
        if (item.SourceBundleID is string app)
        {
            if (appImages.TryGetValue(app, out var known))
            {
                Show(known);
                return;
            }
            _ = ShowApp(app, next.Id);
        }
        Plain();
    }

    async Task ShowApp(string app, Guid id)
    {
        if (await ProgramIcons.Shared.Find(app) is not PixelImage found) return;
        if (!appImages.TryGetValue(app, out var image)) appImages[app] = image = Bitmaps.From(found);
        if (item.Id == id && item.SourceBundleID == app) Show(image);
    }

    void Show(ImageSource image)
    {
        picture.Source = image;
        picture.Visibility = Visibility.Visible;
        while (Children.Count > 1) Children.RemoveAt(1);
    }

    void Plain()
    {
        picture.Source = null;
        picture.Visibility = Visibility.Collapsed;
        while (Children.Count > 1) Children.RemoveAt(1);
        Children.Add(Ui.Glyph(item.Source.IsCapture() ? ShelfGlyphs.Camera : ShelfGlyphs.Download, 13, Ui.Ink(0.55)));
    }
}
