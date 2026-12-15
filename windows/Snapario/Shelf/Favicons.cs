using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// Site icons for captures of browser pages, fetched from the site itself and kept on disk. What
/// is already on disk, or in a project's own assets, is read by the core; this adds the download.
/// Use it from the UI thread.
/// </summary>
sealed partial class Favicons
{
    public static Favicons Shared { get; } = new();

    readonly Dictionary<string, ImageSource> images = [];
    readonly Dictionary<string, Task> loading = [];
    static readonly HttpClient web = new() { Timeout = TimeSpan.FromSeconds(8) };

    /// <summary>Called when a site's icon is ready to draw.</summary>
    public event Action<string>? Loaded;

    public ImageSource? Image(string host) => images.GetValueOrDefault(host);

    static string Folder => App.Current!.Store.Disk.Favicons;

    /// <summary>A host that can be a file's name here: no slash, no colon of a port, nothing Windows refuses.</summary>
    static bool IsFileName(string host) =>
        host.Length != 0 && host is not ("." or "..") && host.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    public void Load(string host)
    {
        if (images.ContainsKey(host) || loading.ContainsKey(host) || !IsFileName(host)) return;
        loading[host] = Run(host);
    }

    async Task Run(string host)
    {
        var store = App.Current!.Store;
        var folder = Folder;
        var projects = store.ProjectFolders.Roots;
        var icon = await Task.Run(() => CaptureStrip.SourceIcon.Favicon(host, folder, projects));
        if (icon is null && !Setting.On(Setting.SiteIcons))
        {
            loading.Remove(host);
            return;
        }
        if (icon is null && await Fetch(host) is byte[] data && PixelImage.Decode(data) is PixelImage fetched)
        {
            icon = fetched;
            try
            {
                Directory.CreateDirectory(folder);
                var file = Path.Combine(folder, host);
                var temp = file + ".tmp";
                await File.WriteAllBytesAsync(temp, data);
                File.Move(temp, file, overwrite: true);
                store.FaviconDownloaded(host);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        // A host that failed stays in `loading`, so it is tried once per launch, not per redraw.
        if (icon is null) return;
        images[host] = Bitmaps.From(icon);
        loading.Remove(host);
        Loaded?.Invoke(host);
    }

    /// <summary>Tries the standard address first, then the icon the site's front page names.</summary>
    static async Task<byte[]?> Fetch(string host)
    {
        try
        {
            var root = new Uri($"https://{host}/");
            if (await ImageData(new Uri(root, "favicon.ico")) is byte[] standard) return standard;
            using var page = await web.GetAsync(root, HttpCompletionOption.ResponseHeadersRead);
            if (!page.IsSuccessStatusCode) return null;
            var bytes = new byte[200_000];
            await using var stream = await page.Content.ReadAsStreamAsync();
            var read = 0;
            while (read < bytes.Length && await stream.ReadAsync(bytes.AsMemory(read)) is var n and > 0) read += n;
            var html = System.Text.Encoding.UTF8.GetString(bytes, 0, read);
            if (IconTag().Match(html) is not { Success: true } tag || Href().Match(tag.Value) is not { Success: true } href) return null;
            return await ImageData(new Uri(root, href.Groups[1].Value));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or UriFormatException or IOException) { return null; }
    }

    static async Task<byte[]?> ImageData(Uri url)
    {
        try
        {
            using var response = await web.GetAsync(url);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > 2_000_000) return null;
            var data = await response.Content.ReadAsByteArrayAsync();
            return PixelImage.Decode(data) is null ? null : data;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    [GeneratedRegex("""<link[^>]*rel=["'][^"']*icon[^"']*["'][^>]*>""", RegexOptions.IgnoreCase)]
    private static partial Regex IconTag();

    [GeneratedRegex("""href=["']([^"']+)["']""", RegexOptions.IgnoreCase)]
    private static partial Regex Href();
}
