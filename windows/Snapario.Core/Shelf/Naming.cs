using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Snapario.Core;

/// <summary>
/// What a capture is called, and the file name it goes out under.
///
/// A window's title is the first guess, without the parts that only say how the app is
/// doing: an unread count, a spinner, the window's size or whose account it is. What is left
/// can still say little, such as the app's own name. Only then is the picture worth a model's
/// look.
/// </summary>
public static partial class Naming
{
    /// <summary>The longest file name made from a title, without its extension.</summary>
    public const int MaxLength = 60;

    /// <summary>The names the PC's user goes by, which tell nothing about what a window shows.</summary>
    public static string[] Account => [Environment.UserName, PrivateDetails.FullUserName ?? Environment.UserName];

    /// <summary>
    /// A window or page title without what only says the app's state: marks in front such
    /// as "✳" or "(15)", and parts that are just the app's name, an account, a login shell, an
    /// unread count or the window's size. The app's name when nothing else is left.
    /// </summary>
    public static string? Cleaned(string? title, string? app, string[]? account = null)
    {
        if (title is null) return null;
        var text = string.Join(" ", SwiftSupport.SplitWhere(title, char.IsWhiteSpace));
        var before = "";
        while (text != before)
        {
            before = text;
            text = DropMarks(text);
            if (UnreadCount().Match(text) is { Success: true } count) text = text[count.Length..];
        }
        var noise = new[] { app }.Concat(account ?? Account).Where(n => n is not null).Select(n => n!.ToLowerInvariant())
            .Where(n => n.Length != 0).ToHashSet();
        var kept = new StringBuilder();
        var start = 0;
        var separators = Separator().Matches(text).Select(m => (m.Index, m.Length)).Append((text.Length, 0));
        foreach (var (index, length) in separators)
        {
            var part = text[start..index];
            if (!noise.Contains(part.ToLowerInvariant()) && !IsState(part))
            {
                if (kept.Length != 0 && start > 0) kept.Append(text[(start - 3)..start]);
                kept.Append(part);
            }
            start = index + length;
        }
        return kept.Length == 0 ? (string.IsNullOrEmpty(app) ? null : app) : kept.ToString();
    }

    /// <summary>
    /// True when a window's titles, read moments apart, are of one page. The same page may count
    /// something in its title or add a word to it; another page has another one.
    /// </summary>
    public static bool IsSamePage(string? before, string? after)
    {
        static string Words(string? title) =>
            " " + string.Join(' ', new string((title ?? "").ToLowerInvariant().Select(c => char.IsLetter(c) ? c : ' ').ToArray())
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)) + " ";
        string one = Words(before), two = Words(after), none = Words(null);
        return one == two || (one != none && two != none && (one.Contains(two, StringComparison.Ordinal) || two.Contains(one, StringComparison.Ordinal)));
    }

    /// <summary>
    /// True when a title gives no more than the app does: none, the app's name alone, or one
    /// cut short.
    /// </summary>
    public static bool SaysLittle(string? title, string? app)
    {
        if (title is null || SwiftSupport.TrimBlanks(title) is not { Length: > 0 } trimmed) return true;
        if (app is not null && SwiftSupport.EqualsIgnoringCase(trimmed, app)) return true;
        return trimmed.EndsWith('…') || trimmed.EndsWith("...", StringComparison.Ordinal);
    }

    /// <summary>
    /// A title as a file name that a Mac, a PC and a chat all take: one line, none of the
    /// marks a disk refuses, at most <see cref="MaxLength"/> characters, cut between words.
    /// </summary>
    public static string? FileName(string title)
    {
        var text = string.Join(" ", SwiftSupport.SplitWhere(title, char.IsWhiteSpace));
        // A separator stays one: "Pricing | Find.auto", "Home / X", "Snapario: the shelf".
        text = TitleSeparator().Replace(text, " - ");
        text = string.Join(" ", SwiftSupport.SplitOn(string.Concat(text.Select(c => IsReserved(c) ? ' ' : c)), ' '));
        // A title cut short ends in part of a word, which goes too.
        foreach (var cut in new[] { "…", "..." })
        {
            if (!text.EndsWith(cut, StringComparison.Ordinal)) continue;
            text = text[..^cut.Length];
            if (text.LastIndexOf(' ') is >= 0 and var space) text = text[..space];
        }
        text = text.Trim(Edges);
        if (SwiftSupport.Count(text) > MaxLength)
        {
            var start = Namer.Prefix(text, MaxLength);
            var space = start.LastIndexOf(' ');
            var end = space >= 0 && SwiftSupport.Count(start[..space]) > MaxLength / 2 ? space : start.Length;
            text = start[..end].Trim(Edges);
        }
        return text.Length == 0 ? null : text;
    }

    /// <summary>
    /// <paramref name="name"/>, or with the time it was taken when that <paramref name="isTaken"/>:
    /// "name 10.54". A bare number reads as part of the title, so it comes last, for two in one
    /// minute: "name 10.54 2".
    /// </summary>
    public static string Unused(string name, DateTimeOffset date, Func<string, bool> isTaken)
    {
        if (!isTaken(name)) return name;
        var timed = EndsInTime().IsMatch(name) ? name : $"{name} {date.ToLocalTime().ToString("HH.mm", CultureInfo.InvariantCulture)}";
        var candidate = timed;
        for (var number = 2; isTaken(candidate); number++) candidate = $"{timed} {number.ToString(CultureInfo.InvariantCulture)}";
        return candidate;
    }

    /// <summary>True for <paramref name="name"/> and for what <see cref="Unused"/> makes of it.</summary>
    public static bool IsMade(string stem, string name) =>
        stem.StartsWith(name, StringComparison.Ordinal) && MadeEnding().IsMatch(stem[name.Length..]);

    [GeneratedRegex(@"[0-9]{2}\.[0-9]{2}( [0-9]+)?\z")]
    private static partial Regex EndsInTime();

    [GeneratedRegex(@"\A( [0-9]{2}\.[0-9]{2})?( [0-9]+)?\z")]
    private static partial Regex MadeEnding();

    // The marks a disk refuses, which are the ones Windows refuses: they are the most.
    static bool IsReserved(char c) => "/\\:*?\"<>|".Contains(c) || char.IsControl(c) || c is '\n' or '\r' or '\u000B' or '\u000C' or '\u0085' or '\u2028' or '\u2029';

    static readonly char[] Edges = [' ', '.', '-', '·', '–', '—'];

    /// <summary>What drops off the front of a title: spaces, and spinners, bullets and emoji that apps put there to show state.</summary>
    static string DropMarks(string text)
    {
        var starts = StringInfo.ParseCombiningCharacters(text);
        for (var i = 0; i < starts.Length; i++)
        {
            var element = text[starts[i]..(i + 1 < starts.Length ? starts[i + 1] : text.Length)];
            if (element != " " && !IsMark(element)) return text[starts[i]..];
        }
        return "";
    }

    /// <summary>A spinner, a bullet or an emoji, which apps put in front of a title to show state.</summary>
    static bool IsMark(string character) =>
        Rune.GetUnicodeCategory(Rune.GetRuneAt(character, 0)) == UnicodeCategory.OtherSymbol
        || (character.Length == 1 && "·•‧∙⋅*".Contains(character[0]));

    /// <summary>
    /// A part of a title that is the app's state, in a fixed form: "7 unread messages",
    /// a login shell such as "-zsh", or a terminal's size such as "80×24".
    /// </summary>
    static bool IsState(string part) =>
        UnreadWords().IsMatch(part) || LoginShell().IsMatch(part) || WindowSize().IsMatch(part);

    [GeneratedRegex(@"\A[(\[]\d+\+?[)\]] *")]
    private static partial Regex UnreadCount();

    [GeneratedRegex(@" [\-–—|·•/] ")]
    private static partial Regex Separator();

    [GeneratedRegex(@" [|/] |: ")]
    private static partial Regex TitleSeparator();

    [GeneratedRegex(@"\A\d+\+? unread( messages?| notifications?)?\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnreadWords();

    [GeneratedRegex(@"\A-[a-z]+\z")]
    private static partial Regex LoginShell();

    [GeneratedRegex(@"\A\d+ ?[×x] ?\d+\z")]
    private static partial Regex WindowSize();
}
