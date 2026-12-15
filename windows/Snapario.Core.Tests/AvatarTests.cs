namespace Snapario.Core.Tests;

public class AvatarTests
{
    /// <summary>An 80-pixel avatar at (100, 100), in pixels from the picture's top left.</summary>
    static readonly Rect Picture = new(100, 100, 80, 80);

    public static TheoryData<string, Rect, bool> Cases => new()
    {
        { "name right beside it", new Rect(200, 105, 240, 30), true },
        { "handle on the second line beside it", new Rect(200, 145, 200, 28), true },
        { "name under it, as on a profile page", new Rect(90, 200, 220, 34), true },
        { "name far to the right", new Rect(420, 110, 200, 30), false },
        { "name on the same row to its left, as in an account menu", new Rect(-260, 110, 90, 30), true },
        { "name far to its left", new Rect(-500, 110, 90, 30), false },
        { "name in the next row", new Rect(200, 260, 200, 30), false },
    };

    /// Prevents a face that only happens to be in the picture from being wiped out, and the
    /// profile picture beside a hidden name from staying visible.
    [Theory]
    [MemberData(nameof(Cases))]
    public void AvatarBelongsToName(string what, Rect name, bool belongs)
    {
        Assert.True(Picture.IsAvatar(name) == belongs, what);
    }
}
