using Microsoft.UI.Xaml.Media;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>Site icons for captures. Check the disk and local projects before asking the site itself.</summary>
sealed class Favicons
{
    public static Favicons Shared { get; } = new();

    readonly Dictionary<string, ImageSource> images = [];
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

    public ImageSource? Image(string host) => images.GetValueOrDefault(host);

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
            images[host] = Bitmaps.From(icon);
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
