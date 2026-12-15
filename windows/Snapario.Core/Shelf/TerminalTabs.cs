namespace Snapario.Core;

/// <summary>One open tab of a terminal, or of an app with terminals in it.</summary>
public record struct TerminalTab
{
    /// <summary>The folder the program in it works in. Null when the tab shows another machine.</summary>
    public string? Folder { get; set; }
    /// <summary>When it last took a key or was told that it came to the front or left it.</summary>
    public DateTimeOffset LastInput { get; set; }
    /// <summary>When something was last printed in it.</summary>
    public DateTimeOffset LastOutput { get; set; }
    /// <summary>
    /// True for a program that fills its tab, such as an editor or an agent. Terminals tell
    /// those when their tab comes to the front. A shell or a running server is not told, so
    /// it can be in front with nothing to show for it.
    /// </summary>
    public bool HearsFocus { get; set; }

    public TerminalTab(string? folder, DateTimeOffset lastInput, DateTimeOffset lastOutput, bool hearsFocus)
    {
        Folder = folder;
        LastInput = lastInput;
        LastOutput = lastOutput;
        HearsFocus = hearsFocus;
    }
}

public static class TerminalTabs
{
    /// <summary>
    /// The tabs that may be the one in front. A terminal does not say which it is, but the
    /// one in front is the last to have taken input, apart from two doubts. Switching tabs
    /// reaches the old one and the new one in either order, up to a third of a second apart.
    /// And a tab that does not hear of it may have been switched to since, which is only
    /// likely while it is in use.
    /// </summary>
    public static List<TerminalTab> MaybeInFront(this IReadOnlyList<TerminalTab> tabs)
    {
        if (SwiftSupport.FirstMax(tabs, (a, b) => a.LastInput < b.LastInput) is not int at) return [];
        var latest = tabs[at];
        return tabs.Where(tab =>
        {
            var quiet = (latest.LastInput - (tab.LastInput > tab.LastOutput ? tab.LastInput : tab.LastOutput)).TotalSeconds;
            return (latest.LastInput - tab.LastInput).TotalSeconds < 0.5 || (!tab.HearsFocus && quiet < 600);
        }).ToList();
    }
}
