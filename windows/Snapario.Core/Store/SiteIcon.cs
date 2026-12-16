using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Snapario.Core;

/// <summary>Fetches a site's own public icon. Never sends the captured URL, browser cookies or a referrer.</summary>
public static partial class SiteIcon
{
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

    /// <summary>Some pages list an SVG first and a usable PNG later.</summary>
    internal static IEnumerable<Uri> Links(Uri root, string html)
    {
        foreach (Match tag in Link().Matches(html))
        {
            var icon = false;
            string? href = null;
            foreach (Match attribute in Attribute().Matches(tag.Value))
            {
                var value = attribute.Groups["value"].Value;
                if (attribute.Groups[1].Value.Equals("href", StringComparison.OrdinalIgnoreCase)) href = WebUtility.HtmlDecode(value);
                else icon = value.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                    .Any(rel => rel is "icon" or "apple-touch-icon" or "apple-touch-icon-precomposed");
            }
            if (icon && !string.IsNullOrWhiteSpace(href) && Uri.TryCreate(root, href, out var url)
                && SameSite(root, url) && !url.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
                yield return url;
        }
    }

    [GeneratedRegex(@"<link\s[^>]*>", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex Link();

    [GeneratedRegex("""\s(href|rel)\s*=\s*(?:"(?<value>[^"]*)"|'(?<value>[^']*)'|(?<value>[^\s>]+))""", RegexOptions.IgnoreCase)]
    private static partial Regex Attribute();

    public static async Task<PixelImage?> Download(string host, CancellationToken token)
    {
        if (!CanFetch(host)) return null;
        var root = new Uri($"https://{host}/");
        var standard = new Uri(root, "favicon.ico");
        if (await Image(standard, token) is { } icon) return icon;
        if (await Read(root, 200_000, token) is not { } page) return null;
        foreach (var url in Links(page.Url, Encoding.UTF8.GetString(page.Data)).Where(url => url != standard).Distinct().Take(4))
            if (await Image(url, token) is { } image) return image;
        return null;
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
