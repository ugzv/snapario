namespace Snapario.Core;

/// <summary>A thing found on a picture of a screen, in points from its top left.</summary>
public record struct ScreenBox(Rect Rect, ScreenBox.Kinds Kind)
{
    public enum Kinds
    {
        /// <summary>A flat part with edges of its own: a window, a panel, a card, a button, a field.</summary>
        Surface,
        /// <summary>A cluster of detail: a line of text, a paragraph, an icon.</summary>
        Content,
        /// <summary>Writing set apart from its neighbours by a change of ink or a divider.</summary>
        Label,
        /// <summary>A photo or another picture, which is one thing however much is in it.</summary>
        Picture,
        /// <summary>Things that belong together by the space around them, such as a photo with its caption.</summary>
        Group,
    }

    internal readonly bool IsDetail => Kind is Kinds.Content or Kinds.Label;

    /// <summary>The measured corner in screen points. Null means the outline was uncertain.</summary>
    public double? CornerRadius { get; set; }
    /// <summary>The blank round a whole paragraph or line that was read. Null for anything else.</summary>
    public double? Room { get; set; }
    /// <summary>
    /// Whether detail is writing, once the picture was read: words are, an icon or a drawing is
    /// not. Null while only its shape is known.
    /// </summary>
    public bool? IsWriting { get; set; }
    /// <summary>Whether its sides were measured to the pixel, and are not only near the thing.</summary>
    public bool IsExact { get; set; }

    public readonly ScreenBox Offset(double dx, double dy) => this with { Rect = Rect.Offset(dx, dy) };

    internal readonly bool Contains(Point point)
    {
        if (!Rect.Contains(point)) return false;
        if (CornerRadius is not double r || r <= 0) return true;
        var dx = Math.Max(0, Math.Abs(point.X - Rect.MidX) - (Rect.Width / 2 - r));
        var dy = Math.Max(0, Math.Abs(point.Y - Rect.MidY) - (Rect.Height / 2 - r));
        return dx * dx + dy * dy <= r * r;
    }
}
