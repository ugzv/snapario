using System.Text;

namespace Snapario.Core;

/// <summary>
/// Paths as text, for both kinds there are: "/Users/ana/Dev" and "C:\Users\ana\Dev". Saved
/// paths, terminal titles and a project's folder can be either, wherever the code runs, so
/// nothing here asks the system what a separator is.
/// </summary>
public static class PathText
{
    /// <summary>True for a Windows path: a drive letter, or a network share.</summary>
    public static bool IsWindowsStyle(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal)
        || (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path.Length == 2 || path[2] is '\\' or '/'));

    static char Separator(string path) => IsWindowsStyle(path) ? '\\' : '/';

    /// <summary>The path as one spelling: one separator, none at the end (a root keeps its own).</summary>
    public static string Normalize(string path)
    {
        if (path.Length == 0) return path;
        var windows = IsWindowsStyle(path);
        var text = windows ? path.Replace('/', '\\') : path;
        var trimmed = text.TrimEnd(Separator(text));
        if (trimmed.Length == 0) return text[..1];
        // "C:" alone would mean the current folder on that drive.
        if (windows && trimmed.Length == 2 && trimmed[1] == ':') return trimmed + "\\";
        return trimmed;
    }

    /// <summary>The path in lower case with "/" for every separator: what two spellings of one place share.</summary>
    public static string Key(string path) => path.Replace('\\', '/').TrimEnd('/').ToLowerInvariant();

    /// <summary>True when both name the same place. A Windows path ignores case, as its disk does.</summary>
    public static bool Same(string a, string b)
    {
        var windows = IsWindowsStyle(a) || IsWindowsStyle(b);
        return string.Equals(Normalize(a), Normalize(b), windows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>True when <paramref name="path"/> is the folder or somewhere inside it, ignoring case as the Mac's disks do.</summary>
    public static bool IsInside(string path, string folder)
    {
        var inner = Key(path) + "/";
        var outer = Key(folder);
        return outer.Length != 0 && inner.StartsWith(outer + "/", StringComparison.Ordinal);
    }

    /// <summary>The folder a path is in, or the path itself for a root.</summary>
    public static string Parent(string path)
    {
        var text = Normalize(path);
        var cut = text.LastIndexOfAny(['/', '\\']);
        if (cut < 0) return text;
        // "/x" is in "/", and "C:\x" is in "C:\".
        if (cut == 0) return text[..1];
        if (cut == 2 && text[1] == ':') return text[..3];
        if (text.StartsWith(@"\\", StringComparison.Ordinal) && cut <= 1) return text;
        return text[..cut];
    }

    /// <summary>The drive or network share a path is on: "C:\" or "\\server\share", and "/" for the other kind.</summary>
    public static string Root(string path)
    {
        if (!IsWindowsStyle(path)) return "/";
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\" + string.Join('\\', Parts(path).Take(2)) : path[..2] + "\\";
    }

    /// <summary>The last part of the path, with either separator.</summary>
    public static string Name(string path) => SwiftSupport.LastPathComponent(path);

    /// <summary>The path's parts, without the drive or root.</summary>
    public static string[] Parts(string path) =>
        SwiftSupport.SplitWhere(path, c => c is '/' or '\\').ToArray();

    /// <summary>A name inside a folder, written with the folder's own separator.</summary>
    public static string Combine(string folder, string name)
    {
        if (folder.Length == 0) return name;
        var separator = Separator(folder);
        return folder.EndsWith(separator) ? folder + name : folder + separator + name;
    }

    /// <summary>
    /// A name made safe for any file system, as Windows has the narrowest rules: no
    /// separators, colons or other marks it forbids, no dots or spaces at the end.
    /// </summary>
    public static string SafeFileName(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (var c in name) text.Append(c < ' ' || "<>:\"/\\|?*".Contains(c) ? ' ' : c);
        var cleaned = string.Join(" ", text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)).TrimEnd('.', ' ');
        return cleaned.Length == 0 ? "Untitled" : cleaned;
    }
}

/// <summary>Ids as text, the way the Mac writes them: capital letters. They name folders and travel in notices.</summary>
public static class ShelfIds
{
    public static string Text(Guid id) => id.ToString().ToUpperInvariant();
}
