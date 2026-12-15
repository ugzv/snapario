using System.Globalization;
using System.Text.RegularExpressions;

namespace Snapario.Core;

/// <summary>
/// Finds the parts of a line of text that should not leave the PC: email addresses, phone
/// numbers, card and bank account numbers, public network addresses, and keys, tokens or
/// passwords.
///
/// These all have a fixed shape, so patterns find them. The user's own name is found too,
/// since it is known. Other people's names and street addresses have no shape to go by, and
/// are left to the user.
/// </summary>
public static class PrivateText
{
    public enum Kinds { Email, Phone, Card, Account, Ip, Key, Name }

    /// <summary>A private part of a line: where it stands, as UTF-16 positions, and what it is.</summary>
    public record struct Match(Range Range, Kinds Kind);

    const RegexOptions Plain = RegexOptions.CultureInvariant;

    /// <summary>Starts that mark a key, whatever its length.</summary>
    const string KeyStart = @"(?:sk-|pk_|rk_|ghp_|gho_|ghs_|github_pat_|glpat-|xox[abps]-|AKIA|AIza|eyJ)";

    static readonly Regex EmailPattern = new(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}", Plain);
    static readonly Regex KeyPattern = new(@"\b" + KeyStart + @"[A-Za-z0-9_\-\.]{8,}", Plain);
    static readonly Regex KeyStartAtFront = new(@"\G" + KeyStart, Plain);
    static readonly Regex LongRun = new(@"[A-Za-z0-9_\-]{32,}", Plain);
    static readonly Regex Labelled = new(
        @"\b(?:password|passwd|pwd|secret|token|api[_\-]?key)[""']?\s*[:=]\s*[""']?([^\s""',;]{4,})",
        Plain | RegexOptions.IgnoreCase);
    static readonly Regex CardPattern = new(@"\b\d(?:[ \-]?\d){12,18}\b", Plain);
    static readonly Regex CardGroups = new(@"^\d{4}(?:[ \-]\d{4}){3}$", Plain);
    static readonly Regex AddressPattern = new(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", Plain);
    static readonly Regex AccountPattern = new(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b", Plain);

    // The Mac asks its system's data detector for phone numbers. There is no such thing here, so a
    // pattern stands in for it: a run of digits that may be spaced with blanks, dashes, slashes and
    // brackets (not dots, so version numbers and addresses stay alone), which `LooksLikePhone` then
    // judges by its digit count and shape.
    static readonly Regex PhonePattern = new(@"(?<![\w.,:/\-+])(?:\+|00)?\(?\d[\d ()\-/]{4,}\d(?!\w|[.,:/\-]\d)", Plain);
    static readonly Regex NotAPhone = new(@"^(?:\d{4}-\d{2}-\d{2}\b.*|\d{3}-\d{2}-\d{4}|\d{5}-\d{4})$", Plain);

    /// <summary>The forms one person's name takes on screen.</summary>
    public struct OwnNames
    {
        /// <summary>
        /// Forms that are the person whatever their case or accents: the full name either
        /// way round, the name run together as in a handle, and the account name.
        /// </summary>
        internal List<string> Forms;
        /// <summary>
        /// A first name or surname alone. These must match exactly, capital and all, since
        /// a short name is easily part of an ordinary word.
        /// </summary>
        internal List<string> Parts;

        /// <summary>Nobody's name: nothing is found.</summary>
        public static OwnNames Nobody => new() { Forms = [], Parts = [] };
    }

    /// <summary>Works out the forms from a full name ("Ana Novak") and an account name ("ananovak").</summary>
    public static OwnNames OwnNamesOf(string fullName, string userName)
    {
        var parts = SwiftSupport.SplitOn(fullName, ' ');
        var names = OwnNames.Nobody;
        if (SwiftSupport.Count(userName) >= 3) names.Forms.Add(userName);
        if (parts.Length <= 1) return names;
        string first = parts[0], last = parts[^1];
        names.Forms.Add(fullName);
        foreach (var separator in new[] { "", " ", ".", "_", "-", ", " })
        {
            names.Forms.Add(first + separator + last);
            names.Forms.Add(last + separator + first);
        }
        names.Parts = new[] { first, last }.Where(p => SwiftSupport.Count(p) >= 3).ToList();
        return names;
    }

    /// <summary>Where <paramref name="name"/> stands as a whole word in <paramref name="text"/>, not as part of a longer one.</summary>
    static List<Range> WholeWords(string name, string text, CompareOptions options)
    {
        var found = new List<Range>();
        if (name.Length == 0) return found;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var from = 0;
        while (from <= text.Length)
        {
            var at = compare.IndexOf(text.AsSpan(from), name.AsSpan(), options, out var length);
            if (at < 0) break;
            var start = from + at;
            var end = start + length;
            var before = start > 0 ? CharacterBefore(text, start) : " ";
            var after = end < text.Length ? CharacterAt(text, end) : " ";
            if (!(IsLetterOrNumber(before) || IsLetterOrNumber(after)))
            {
                // A handle's "@" goes with it, so the stand-in can be a handle too.
                found.Add(new Range(before == "@" ? start - 1 : start, end));
            }
            if (end <= from) break;
            from = end;
        }
        return found;
    }

    static string CharacterAt(string text, int index) =>
        char.IsHighSurrogate(text[index]) && index + 1 < text.Length ? text.Substring(index, 2) : text.Substring(index, 1);

    static string CharacterBefore(string text, int index) =>
        index >= 2 && char.IsLowSurrogate(text[index - 1]) && char.IsHighSurrogate(text[index - 2])
            ? text.Substring(index - 2, 2) : text.Substring(index - 1, 1);

    static bool IsLetterOrNumber(string character) => char.IsLetter(character, 0) || char.IsNumber(character, 0);

    /// <summary><paramref name="own"/> is the user's own name, to be found along with the fixed shapes.</summary>
    public static List<Match> Matches(string text, OwnNames? own = null)
    {
        var names = own ?? OwnNames.Nobody;
        names.Forms ??= [];
        names.Parts ??= [];
        var found = new List<Match>();
        void Add(IEnumerable<Range> ranges, Kinds kind) => found.AddRange(ranges.Select(r => new Match(r, kind)));
        static Range Span(System.Text.RegularExpressions.Match m) => new(m.Index, m.Index + m.Length);

        Add(EmailPattern.Matches(text).Select(Span), Kinds.Email);

        // After emails, so an address with the name in it is still hidden as an address.
        Add(names.Forms.SelectMany(form => WholeWords(form, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace)), Kinds.Name);
        Add(names.Parts.SelectMany(part => WholeWords(part, text, CompareOptions.None)), Kinds.Name);

        Add(KeyPattern.Matches(text).Select(Span), Kinds.Key);

        // Any other long run that mixes letters and digits.
        Add(LongRun.Matches(text).Where(m => m.Value.Any(char.IsLetter) && m.Value.Any(char.IsNumber)).Select(Span), Kinds.Key);

        // What follows a label such as "password:" or "API_KEY=". A value made of letters
        // alone is taken for ordinary words ("Token: expired") and left.
        Add(Labelled.Matches(text).Select(m => m.Groups[1])
            .Where(g => g.Value.Any(c => !char.IsLetter(c))).Select(g => new Range(g.Index, g.Index + g.Length)), Kinds.Key);

        // Card numbers: 13 to 19 digits, alone or in groups. Most long numbers are order or
        // tracking numbers, so the digits must pass the card checksum, or be written the way
        // a card is, in four groups of four: one misread digit must not let a card through.
        Add(CardPattern.Matches(text).Where(m => PassesCardChecksum(m.Value) || CardGroups.IsMatch(m.Value)).Select(Span), Kinds.Card);

        // Network addresses that point at one machine on the internet. Addresses of this PC
        // and of home or office networks say nothing about anyone, and are common in pictures
        // of work in progress.
        Add(AddressPattern.Matches(text).Where(m => IsPublicAddress(m.Value)).Select(Span), Kinds.Ip);

        Add(AccountPattern.Matches(text).Select(Span), Kinds.Account);

        Add(PhonePattern.Matches(text).Where(m => LooksLikePhone(m.Value)).Select(Span), Kinds.Phone);

        // Join matches that overlap, so each private part is covered once. The earlier,
        // more specific pattern names the kind.
        var joined = new List<Match>();
        foreach (var (match, _) in found.Select((m, i) => (m, i)).OrderBy(p => p.m.Range.Start.Value).ThenBy(p => p.i))
        {
            if (joined.Count > 0 && match.Range.Start.Value <= joined[^1].Range.End.Value)
            {
                var last = joined[^1];
                joined[^1] = last with { Range = new Range(last.Range.Start, Math.Max(last.Range.End.Value, match.Range.End.Value)) };
            }
            else
            {
                joined.Add(match);
            }
        }
        return joined;
    }

    /// <summary>
    /// True for a run of digits and spacing that reads as a phone number: with a plus or a double
    /// zero first, 8 to 15 digits; otherwise 7 to 12 digits, either spaced in groups or a long
    /// run that starts with the trunk zero. Dates, social security and ZIP+4 numbers are left.
    /// </summary>
    internal static bool LooksLikePhone(string text)
    {
        if (NotAPhone.IsMatch(text)) return false;
        var digits = text.Count(char.IsDigit);
        if (text.StartsWith('+') || text.StartsWith("00", StringComparison.Ordinal)) return digits >= 8 && digits <= 15;
        if (digits < 7 || digits > 12) return false;
        return text.Any(c => " ()-/".Contains(c)) || text.StartsWith('0');
    }

    // MARK: Other people

    /// <summary>
    /// Where the given people stand in a line, each mention with the number of its person.
    /// A person is the list of what they go by, such as a name and a handle. People are
    /// numbered in the order given, from 1; two lists that share a name are one person.
    /// Names shorter than three letters are not looked for.
    /// </summary>
    public static List<(Range Range, int Person)> Mentions(IEnumerable<IEnumerable<string>> people, string text)
    {
        // Every name once, with its person's number.
        var numbered = new List<(string Name, int Person)>();
        var count = 0;
        foreach (var each in people)
        {
            var names = each.Select(n => n.StartsWith('@') ? n[1..] : n).Where(n => SwiftSupport.Count(n) >= 3).ToList();
            int? Known(string name)
            {
                foreach (var entry in numbered)
                    if (SwiftSupport.EqualsIgnoringCase(entry.Name, name)) return entry.Person;
                return null;
            }
            if (names.Count == 0) continue;
            var person = names.Select(Known).FirstOrDefault(p => p is not null) ?? ++count;
            var added = names.Where(n => Known(n) is null).Select(n => (n, person)).ToList();
            numbered.AddRange(added);
        }
        var found = new List<(Range Range, int Person)>();
        // Longer names first, so "Eelco" does not take a piece out of "Eelco Wiersma".
        foreach (var (name, person) in numbered.OrderByDescending(n => SwiftSupport.Count(n.Name)))
        {
            foreach (var range in WholeWords(name, text, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace))
            {
                if (!found.Any(f => Overlaps(f.Range, range))) found.Add((range, person));
            }
        }
        return found.OrderBy(f => f.Range.Start.Value).ToList();
    }

    static bool Overlaps(Range a, Range b) =>
        a.Start.Value < a.End.Value && b.Start.Value < b.End.Value
        && a.Start.Value < b.End.Value && b.Start.Value < a.End.Value;

    /// <summary>
    /// The name and handles a line gives, when the line reads as a name line: it opens with
    /// one to three capitalised words, and after them comes nothing, a handle, or something
    /// that is not a word, such as a time. For the line found beside a profile photo, which
    /// is a name far more often than not, but may also be what the person said or did.
    /// </summary>
    public static List<string> LeadingNames(string line)
    {
        var words = SwiftSupport.SplitOn(line, ' ');
        var name = words.Take(3).TakeWhile(word =>
            SwiftSupport.Count(word) > 1 && char.IsUpper(word, 0) && word.All(c => char.IsLetter(c) || ".-'".Contains(c))).ToList();
        var next = words.Skip(name.Count).FirstOrDefault();
        // A single stray letter is how a badge beside the name tends to be read.
        var endsThere = next is null || SwiftSupport.Count(next) == 1 || !char.IsLetter(next, 0);
        var result = new List<string>();
        if (!(name.Count == 0 || !endsThere)) result.Add(string.Join(" ", name));
        result.AddRange(words.Where(w => w.StartsWith('@') && SwiftSupport.Count(w) > 3));
        return result;
    }

    /// <summary>What is shown in place of another person's name: the same for every mention of them.</summary>
    public static string StandInForPerson(int number, string original) =>
        original.StartsWith('@') ? $"@person{number}" : $"Person {number}";

    /// <summary>
    /// The checksum every payment card number carries (Luhn): from the right, every second
    /// digit is doubled, and the digits of it all must add up to a multiple of ten.
    /// </summary>
    internal static bool PassesCardChecksum(string number)
    {
        var digits = number.Select(c => CharUnicodeInfo.GetDecimalDigitValue(c)).Where(d => d >= 0).Reverse().ToList();
        var sum = 0;
        for (var offset = 0; offset < digits.Count; offset++)
        {
            var doubled = digits[offset] * 2;
            sum += offset % 2 == 0 ? digits[offset] : doubled > 9 ? doubled - 9 : doubled;
        }
        return sum % 10 == 0;
    }

    /// <summary>
    /// True for four numbers that form an address out on the internet: not this PC, not a
    /// home or office network.
    /// </summary>
    internal static bool IsPublicAddress(string address)
    {
        var parts = new List<int>();
        foreach (var piece in address.Split('.', StringSplitOptions.RemoveEmptyEntries))
            if (int.TryParse(piece, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) parts.Add(n);
        if (parts.Count != 4 || parts.Any(p => p > 255)) return false;
        return (parts[0], parts[1]) switch
        {
            (0, _) or (10, _) or (127, _) or (192, 168) or (169, 254) => false,
            (172, >= 16 and <= 31) => false,
            _ => true,
        };
    }

    /// <summary>
    /// Harmless text of the same kind and shape, to show in place of a private detail. It
    /// keeps nothing private from the original: digits become zeros, a key keeps only its
    /// well-known start.
    /// </summary>
    public static string StandInFor(string original, Kinds kind)
    {
        switch (kind)
        {
            case Kinds.Email:
                return "name@example.com";
            case Kinds.Phone:
            case Kinds.Card:
            case Kinds.Ip:
                return string.Concat(original.Select(c => char.IsNumber(c) ? '0' : c));
            case Kinds.Account:
                // The country letters stay; everything after them becomes zeros.
                return string.Concat(original.Select((c, index) => index < 2 || c == ' ' ? c : '0'));
            case Kinds.Name:
                // A handle or account name reads as "you"; a written-out name keeps its shape.
                if (original.StartsWith('@')) return "@you";
                if (original.Contains(' ')) return "Your Name";
                return original.Length > 0 && char.IsUpper(original, 0) && original.Skip(1).All(char.IsLower) ? "Name" : "you";
            default:
                var start = KeyStartAtFront.Match(original);
                return (start.Success ? start.Value : "") + new string('•', 12);
        }
    }
}
