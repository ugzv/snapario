namespace Snapario.Core;

/// <summary>What something on the screen is, in a word, judged by how it was seen and its size.</summary>
public enum Thing { Text, Icon, Image, Button, Bar, Card, Group }

public static class Things
{
    /// <summary>What a box is called. The names of <see cref="Thing"/> are the words shown to people.</summary>
    public static Thing Of(ScreenBox box)
    {
        var size = box.Rect.Size;
        var small = Math.Max(size.Width, size.Height) <= 48;
        switch (box.Kind)
        {
            case ScreenBox.Kinds.Picture: return small ? Thing.Icon : Thing.Image;
            case ScreenBox.Kinds.Surface: return size.Height > 60 ? Thing.Card : size.Width <= 480 ? Thing.Button : Thing.Bar;
            case ScreenBox.Kinds.Group: return Thing.Group;
            default:
                if (box.IsWriting == true) return Thing.Text;
                // A long low strip that could not be read is still more likely a line of writing.
                if (box.IsWriting == false)
                    return small ? Thing.Icon : size.Height <= 28 && size.Width >= size.Height * 3 ? Thing.Text : Thing.Image;
                // Not read yet. Writing is wider than it is high, even a single short word.
                var square = Math.Max(size.Width, size.Height) <= 1.35 * Math.Min(size.Width, size.Height);
                return small && square && size.Height >= 12 ? Thing.Icon : Thing.Text;
        }
    }
}
