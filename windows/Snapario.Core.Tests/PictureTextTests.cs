namespace Snapario.Core.Tests;

public class PictureTextTests
{
    [Fact]
    public void TextWrapsAtSpacesToTheWidthAndLongWordsAreCut()
    {
        using var font = Fonts.System(20);
        var one = TextBox.Width("hello world", font);
        Assert.Equal(["hello world"], TextBox.Wrap("hello world", font, one + 1));
        Assert.Equal(["hello", "world"], TextBox.Wrap("hello world", font, one - 1));
        Assert.Equal(["a", "b"], TextBox.Wrap("a\nb", font, 1000));
        var cut = TextBox.Wrap(new string('w', 40), font, 100);
        Assert.True(cut.Count > 2 && cut.All(l => TextBox.Width(l, font) <= 100 + 1));
        Assert.Equal(new string('w', 40), string.Concat(cut));
        // However narrow, every character still gets a line.
        Assert.Equal("abc", string.Concat(TextBox.Wrap("abc", font, 1)));
    }

    [Fact]
    public void MeasuredTextIsAsWideAsItsWidestLineAndAsTallAsItsLines()
    {
        using var font = Fonts.System(20);
        var one = TextBox.Measure("hello", font, 1000);
        var two = TextBox.Measure("hello\nhello", font, 1000);
        Assert.Equal(one.Width, two.Width);
        Assert.Equal(one.Height * 2, two.Height, 6);
        Assert.Equal(0, TextBox.Measure("", font, 100).Width);
    }

    [Fact]
    public void ALongLineIsCutShortWithAnEllipsisToFitAndAShortOneIsLeftAlone()
    {
        using var font = Fonts.System(20);
        var text = "marigold.test and a great deal more besides";
        var cut = TextBox.Truncated(text, font, 150);
        Assert.EndsWith("…", cut);
        Assert.True(TextBox.Width(cut, font) <= 150);
        Assert.StartsWith("marigold", cut);
        Assert.Equal("short", TextBox.Truncated("short", font, 150));
        Assert.Equal("…", TextBox.Truncated(text, font, 1));
    }
}
