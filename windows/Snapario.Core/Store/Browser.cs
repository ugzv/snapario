namespace Snapario.Core;

/// <summary>The browsers Snapario can ask for the address of the page they show.</summary>
public static class Browser
{
    /// <summary>
    /// Programs are named by their file in lower case, such as "chrome.exe": Windows' bundle
    /// identifier. The Mac's identifiers are kept too, so a shelf copied from a Mac still knows them.
    /// </summary>
    static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome.exe", "msedge.exe", "brave.exe", "vivaldi.exe", "opera.exe", "arc.exe", "firefox.exe", "dia.exe",
        "company.thebrowser.dia", "company.thebrowser.Browser", "com.google.Chrome", "com.brave.Browser",
        "com.microsoft.edgemac", "com.vivaldi.Vivaldi", "com.apple.Safari", "com.apple.SafariTechnologyPreview",
    };

    /// <summary>True for an app whose pages can be asked about.</summary>
    public static bool IsOne(string? appId) => appId is not null && Known.Contains(appId);
}
