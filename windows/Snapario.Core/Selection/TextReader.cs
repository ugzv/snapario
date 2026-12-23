namespace Snapario.Core;

/// <summary>
/// Reads the writing on a picture and says where each word is. The Mac app uses Vision for this;
/// the Windows app fills <see cref="Reading.Reader"/> with Windows.Media.Ocr. Only the places of the
/// words are used, never what they say beyond how many letters they have and how they start and end.
/// </summary>
public interface ITextReader
{
    /// <summary>
    /// The lines of writing found on the picture, each with its words from left to right. Throws
    /// when it could not read: no lines means there is no writing, and the picture then counts as
    /// checked for private details.
    /// </summary>
    IReadOnlyList<TextLine> Read(PixelImage image);
}

/// <summary>One line of writing as the reader saw it.</summary>
public record TextLine(IReadOnlyList<TextWord> Words);

/// <summary>One word, with its box in shares of the picture counted from the top left.</summary>
public record TextWord(string Text, Rect Box);
