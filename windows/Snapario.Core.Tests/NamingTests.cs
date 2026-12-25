namespace Snapario.Core.Tests;

public class NamingTests
{
    static readonly string[] Account = ["jdoe", "Jane Doe"];

    /// Prevents a file going out named after an app's state, such as "✳ build" or
    /// "3 unread messages", or losing the words that do say what the window shows.
    [Theory(DisplayName = "A title loses what only says the app's state")]
    [InlineData("✳ build-server", "Warp", "build-server")]
    [InlineData("◐ build-server", "Warp", "build-server")]
    [InlineData("🤖 Next Models", "Dia", "Next Models")]
    [InlineData("(15) Inbox · mail.example.com", "Dia", "Inbox · mail.example.com")]
    [InlineData("3 unread messages - Ana K. - Team.chat - design", "Rocket.Chat", "Ana K. - Team.chat - design")]
    [InlineData("1 unread message - Team.chat", "Rocket.Chat", "Team.chat")]
    [InlineData("jdoe — -zsh — 80×24", "Terminal", "Terminal")]
    [InlineData("Slack | #general | Acme", "Slack", "#general | Acme")]
    [InlineData("Pricing – Stripe - Google Chrome", "Google Chrome", "Pricing – Stripe")]
    [InlineData("Claude", "Claude", "Claude")]
    // Kept as they are: a project title, a phone number, a channel.
    [InlineData("main.swift — snapario", "Xcode", "main.swift — snapario")]
    [InlineData("+386 41 123 456", "Messages", "+386 41 123 456")]
    [InlineData("#general", "Slack", "#general")]
    public void CleanedTitle(string title, string app, string expected) =>
        Assert.Equal(expected, Naming.Cleaned(title, app, Account));

    /// Prevents a window with no title being called after its app, which would stop the model
    /// being asked, and a page's cut title winning over the full one the browser gives.
    [Fact]
    public void CaptureTitleIsCleanedAfterTheTabFillsItIn()
    {
        Assert.Null(ShelfItem.CaptureTitle(null, null, "Claude"));
        Assert.Null(ShelfItem.CaptureTitle("  ", null, "Claude"));
        Assert.Equal("Search Used Cars Across Europe",
            ShelfItem.CaptureTitle("(3) Search Used Cars…", "(3) Search Used Cars Across Europe", "Dia"));
    }

    /// Prevents the model being skipped for a title that names only the app or was cut short,
    /// and being asked about one that already says what the window shows.
    [Fact]
    public void TitlesThatSayLittle()
    {
        foreach (var title in new string?[] { null, "", "  ", "Claude", "claude", "Search Used Cars Across…", "Checking..." })
            Assert.True(Naming.SaysLittle(title, "Claude"), title ?? "null");
        foreach (var title in new[] { "Improve search", "Claude pricing chat" })
            Assert.False(Naming.SaysLittle(title, "Claude"), title);
    }

    /// Prevents a file name a PC, a chat or Explorer refuses or hides, or one that ends in half a
    /// word because the window cut its title short.
    [Theory(DisplayName = "A title becomes a file name any disk takes")]
    [InlineData("Pricing: Top-ups and Plans | Find.auto", "Pricing - Top-ups and Plans - Find.auto")]
    [InlineData("Home / X", "Home - X")]
    [InlineData("Bazzly – Get Customers F…", "Bazzly – Get Customers")]
    [InlineData("BMW X5 sport -…", "BMW X5 sport")]
    [InlineData("Superlongword…", "Superlongword")]
    [InlineData("a/b\\c*d?e\"f<g>h", "a b c d e f g h")]
    [InlineData(".hidden", "hidden")]
    [InlineData("line one\nline two", "line one line two")]
    public void FileName(string title, string expected) => Assert.Equal(expected, Naming.FileName(title));

    [Fact]
    public void LongTitlesAreCutBetweenWordsAndEmptyOnesGiveNoName()
    {
        var title = "Comprehensive website audit covering performance, security, search and usability | Inteldo";
        var name = Naming.FileName(title)!;
        Assert.True(SwiftSupport.Count(name) <= Naming.MaxLength);
        Assert.True(title.StartsWith(name, StringComparison.Ordinal) && title[name.Length] == ' ', name);
        Assert.Equal(Naming.MaxLength, SwiftSupport.Count(Naming.FileName(new string('x', 90))!));
        Assert.Null(Naming.FileName("  "));
        Assert.Null(Naming.FileName("…"));
    }

    /// Prevents two items going out under one name, which makes Explorer ask to replace a file,
    /// and an item being numbered again each time its name is worked out.
    [Fact]
    public void NumbersTellSameNamesApart()
    {
        Assert.Equal("New", Naming.Unused("New", new HashSet<string>()));
        Assert.Equal("Claude 3", Naming.Unused("Claude", new HashSet<string> { "claude", "claude 2" }));
        Assert.True(Naming.IsNumbered("Claude 3", "Claude"));
        Assert.True(Naming.IsNumbered("Claude", "Claude"));
        Assert.False(Naming.IsNumbered("Claude pricing", "Claude"));
        Assert.False(Naming.IsNumbered("Claude 3b", "Claude"));
    }

    /// Prevents a picture getting the site of the tab switched to right after it was taken.
    [Theory]
    [InlineData("(2) Inbox – Mail", "(3) Inbox – Mail", true)]
    [InlineData("Song", "▶ Song – Player", true)]
    [InlineData(null, null, true)]
    [InlineData("Pricing – Acme", "Accounts – Bank", false)]
    [InlineData("Pricing – Acme", null, false)]
    [InlineData("Fox news", "X", false)]
    public void ATitleTellsASwitchedTab(string? before, string? after, bool same)
    {
        Assert.Equal(same, Naming.IsSamePage(before, after));
        Assert.Equal(same, Naming.IsSamePage(after, before));
    }
}
