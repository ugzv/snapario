using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Snapario.Core;

/// <summary>Fetches a site's own public icon. Never sends the captured URL, browser cookies or a referrer.</summary>
public static partial class SiteIcon
{
    /// <summary>
    /// Pixels an icon needs to look sharp under a shared picture. Many sites keep a smaller one at
    /// the standard address and name a better one on their page.
    /// </summary>
    public const int Sharp = 64;

    static readonly HttpClient web = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        ConnectCallback = Connect,
    });

    static SiteIcon() => web.DefaultRequestHeaders.UserAgent.ParseAdd("Snapario/1.0 (+https://snapario.com/)");

    internal static bool CanFetch(string host) =>
        Uri.CheckHostName(host) == UriHostNameType.Dns && host.Contains('.') && !host.EndsWith('.')
        && host[(host.LastIndexOf('.') + 1)..].ToLowerInvariant() is not
            ("local" or "localhost" or "localdomain" or "lan" or "internal" or "home" or "corp" or "private"
            or "intranet" or "invalid" or "test" or "onion" or "arpa" or "example");

    /// <summary>A public name can still resolve to a private network. Check the addresses used by the socket.</summary>
    internal static bool Public(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (bytes.Length == 16) return (bytes[0] & 0xe0) == 0x20;
        return bytes is not ([0 or 10 or 127 or >= 224, ..] or [100, >= 64 and <= 127, ..]
            or [169, 254, ..] or [172, >= 16 and <= 31, ..] or [192, 168, ..] or [198, 18 or 19, ..]);
    }

    static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token);
        if (addresses.Length == 0 || !addresses.All(Public)) throw new HttpRequestException("No public address.");
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    static bool SameSite(Uri root, Uri url) => url.Scheme == "https" && url.IsDefaultPort && url.UserInfo.Length == 0
        && url.SiteName() == root.SiteName();

    /// <summary>The icons a page names, the likeliest sharp one first. An SVG cannot be read here.</summary>
    internal static IEnumerable<Uri> Links(Uri root, string html) =>
        // The site's own icon comes before the one it made for a phone's home screen.
        Named(root, html).OrderBy(i => i switch
        {
            (_, false, >= Sharp) => 0,
            (_, true, 0 or >= Sharp) => 1,
            (_, false, 0) => 2,
            _ => 3,
        }).ThenByDescending(i => i.Size).Select(i => i.Url);

    static IEnumerable<(Uri Url, bool Touch, int Size)> Named(Uri root, string html)
    {
        foreach (Match tag in Link().Matches(html))
        {
            bool icon = false, touch = false;
            var size = 0;
            string? href = null;
            foreach (Match attribute in Attribute().Matches(tag.Value))
            {
                var value = attribute.Groups["value"].Value;
                switch (attribute.Groups[1].Value.ToLowerInvariant())
                {
                    case "href": href = WebUtility.HtmlDecode(value); break;
                    case "sizes":
                        size = value.Split([' ', 'x', 'X']).Select(n => int.TryParse(n, out var side) ? side : 0).Max();
                        break;
                    default:
                        var kinds = value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                        touch = kinds.Any(rel => rel is "apple-touch-icon" or "apple-touch-icon-precomposed");
                        icon = touch || kinds.Contains("icon");
                        break;
                }
            }
            if (icon && !string.IsNullOrWhiteSpace(href) && Uri.TryCreate(root, href, out var url)
                && SameSite(root, url) && !url.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                yield return (url, touch, size);
        }
    }

    [GeneratedRegex(@"<link\s[^>]*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Link();

    [GeneratedRegex("""\s(href|rel|sizes)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s>]+))""", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    public static async Task<PixelImage?> Download(string host, CancellationToken token)
    {
        if (!CanFetch(host)) return null;
        var root = new Uri($"https://{host}/");
        var standard = new Uri(root, "favicon.ico");
        var best = await Image(standard, token);
        if (best?.Width >= Sharp) return best;
        IEnumerable<Uri> links = await Read(root, 2_000_000, token) is { } page
            ? Links(page.Url, Encoding.UTF8.GetString(page.Data)).Where(url => url != standard).Distinct().Take(4) : [];
        // Phones look for this one even when the page does not name it.
        foreach (var url in links.Append(new Uri(root, "apple-touch-icon.png")))
        {
            if (await Image(url, token) is not { } image || image.Width <= (best?.Width ?? 0)) continue;
            best = image;
            if (best.Width >= Sharp) break;
        }
        return best;
    }

    static async Task<PixelImage?> Image(Uri url, CancellationToken token)
    {
        if (await Read(url, 2_000_000, token) is not { } file) return null;
        using var stream = new SKMemoryStream(file.Data);
        using var codec = SKCodec.Create(stream);
        if (codec is null || codec.Info.Width is < 8 or > 1024 || codec.Info.Height is < 8 or > 1024) return null;
        return Upright.Read(codec, null);
    }

    static async Task<(Uri Url, byte[] Data)?> Read(Uri url, int limit, CancellationToken token)
    {
        try
        {
            for (var hop = 0; hop < 4; hop++)
            {
                using var response = await web.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
                if ((int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location
                    && Uri.TryCreate(url, location, out var next) && SameSite(url, next))
                {
                    url = next;
                    continue;
                }
                if (!response.IsSuccessStatusCode) return null;
                await using var stream = await response.Content.ReadAsStreamAsync(token);
                var size = (int)Math.Min(response.Content.Headers.ContentLength ?? limit, limit);
                if (size == 0) return null;
                var data = new byte[size];
                var read = await stream.ReadAtLeastAsync(data, size, throwOnEndOfStream: false, token);
                return (url, read == size ? data : data[..read]);
            }
        }
        catch (Exception e) when (e is IOException or HttpRequestException or UriFormatException) { }
        return null;
    }
}
