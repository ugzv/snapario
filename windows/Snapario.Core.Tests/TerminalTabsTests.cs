namespace Snapario.Core.Tests;

public class TerminalTabsTests
{
    static TerminalTab Tab(string? folder, double input, double? output = null, bool hears = true) =>
        new(folder, DateTimeOffset.FromUnixTimeMilliseconds((long)(-input * 1000)),
            DateTimeOffset.FromUnixTimeMilliseconds((long)(-(output ?? input) * 1000)), hears);

    public static TheoryData<string, TerminalTab[], string?[]> Cases => new()
    {
        { "the last one used, though others print", [Tab("a", 1), Tab("b", 40, 0)], ["a"] },
        { "a switch just now reaches both", [Tab("a", 1), Tab("b", 1.3)], ["a", "b"] },
        { "a server that printed since", [Tab("a", 1), Tab("b", 4000, 5, hears: false)], ["a", "b"] },
        { "a shell used a minute ago", [Tab("a", 1), Tab("b", 60, hears: false)], ["a", "b"] },
        { "a shell left alone for an hour", [Tab("a", 1, hears: false), Tab("b", 3600, hears: false)], ["a"] },
        { "another machine counts as a tab", [Tab("a", 60), Tab(null, 1)], [null] },
        { "no tabs", [], [] },
    };

    /// Prevents a capture of one tab being filed under the project of another. Times are in
    /// seconds before the capture.
    [Theory(DisplayName = "Only a tab that cannot be in front is ruled out")]
    [MemberData(nameof(Cases))]
    public void TabsThatMayBeInFront(string _, TerminalTab[] tabs, string?[] expected)
    {
        Assert.Equal(expected, tabs.MaybeInFront().Select(t => t.Folder));
    }
}
