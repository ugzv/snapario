namespace Snapario.Core;

/// <summary>Only controls automatic presentation. Quiet arrivals still belong on the shelf.</summary>
public enum ShelfOpening
{
    All,
    Captures,
    Snapario,
    Manual,
}

public static class ShelfOpenings
{
    public static bool Shows(this ShelfOpening opening, ShelfItem.Sources source) =>
        opening switch
        {
            ShelfOpening.All => true,
            ShelfOpening.Captures => source.IsCapture(),
            ShelfOpening.Snapario => source == ShelfItem.Sources.Snapario,
            _ => false,
        };
}

public static class Grouper
{
    /// <summary>Items further apart than this start a new set.</summary>
    public const double MaxGap = 120;
    /// <summary>A clipboard copy and a saved file of the same capture arrive within this window.</summary>
    public const double DuplicateWindow = 5;
    /// <summary>Used items are cleared after this long.</summary>
    public const double UsedLifetime = 24 * 60 * 60;

    /// <summary>A set counts as fresh this long after its newest item arrived.</summary>
    public const double CurrentWindow = 20 * 60;

    /// <summary>
    /// A used set still counts as fresh this long after its last use, in case it is wanted again
    /// right away, such as for a second drop.
    /// </summary>
    public const double ReuseWindow = 120;

    static double Seconds(DateTimeOffset later, DateTimeOffset earlier) => (later - earlier).TotalSeconds;

    /// <summary>
    /// True while a set is fresh: recent, and either not used yet or used only moments ago.
    /// Never changes how a set looks or where it stands in the list.
    /// </summary>
    public static bool IsCurrent(ShelfSet set, DateTimeOffset now)
    {
        if (set.IsPinned) return true;
        if (!(Seconds(now, set.Newest) <= CurrentWindow)) return false;
        var uses = set.Items.Where(i => i.UsedAt is not null).Select(i => i.UsedAt!.Value).ToList();
        if (!set.IsUsed || uses.Count == 0) return true;
        return Seconds(now, uses.Max()) <= ReuseWindow;
    }

    /// <summary>
    /// Until when an unused set waits, for the dot on the app's icon. Null for none. Only the last
    /// one to grow old turns the dot off, and a pinned one keeps it on until the shelf changes.
    /// </summary>
    public static DateTimeOffset? WaitsUntil(IEnumerable<ShelfSet> sets, DateTimeOffset now)
    {
        DateTimeOffset? until = null;
        foreach (var set in sets.Where(s => !s.IsUsed))
        {
            if (set.IsPinned) return DateTimeOffset.MaxValue;
            if (!IsCurrent(set, now)) continue;
            var old = set.Newest.AddSeconds(CurrentWindow);
            if (until is null || old > until) until = old;
        }
        return until;
    }

    /// <summary>
    /// Fast captures can span apps. Three within this interval, or a switch of source,
    /// make the run a set of its own even if older shots came from the same app.
    /// </summary>
    internal const double BurstWindow = 10;

    /// <summary>Groups items into sets, oldest first. A drag or edit closes a set to later arrivals.</summary>
    public static List<ShelfSet> Sets(IEnumerable<ShelfItem> items)
    {
        var ordered = items.OrderBy(i => i.CreatedAt).ToArray();
        if (!ordered.Any(i => i.SetID is not null)) return Automatic(ordered);
        var groups = new Dictionary<Guid, List<ShelfItem>>();
        var result = new List<ShelfSet>();
        var start = 0;
        for (var i = 0; i < ordered.Length; i++)
        {
            if (ordered[i].SetID is not Guid id) continue;
            result.AddRange(Automatic(ordered[start..i]));
            if (!groups.TryGetValue(id, out var group)) groups[id] = group = [];
            group.Add(ordered[i]);
            start = i + 1;
        }
        result.AddRange(Automatic(ordered[start..]));
        result.AddRange(groups.Values.Select(g => new ShelfSet(g.ToArray())));
        return result.OrderBy(s => s.Newest).ToList();
    }

    static List<ShelfSet> Automatic(ShelfItem[] ordered)
    {
        var result = new List<ShelfSet>();
        int start = 0, run = 0;
        var burst = false;
        static DateTimeOffset ClosingTime(DateTimeOffset time, ShelfItem item)
        {
            var closing = time;
            if (item.UsedAt is DateTimeOffset used && used < closing) closing = used;
            if (item.MarkedUpAt is DateTimeOffset marked && marked < closing) closing = marked;
            return closing;
        }
        var closes = DateTimeOffset.MaxValue;
        for (var i = 1; i < ordered.Length; i++)
        {
            var item = ordered[i];
            var previous = ordered[i - 1];
            var gap = Seconds(item.CreatedAt, previous.CreatedAt);
            closes = ClosingTime(closes, previous);

            if (item.Source.IsCapture() != previous.Source.IsCapture() || gap > MaxGap || closes <= item.CreatedAt
                || (previous.Pinned == true) != (item.Pinned == true))
            {
                run = i;
                burst = false;
            }
            else if (!item.Source.IsCapture())
            {
                continue;
            }
            else if (gap > BurstWindow)
            {
                run = i;
                var split = burst || !Related(previous, item);
                burst = false;
                if (!split) continue;
            }
            else
            {
                var three = i - run >= 2 && Seconds(item.CreatedAt, ordered[i - 2].CreatedAt) <= BurstWindow;
                burst = burst || three || DifferentSources(previous, item);
                // A burst can become clear on its second or third shot. Split at
                // the pause before it, keeping every shot since then together.
                if (!burst || run == start) continue;
            }
            result.Add(new ShelfSet(ordered[start..run]));
            start = run;
            // A use or edit on the old set must not close the new one.
            closes = ordered[start..i].Aggregate(DateTimeOffset.MaxValue, ClosingTime);
        }
        if (start < ordered.Length) result.Add(new ShelfSet(ordered[start..]));
        return result;
    }

    static bool Related(ShelfItem a, ShelfItem b)
    {
        if (a.Project is string one && b.Project is string two) return one == two;
        return !DifferentSources(a, b);
    }

    /// <summary>Offer to combine nearby finished runs without changing them under the pointer.</summary>
    public static bool SuggestsMerge(IReadOnlyList<ShelfItem> earlier, IReadOnlyList<ShelfItem> later)
    {
        if (earlier.Count == 0 || later.Count == 0) return false;
        var a = earlier[^1];
        var b = later[0];
        if (!(a.CreatedAt < b.CreatedAt && Seconds(b.CreatedAt, a.CreatedAt) <= CurrentWindow
              && earlier.Concat(later).All(i => i.Source.IsCapture() && i.UsedAt is null && i.MarkedUpAt is null)
              && (a.SourceApp != null || a.SourceHost != null || a.Project != null))) return false;
        return Related(a, b);
    }

    /// <summary>
    /// Suggestions may cross interruptions, but cannot take apart a fixed set
    /// or use a private picture as evidence about another screenshot.
    /// </summary>
    public static List<ShelfSet> TaskCandidates(IReadOnlyList<ShelfSet> sets, DateTimeOffset now)
    {
        bool Eligible(ShelfSet set) =>
            set.Items.Length != 0 && Seconds(now, set.Newest) <= CurrentWindow
            && set.Items.All(i => i.Source.IsCapture() && i.Kind == ShelfItem.Kinds.Image && !i.KeepsWordsIn && i.Pinned != true
                && i.SetID is null && i.UsedAt is null && i.MarkedUpAt is null);
        if (sets.Count == 0) return [];
        var latest = sets[^1];
        if (!Eligible(latest)) return [];
        var shot = latest.Items[^1];
        var earlier = sets.Take(sets.Count - 1).Where(group =>
        {
            if (!Eligible(group)) return false;
            var previous = group.Items[^1];
            if (!DifferentSources(previous, shot)) return false;
            return group.Items.Concat(latest.Items).Select(i => i.Project).Where(p => p != null).ToHashSet().Count <= 1;
        }).ToList();
        if (earlier.Count == 0) return [];
        return earlier.Skip(Math.Max(0, earlier.Count - 4)).Append(latest).ToList();
    }

    /// <summary>
    /// Reject stale or inconsistent choices. Keep chronological order even if
    /// the suggested indices arrived in another order.
    /// </summary>
    public static List<ShelfItem>? TaskProposal(IReadOnlyList<ShelfSet> candidates, IEnumerable<int> earlierIndices)
    {
        var indices = earlierIndices.ToHashSet();
        if (indices.Count == 0 || candidates.Count == 0 || !indices.All(i => i >= 0 && i < candidates.Count - 1)) return null;
        var latest = candidates[^1];
        var chosen = candidates.Take(candidates.Count - 1).Where((_, offset) => indices.Contains(offset)).Append(latest).ToList();
        var items = chosen.SelectMany(s => s.Items).ToList();
        if (items.Select(i => i.Project).Where(p => p != null).ToHashSet().Count > 1
            || !TaskCandidates(chosen, latest.Newest).SequenceEqual(chosen)) return null;
        return items;
    }

    /// <summary>Two takes of the same view. An app name or matching dimensions alone isn't enough.</summary>
    public static bool SameFrame(ShelfItem a, ShelfItem b)
    {
        if (!(a.Kind == ShelfItem.Kinds.Image && b.Kind == ShelfItem.Kinds.Image && a.Source.IsCapture() && b.Source.IsCapture()
              && !DifferentSources(a, b) && Related(a, b))) return false;
        if (a.CapturedWindow is uint window) return window == b.CapturedWindow;
        if (b.CapturedWindow is not null || a.CapturedArea is not Area left || b.CapturedArea is not Area right) return false;
        return left == right;
    }

    static bool DifferentSources(ShelfItem a, ShelfItem b)
    {
        if (a.SourceHost is string one && b.SourceHost is string two) return one.ToLowerInvariant() != two.ToLowerInvariant();
        if (a.SourceBundleID is string appOne && b.SourceBundleID is string appTwo) return appOne != appTwo;
        return a.SourceApp != b.SourceApp;
    }

    /// <summary>
    /// Hide only redundant thumbnails, never files. Compare each neighbour with
    /// the visible one so gradual changes cannot disappear into the stack.
    /// </summary>
    public static HashSet<Guid> Stacked(IReadOnlyList<ShelfItem> items, IReadOnlyDictionary<Guid, byte[]> samples) =>
        Stacked(items, item => samples.GetValueOrDefault(item.Id));

    public static HashSet<Guid> Stacked(IReadOnlyList<ShelfItem> items, Func<ShelfItem, byte[]?> sample)
    {
        ShelfItem? kept = null;
        byte[]? previous = null;
        var folded = new HashSet<Guid>();
        for (var index = items.Count - 1; index >= 0; index--)
        {
            var item = items[index];
            byte[]? current = null;
            if (item.CanStack && kept is ShelfItem other && other.CanStack && !DifferentSources(item, other)
                && item.PixelWidth == other.PixelWidth && item.PixelHeight == other.PixelHeight)
            {
                // A sample may require decoding a large file. Keep only the last visible one.
                current = sample(item) ?? [];
                previous ??= sample(other) ?? [];
                if (current.Length > 0 && current.Length == previous.Length)
                {
                    var difference = 0;
                    for (var i = 0; i < current.Length; i++) difference += Math.Abs(current[i] - previous[i]);
                    if (difference <= current.Length * 2)
                    {
                        folded.Add(item.Id);
                        continue;
                    }
                }
            }
            kept = item;
            previous = current;
        }
        return folded;
    }

    /// <summary>
    /// True when <paramref name="a"/> and <paramref name="b"/> may be the same capture: one from the clipboard, one saved to a
    /// folder, same pixel size, moments apart. Two screenshots of the whole screen fit that too, so
    /// compare them with <see cref="PixelImage.LooksSame"/> before either is let go.
    /// </summary>
    public static bool MayBeSameCapture(ShelfItem a, ShelfItem b)
    {
        var clipboardAndFolder = (a.Source == ShelfItem.Sources.Clipboard && b.Source == ShelfItem.Sources.ScreenshotFolder)
            || (a.Source == ShelfItem.Sources.ScreenshotFolder && b.Source == ShelfItem.Sources.Clipboard);
        if (!clipboardAndFolder) return false;
        if (!(a.PixelWidth is int aw && a.PixelHeight is int ah && aw == b.PixelWidth && ah == b.PixelHeight)) return false;
        return Math.Abs(Seconds(a.CreatedAt, b.CreatedAt)) <= DuplicateWindow;
    }

    /// <summary>
    /// Items that were never used are cleared this long after they arrived, so the shelf
    /// does not fill up with captures nobody came back for.
    /// </summary>
    public const double UnusedLifetime = 7 * 24 * 60 * 60;

    /// <summary>
    /// Smart cleanup uses separate lifetimes. A fixed period restarts on each use.
    /// </summary>
    public static bool IsExpired(ShelfItem item, DateTimeOffset now, int keepDays = 0)
    {
        if (item.Pinned == true || keepDays == -1) return false;
        var lifetime = keepDays is 7 or 30 or 90 ? TimeSpan.FromDays(keepDays).TotalSeconds
            : item.UsedAt is null ? UnusedLifetime : UsedLifetime;
        return Seconds(now, item.UsedAt ?? item.CreatedAt) > lifetime;
    }
}

/// <summary>Items that arrived together and are dragged as one.</summary>
public readonly record struct ShelfSet
{
    public ShelfItem[] Items { get; init; }

    public ShelfSet(ShelfItem[] items) => Items = items;

    /// <summary>The first item's id, so a set keeps its identity as it grows.</summary>
    public Guid Id => Items[0].Id;
    public bool IsCapture => Items[0].Source.IsCapture();
    public bool IsPinned => Items.Any(i => i.Pinned == true);
    public DateTimeOffset Newest => Items[^1].CreatedAt;
    /// <summary>A set is used once every item in it has been used.</summary>
    public bool IsUsed => Items.All(i => i.UsedAt is not null);

    public bool Equals(ShelfSet other) => Items.SequenceEqual(other.Items);
    public override int GetHashCode() => Items.Length == 0 ? 0 : Items[0].Id.GetHashCode();
}

public partial record struct ShelfItem
{
    public readonly bool CanStack =>
        Source.IsCapture() && Kind == Kinds.Image && !KeepsWordsIn && (Markers ?? []).Length == 0
        && PixelWidth != null && PixelHeight != null;
}
