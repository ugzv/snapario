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
    readonly DateTime sharpSince = DateTime.UtcNow;

    Favicons()
    {
        if (Setting.Get<DateTime?>(Setting.SharpIconsSince) is { } since) sharpSince = since.ToUniversalTime();
        else Setting.Set(Setting.SharpIconsSince, sharpSince);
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
            var kept = await Task.Run(() => CaptureStrip.SourceIcon.Favicon(host, folder, projects), cancel);
            if (kept is not null)
            {
                Show(kept, host);
                if (!await Task.Run(() => MayImprove(kept, Path.Combine(folder, host)), cancel)) return;
            }
            if (cancel.IsCancellationRequested || !Allowed()) return;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            var icon = await Task.Run(() => SiteIcon.Download(host, deadline.Token), deadline.Token);
            if (cancel.IsCancellationRequested || !Allowed()) return;
            if (icon is null || icon.Width <= (kept?.Width ?? 0))
            {
                // Saved again as it is, so the site is not asked again for a week.
                if (kept is not null) await Task.Run(() => Save(kept, host, folder), cancel);
                return;
            }
            if (await Task.Run(() => Save(icon, host, folder), cancel)) store.FaviconDownloaded(host);
            Show(icon, host);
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

    void Show(PixelImage icon, string host)
    {
        images[host] = new Icon(Bitmaps.From(icon), IsLight(icon));
        Loaded?.Invoke(host);
    }

    /// <summary>A small icon is looked up again once, and then after a week, in case the site has a sharper one.</summary>
    bool MayImprove(PixelImage icon, string file)
    {
        if (icon.Width >= SiteIcon.Sharp || !File.Exists(file)) return false;
        var saved = File.GetLastWriteTimeUtc(file);
        return saved < sharpSince || saved < DateTime.UtcNow.AddDays(-7);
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
