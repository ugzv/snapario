namespace Snapario.Core;

public static class Site
{
    /// <summary>The host of an address without a leading "www.", which is what a site is called here.</summary>
    public static string? SiteName(this Uri url)
    {
        var host = HostName(url);
        if (host is null || host.Length == 0) return null;
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    /// <summary>The host of an address, without the brackets round a numeric IPv6 one.</summary>
    public static string? HostName(this Uri url)
    {
        if (!url.IsAbsoluteUri) return null;
        var host = url.Host;
        return host.Length == 0 ? null : host.Trim('[', ']');
    }

    /// <summary>The port of an address when it names one that is not the scheme's own.</summary>
    public static int? ExplicitPort(this Uri url) => url.IsAbsoluteUri && !url.IsDefaultPort ? url.Port : null;
}
