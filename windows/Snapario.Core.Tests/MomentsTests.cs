namespace Snapario.Core.Tests;

public class MomentsTests
{
    /// Samples that are the same picture share a letter.
    [Theory]
    // Prevents: a still screen giving a pile of copies of one picture.
    [InlineData("aaaaaa", 8, new[] { 0, 5 })]
    // Prevents: a change missed, or the same state shown twice.
    [InlineData("aabbbccc", 8, new[] { 0, 2, 5, 7 })]
    // Prevents: a long recording flooding an agent, or losing its first or last moment.
    [InlineData("abcdefghij", 4, new[] { 0, 3, 6, 9 })]
    // Prevents: a one-frame recording giving nothing, or the same frame twice.
    [InlineData("a", 8, new[] { 0 })]
    [InlineData("", 8, new int[0])]
    public void Stills(string samples, int most, int[] expected)
    {
        var frames = samples.ToCharArray();
        Assert.Equal(expected, Moments.WorthShowing(frames.Length, most, (a, b) => frames[a] != frames[b]));
    }
}
