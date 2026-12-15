using System.Security.Cryptography;
using System.Text;
using Snapario.Core;
using Snapario.Platform;

namespace Snapario.Capture;

/// <summary>
/// What corrections of a pick teach the next one. Only a choice that was corrected and accepted
/// counts, and it is kept under a digest of the app and site, never as text or coordinates.
/// </summary>
static class SelectionLearning
{
    const string Key = "selectionCorrections";
    static PickHistory history = Setting.Get<PickHistory>(Key);

    public static bool HasCorrections => !history.IsEmpty;
    public static bool Active => Setting.On(Setting.LearnPicks);

    public static void Reset()
    {
        history = new PickHistory();
        Setting.Set<string>(Key, null);
    }

    static string Digest(string value) => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static void Learn(PickHistory.Choice choice, ShelfItem item)
    {
        if (!Active || item.KeepsWordsIn || item.SourceBundleID is not string app) return;
        var site = item.SourceHost?.ToLowerInvariant();
        if (BrowserPage.IsOne(app) && site is null) return;
        history.Learn(choice, Digest(app) + ":" + Digest(site ?? ""));
        Setting.Set(Key, history);
    }

    public static int? Preferred(IReadOnlyList<ScreenBox> levels, string? source) =>
        Active && source is not null ? history.Preferred(levels, source) : null;

    /// <summary>
    /// Query only a browser that already supplied a site for accepted corrections. No background
    /// tab scanning and no app-wide fallback for a missing host.
    /// </summary>
    public static async Task<string?> Scope(uint processId)
    {
        if (!Active || history.IsEmpty || Native.ProcessPath(processId) is not string path) return null;
        var app = Path.GetFileName(path).ToLowerInvariant();
        var prefix = Digest(app) + ":";
        if (!history.HasSource(prefix)) return null;
        if (!BrowserPage.IsOne(app)) return prefix + Digest("");
        var window = WindowProbe.AppWindows().FirstOrDefault(w => w.ProcessId == processId && w.IsOrdinary);
        if (window is null) return null;
        var site = (await BrowserPage.Page(window.Handle, app, includeTitle: false))?.Url.SiteName();
        return site is null ? null : prefix + Digest(site.ToLowerInvariant());
    }
}
