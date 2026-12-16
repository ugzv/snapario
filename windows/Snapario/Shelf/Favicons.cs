using Microsoft.UI.Xaml.Media;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>Site icons for captures. Check the disk and local projects before asking the site itself.</summary>
sealed class Favicons
{
    public static Favicons Shared { get; } = new();

    internal sealed record Icon(ImageSource Picture, bool Light);
    readonly Dictionary<string, Icon> images = [];
    readonly Dictionary<string, DateTime> retryAfter = [];
    CancellationTokenSource downloads = new();

    Favicons()
    {
        Setting.Changed += name =>
        {
            if (name != Setting.SiteIcons) return;
            downloads.Cancel();
            downloads.Dispose();
            downloads = new();
            retryAfter.Clear();
        };
    }

    public event Action<string>? Loaded;

    public Icon? Image(string host) => images.GetValueOrDefault(host);

    // Sample the mark itself, ignoring transparent pixels. RGB already includes alpha.
    static bool IsLight(PixelImage icon)
    {
        var pixels = icon.RgbaBytes(16, 16);
        int light = 0, alpha = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            light += 3 * pixels[i] + 6 * pixels[i + 1] + pixels[i + 2];
            alpha += pixels[i + 3];
        }
        return light > 6 * alpha;
    }

    public void Load(string host, string? app)
    {
        if (images.ContainsKey(host) || host.Length is 0 or > 253 || host is "." or ".."
            || host.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || retryAfter.GetValueOrDefault(host) > DateTime.UtcNow) return;
        retryAfter[host] = DateTime.MaxValue;
        _ = Run(host, app, downloads.Token);
    }

    async Task Run(string host, string? app, CancellationToken cancel)
    {
        var store = App.Current!.Store;
        var folder = store.Disk.Favicons;
        var projects = store.ProjectFolders.Roots;
        bool Allowed() => Setting.On(Setting.SiteIcons) && store.HideRules.Levels(app, host, isBrowser: true) == PrivacyLevel.None;
        try
        {
            var icon = await Task.Run(() => CaptureStrip.SourceIcon.Favicon(host, folder, projects), cancel);
            if (icon is null)
            {
                if (cancel.IsCancellationRequested || !Allowed()) return;
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                deadline.CancelAfter(TimeSpan.FromSeconds(10));
                icon = await Task.Run(() => SiteIcon.Download(host, deadline.Token), deadline.Token);
                if (icon is null || cancel.IsCancellationRequested || !Allowed()) return;
                if (await Task.Run(() => Save(icon, host, folder), cancel)) store.FaviconDownloaded(host);
            }
            images[host] = new Icon(Bitmaps.From(icon), IsLight(icon));
            Loaded?.Invoke(host);
        }
        catch (OperationCanceledException) { }
        finally
        {
            // Do not retry on every redraw when a site is offline.
            if (!cancel.IsCancellationRequested)
            {
                if (images.ContainsKey(host)) retryAfter.Remove(host);
                else retryAfter[host] = DateTime.UtcNow.AddMinutes(2);
            }
        }
    }

    static bool Save(PixelImage icon, string host, string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            return icon.WritePng(Path.Combine(folder, host));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
