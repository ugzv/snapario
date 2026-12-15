namespace Snapario.Core;

public static class Avatar
{
    /// <summary>How far to the right of a name its picture may sit on the same row, in picture widths.</summary>
    public const double RowReach = 4;

    /// <summary>
    /// True when this profile picture belongs to the name in <paramref name="name"/>: the name is level
    /// with it and starts just to its right, as in a feed or a chat, or ends some way to
    /// its left, as in an account menu with the picture at the far end of the row, or the
    /// name sits right under it, as on a profile page. Both rects are in pixels from the
    /// picture's top left.
    /// </summary>
    public static bool IsAvatar(this Rect picture, Rect name)
    {
        var level = name.MidY >= picture.MinY && name.MidY <= picture.MaxY;
        var after = name.MinX >= picture.MaxX && name.MinX - picture.MaxX <= picture.Width;
        var before = name.MaxX <= picture.MinX && picture.MinX - name.MaxX <= picture.Width * RowReach;
        var under = name.MinY >= picture.MaxY && name.MinY - picture.MaxY <= picture.Height / 2
            && name.MinX <= picture.MaxX && name.MaxX >= picture.MinX;
        return level && (after || before) || under;
    }
}
