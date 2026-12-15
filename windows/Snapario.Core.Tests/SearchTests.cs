namespace Snapario.Core.Tests;

public class SearchTests
{
    static ShelfItem Capture(bool hidden, bool address = true)
    {
        var item = new ShelfItem("/tmp/Salary review.png", ShelfItem.Kinds.Image, ShelfItem.Sources.Snapario,
            DateTimeOffset.FromUnixTimeSeconds(0), sourceApp: "Dia");
        item.Title = "Salary review";
        item.SourceHost = "github.com";
        item.PageURL = address ? "https://github.com/acme/web/pull/7" : null;
        item.Guarded = hidden ? true : null;
        return item;
    }

    /// Prevents a search missing what it should find, or answering by words that are kept in,
    /// which would tell an agent what a hidden capture's title says.
    [Theory(DisplayName = "A search looks only through what could go out")]
    [InlineData("github", false, true)]
    [InlineData("PULL web", false, true)]
    [InlineData("salary", false, true)]
    [InlineData("", false, true)]
    [InlineData("github gitlab", false, false)]
    [InlineData("github", true, true)]
    [InlineData("dia", true, true)]
    [InlineData("salary", true, false)]
    [InlineData("pull", true, false)]
    public void Search(string query, bool hidden, bool found)
    {
        Assert.Equal(found, Capture(hidden).Matches(query));
    }

    /// Prevents a site being unfindable when no page address was read for the capture.
    [Fact]
    public void FindsTheSiteWithoutAPageAddress()
    {
        Assert.True(Capture(hidden: false, address: false).Matches("github.com"));
    }
}
