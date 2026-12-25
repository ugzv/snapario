using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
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

    readonly ConcurrentDictionary<string, Task<PixelImage?>> icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The icon of the app with this file name, found without blocking the caller.</summary>
    public async Task<PixelImage?> Find(string appId)
    {
        var loading = icons.GetOrAdd(appId, id => Task.Run(async () =>
            PathOf(id) is string path && await Bitmaps.OfFile(path, 64) is { } found ? found.Image : null));
        var image = await loading.ConfigureAwait(false);
        // On restore the app may not be running yet. Let the next capture look it up again.
        if (image is null) icons.TryRemove(new KeyValuePair<string, Task<PixelImage?>>(appId, loading));
        return image;
    }

    readonly Dictionary<string, (ImageSource? Icon, string? Name)> used = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The icon and the name of an app a picture went to, or null until Windows has found them:
    /// then <paramref name="found"/> runs. Use it from the UI thread.
    /// </summary>
    public (ImageSource? Icon, string? Name)? Known(string appId, Action found)
    {
        if (used.TryGetValue(appId, out var known)) return known;
        _ = Look();
        return null;

        async Task Look()
        {
            var icon = await Find(appId);
            // The frame Windows puts round its own kind of apps goes by its own name, not theirs,
            // and Snapario's own editor is no place a picture went to.
            var path = appId.ToLowerInvariant() is "applicationframehost.exe" or "snapario.exe" ? null : await Task.Run(() => PathOf(appId));
            var name = appId.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase) ? "File Explorer" : Capture.WindowProbe.AppName(path);
            used[appId] = path is null ? (null, null) : (icon is null ? null : Bitmaps.From(icon), name);
            found();
        }
    }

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
    readonly bool onPicture;
    bool attached;

    public SourceIcon(ShelfItem item, bool onPicture = false)
    {
        this.onPicture = onPicture;
        Width = Height = onPicture ? 20 : 16;
        Ui.RoundClip(this, onPicture ? 6 : 3.5);
        if (onPicture) Ui.RoundClip(picture, 3.5);
        Children.Add(picture);
        Loaded += (_, _) => Attach(true);
        Unloaded += (_, _) => Attach(false);
        Update(item);
    }

    void Attach(bool on)
    {
        if (on == attached) return;
        attached = on;
        if (on)
        {
            Favicons.Shared.Loaded += SiteLoaded;
            Setting.Changed += SettingChanged;
            Update(item);
        }
        else
        {
            Favicons.Shared.Loaded -= SiteLoaded;
            Setting.Changed -= SettingChanged;
        }
    }

    void SettingChanged(string name)
    {
        if (name == Setting.SiteIcons) Update(item);
    }

    void SiteLoaded(string host)
    {
        if (host == item.SourceHost) Update(item);
    }

    public void Update(ShelfItem next)
    {
        item = next;
        if (item.Source.IsCapture() && item.SourceHost is string site)
        {
            if (Favicons.Shared.Image(site) is { } icon)
            {
                Show(icon.Picture, site);
                if (onPicture || icon.Light != Ui.Dark)
                    Background = icon.Light ? Ui.Black(0.82) : Ui.White(0.96);
                return;
            }
            Favicons.Shared.Load(site, item.SourceBundleID);
        }
        if (item.SourceBundleID is string app && appImages.TryGetValue(app, out var known))
        {
            Show(known);
            return;
        }
        Plain();
        if (item.SourceBundleID is string id) _ = ShowApp(id, next.Id);
    }

    async Task ShowApp(string app, Guid id)
    {
        if (await ProgramIcons.Shared.Find(app) is not PixelImage found) return;
        if (!appImages.TryGetValue(app, out var image)) appImages[app] = image = Bitmaps.From(found);
        // A site icon may have arrived while Windows was looking up the app.
        if (item.Id == id && item.SourceBundleID == app) Update(item);
    }

    void Show(ImageSource image, string? site = null)
    {
        Background = null;
        AutomationProperties.SetAutomationId(picture, site is null ? "sourceAppIcon" : "sourceFavicon");
        AutomationProperties.SetName(picture, site ?? item.SourceApp ?? item.SourceBundleID ?? "");
        picture.Source = image;
        picture.Visibility = Visibility.Visible;
        while (Children.Count > 1) Children.RemoveAt(1);
    }

    void Plain()
    {
        picture.Source = null;
        picture.Visibility = Visibility.Collapsed;
        while (Children.Count > 1) Children.RemoveAt(1);
        var label = (item.SourceHost ?? item.SourceApp ?? Path.GetFileNameWithoutExtension(item.SourceBundleID))?.Trim();
        if (string.IsNullOrEmpty(label))
        {
            Background = null;
            Children.Add(Ui.Icon(item.Kind == ShelfItem.Kinds.Video ? Glyph.Video : item.Source.IsCapture() ? Glyph.Camera : Glyph.Download, 16, Ui.Ink(0.65)));
            return;
        }

        // Keep the same colour for a site or app across launches, even when it is offline.
        uint hash = 0;
        foreach (var c in label) hash = unchecked(31 * hash + c);
        Background = (hash % 4) switch
        {
            0 => Ui.Rgb(47, 98, 177),
            1 => Ui.Rgb(121, 76, 173),
            2 => Ui.Rgb(24, 120, 110),
            _ => Ui.Rgb(177, 69, 92),
        };
        var initial = System.Globalization.StringInfo.GetNextTextElement(label).ToUpperInvariant();
        var text = Ui.Text(initial, 10, Microsoft.UI.Text.FontWeights.SemiBold, Ui.White());
        text.HorizontalAlignment = HorizontalAlignment.Center;
        Children.Add(text);
    }
}
