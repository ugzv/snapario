namespace Snapario.Core;

/// <summary>
/// Tells which files in a watched folder are new and complete. It never touches the disk: the
/// watcher tells it what is in the folder, and it answers what to put on the shelf.
/// </summary>
public sealed class Arrivals
{
    /// <summary>What can be seen of a file from outside.</summary>
    public readonly record struct Look(long Size, DateTime Modified);

    /// <param name="Renamed">It was written under another name and got this one when it was complete.</param>
    sealed record Waiting(bool Renamed, Look? Look, DateTimeOffset Changed);

    /// <summary>A file that stands still this long is taken as it is, even if a program keeps it open.</summary>
    static readonly TimeSpan patience = TimeSpan.FromSeconds(60);
    static readonly StringComparer names = StringComparer.OrdinalIgnoreCase;

    /// <summary>Browsers write a download under these extensions, then rename it when it is complete.</summary>
    static readonly HashSet<string> partialExtensions = new(names)
        { ".crdownload", ".download", ".opdownload", ".part", ".partial", ".tmp" };

    /// <summary>Files that are not new: there from the start, or reported.</summary>
    readonly HashSet<string> known;
    readonly Dictionary<string, Waiting> waiting = new(names);

    public Arrivals(IEnumerable<string> present) => known = new(present.Where(IsFinal), names);

    /// <summary>False for a hidden file, a download under way, or a file Office keeps beside an open document.</summary>
    static bool IsFinal(string name) =>
        !name.StartsWith('.') && !name.StartsWith('~') && !partialExtensions.Contains(Path.GetExtension(name));

    /// <summary>
    /// Takes in what the folder holds now, and the names files got since the last time, each with
    /// the one before. Returns the known files that got another name: they are no arrivals.
    /// </summary>
    public List<(string From, string To)> Update(IEnumerable<string> present, IReadOnlyDictionary<string, string> renames, DateTimeOffset now)
    {
        var here = present.Where(IsFinal).ToHashSet(names);
        var left = known.Where(n => !here.Contains(n)).ToHashSet(names);
        known.ExceptWith(left);
        foreach (var gone in waiting.Keys.Where(n => !here.Contains(n)).ToList()) waiting.Remove(gone);
        var renamed = new List<(string, string)>();
        foreach (var name in here.Where(n => !known.Contains(n)).Order(names))
        {
            var before = renames.GetValueOrDefault(name);
            if (before is not null && left.Remove(before))
            {
                known.Add(name);
                waiting.Remove(name);
                renamed.Add((before, name));
            }
            // Also when the whole download takes the place of the empty file Firefox starts with.
            else if (before is not null || !waiting.ContainsKey(name))
                waiting[name] = new(before is not null && !IsFinal(before), null, now);
        }
        return renamed;
    }

    /// <summary>Looks at the files that are waiting, and returns those that are complete.</summary>
    public List<string> Complete(DateTimeOffset now, Func<string, Look?> look, Func<string, bool> isOpen)
    {
        var ready = new List<string>();
        foreach (var (name, file) in waiting.OrderBy(w => w.Key, names).ToList())
        {
            if (look(name) is not Look seen) continue;
            if (seen != file.Look) waiting[name] = file with { Look = seen, Changed = now };
            // An empty file is a place held for one that is still coming.
            if (seen.Size == 0) continue;
            var still = seen == file.Look;
            if (!(still && now - file.Changed >= patience) && !((still || file.Renamed) && !isOpen(name))) continue;
            known.Add(name);
            waiting.Remove(name);
            ready.Add(name);
        }
        return ready;
    }

    /// <summary>How long until the next look, or null when only a change in the folder can bring news.</summary>
    public TimeSpan? NextLook(DateTimeOffset now) =>
        waiting.Values.Select(file => now - file.Changed).Where(still => still <= patience)
            .Select(still => (TimeSpan?)TimeSpan.FromSeconds(Math.Clamp(still.TotalSeconds / 2, 0.3, 5))).Min();
}
