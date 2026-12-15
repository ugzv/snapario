namespace Snapario.Core.Tests;

/// <summary>Projects and paths when the person's folders are "C:\Users\ana\Dev" and not "/Users/ana/Dev".</summary>
public class ProjectsWindowsTests
{
    static readonly Project[] Windows =
    [
        new("snapario", @"C:\Users\ana\Dev\snapario", ["github.com/ugzv/snapario"]),
        new("loop", @"C:\Users\ana\Dev\loop", distinctive: false),
        new("harbour", @"D:\Work\clients\harbour"),
        new("park.auto", @"C:\Users\ana\source\repos\park.auto"),
    ];

    [Theory]
    [InlineData(@"C:\Users\ana", true)]
    [InlineData("c:/Users/ana", true)]
    [InlineData(@"C:", true)]
    [InlineData(@"\\server\share\x", true)]
    [InlineData("/Users/ana", false)]
    [InlineData("relative/path", false)]
    [InlineData("C:file", false)]
    public void AWindowsPathIsToldByItsDriveOrShare(string path, bool windows)
    {
        Assert.Equal(windows, PathText.IsWindowsStyle(path));
    }

    [Fact]
    public void PathsAreComparedByPlaceNotBySpelling()
    {
        Assert.True(PathText.Same(@"C:\Users\Ana\Dev\", "c:/users/ana/dev"));
        Assert.False(PathText.Same("/Users/Ana", "/users/ana"));
        Assert.True(PathText.Same(@"C:\", "C:/"));
        Assert.True(PathText.IsInside(@"C:\Users\ana\Dev\snapario\src", @"c:/users/ana/dev"));
        Assert.True(PathText.IsInside(@"C:\Users\ana\Dev", @"C:\Users\ana\Dev"));
        Assert.False(PathText.IsInside(@"C:\Users\ana\Dev2", @"C:\Users\ana\Dev"));
        Assert.False(PathText.IsInside(@"D:\Users\ana\Dev", @"C:\Users\ana\Dev"));
    }

    [Theory]
    [InlineData(@"C:\Users\ana\Dev\snapario", @"C:\Users\ana\Dev")]
    [InlineData(@"C:\Users\ana\Dev\snapario\", @"C:\Users\ana\Dev")]
    [InlineData(@"C:\Users", @"C:\")]
    [InlineData(@"C:\", @"C:\")]
    [InlineData("/Users/ana/Dev", "/Users/ana")]
    [InlineData("/Users", "/")]
    [InlineData("/", "/")]
    public void TheFolderAPathIsIn(string path, string parent)
    {
        Assert.Equal(parent, PathText.Parent(path));
    }

    [Fact]
    public void NamesAndPartsOfAPathWorkWithEitherSeparator()
    {
        Assert.Equal("snapario", PathText.Name(@"C:\Users\ana\Dev\snapario\"));
        Assert.Equal(new[] { "C:", "Users", "ana", "Dev" }, PathText.Parts(@"C:\Users/ana\Dev"));
        Assert.Equal(@"C:\Users\ana\Dev", PathText.Combine(@"C:\Users\ana", "Dev"));
        Assert.Equal("/Users/ana/Dev", PathText.Combine("/Users/ana/", "Dev"));
        Assert.Equal(@"C:\Dev", PathText.Normalize("C:/Dev/"));
    }

    [Fact]
    public void AFolderBelongsToTheProjectItIsInWhateverTheCaseAndSlash()
    {
        Assert.Equal("snapario", Windows.ProjectContaining(@"C:\Users\ana\Dev\snapario"));
        Assert.Equal("snapario", Windows.ProjectContaining(@"c:/USERS/ana/dev/snapario/src/deep"));
        Assert.Equal("harbour", Windows.ProjectContaining(@"D:\Work\clients\harbour\web"));
        Assert.Equal("park.auto", Windows.ProjectContaining(@"C:\Users\ana\source\repos\park.auto\"));
        Assert.Null(Windows.ProjectContaining(@"C:\Users\ana\Dev\snapario-extra"));
        Assert.Null(Windows.ProjectContaining(@"C:\Users\ana\Dev"));
        Assert.Null(Windows.ProjectContaining(@"E:\Dev\snapario"));
    }

    [Theory]
    [InlineData(@"PS C:\Users\ana\Dev\snapario> git status", "snapario")]
    [InlineData(@"C:\Users\ana\Dev\snapario\src>", "snapario")]
    [InlineData(@"PS C:\Users\ana\Dev\loop> npm test", "loop")]
    [InlineData(@"~\Dev\loop\api", "loop")]
    [InlineData("~/Dev/loop/api", "loop")]
    [InlineData(@"D:\Work\clients\harbour\web", "harbour")]
    [InlineData("d:/work/clients/harbour", "harbour")]
    [InlineData(@"C:\Users\ana\source\repos\park.auto\Program.cs", "park.auto")]
    // The same project seen from another account's folder is still that project's.
    [InlineData(@"C:\Users\bob\Dev\snapario>", "snapario")]
    [InlineData(@"C:\Users\ana\Dev\other", null)]
    public void ThePathInATerminalsTextNamesItsProject(string text, string? expected)
    {
        var found = Windows.FindProjectIn(text);
        Assert.Equal(expected, found?.Name);
        // A path counts for more than a mention of the name.
        if (expected is not null) Assert.Equal(ProjectEvidence.Text, found!.Value.From);
    }

    [Theory]
    [InlineData(@"C:\Temp\snapario", "snapario")]
    [InlineData(@"E:\Work\clients\harbour", "harbour")]
    public void APathElsewhereIsOnlyAMentionOfTheName(string text, string name)
    {
        Assert.Equal((name, ProjectEvidence.Mention), Windows.FindProjectIn(text));
    }

    [Fact]
    public void APathInAWindowTitleNamesItsProjectOnlyOutsideAWebPage()
    {
        var none = new Dictionary<string, string>();
        Assert.Equal("loop", Windows.FindProject(null, null, @"ana@PC: C:\Users\ana\Dev\loop\api", none));
        Assert.Equal("loop", Windows.FindProject(null, null, @"Windows PowerShell - ~\Dev\loop", none));
        Assert.Null(Windows.FindProject(null, "example.org", @"cd ~\Dev\loop", none));
    }

    [Fact]
    public void ThePathsAMacProjectIsFoundByStillWorkNextToWindowsOnes()
    {
        var both = new[] { new Project("snapario", "/Users/ana/Dev/snapario"), new Project("harbour", @"D:\Work\clients\harbour") };
        Assert.Equal("snapario", both.FindProjectIn("ana@mac ~/Dev/snapario %")?.Name);
        Assert.Equal("snapario", both.FindProjectIn("/Users/ana/Dev/snapario")?.Name);
        Assert.Equal("harbour", both.FindProjectIn(@"PS D:\Work\clients\harbour>")?.Name);
    }

    [Fact]
    public void AFileNameIsTakenFromAWindowsPath()
    {
        var item = new ShelfItem(@"C:\Users\ana\Downloads\report.final.pdf", ShelfItem.Kinds.File, ShelfItem.Sources.Downloads, DateTimeOffset.Now);
        Assert.Equal("report.final.pdf", item.DisplayName);
        Assert.Equal("report.final", item.OutgoingName);
    }
}
