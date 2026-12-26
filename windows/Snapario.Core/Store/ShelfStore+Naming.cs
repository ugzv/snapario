namespace Snapario.Core;

/// <summary>
/// A name for each capture once it is on the shelf, made on this PC.
///
/// A capture is first called after its page or window (see <see cref="Naming"/>). The language
/// model is asked only when that says little, such as the app's own name. The name goes out
/// with the file through <see cref="ShelfItem.FileName"/>; the file on disk keeps its own, since
/// a paste may point at it.
/// </summary>
public sealed partial class ShelfStore
{
    /// <summary>
    /// Asks the language model what a picture shows when its title says little. A fresh
    /// capture waits until its page has been read, since that may name it well. Does nothing
    /// while the model is not ready, so <see cref="NameUnnamed"/> tries again later.
    /// </summary>
    public void Name(ShelfItem item)
    {
        if (!settings.On(SettingKeys.NameImages) || !NamerIsReady() || item.Kind != ShelfItem.Kinds.Image || !item.Source.IsCapture()
            || !item.TitleSaysLittle || unread.Contains(item.Id) || naming.Contains(item.Id) || namingFailed.Contains(item.Id)) return;
        naming.Add(item.Id);
        lastNaming = ui.Track(NameAsync(item, lastNaming));
    }

    async Task NameAsync(ShelfItem item, Task? previous)
    {
        // Behind the one before, and after the caller has gone on.
        if (previous is not null)
        {
            try { await previous.ConfigureAwait(false); } catch { /* reported where it was started */ }
        }
        await ui.Yield();
        try
        {
            if (Item(item.Id) is not ShelfItem current || !current.TitleSaysLittle) return;
            var title = await Task.Run(() => NameOf(current)).ConfigureAwait(false);
            await ui.Switch();
            if (title is null)
            {
                if (NamerIsReady()) namingFailed.Add(item.Id);
                return;
            }
            if (!settings.On(SettingKeys.NameImages) || Item(item.Id)?.TitleSaysLittle != true) return;
            Record(item.Id, (ref ShelfItem i) => i.Title = title);
            // The strip shows the title, so a picture already made is made again.
            RedrawStrip(item.Id);
        }
        finally
        {
            naming.Remove(item.Id);
        }
    }

    public void NameUnnamed()
    {
        if (!settings.On(SettingKeys.NameImages) || !NamerIsReady()) return;
        foreach (var item in Enumerable.Reverse(items).ToArray()) Name(item);
    }

    /// <summary>
    /// The name the item goes out under when its title is better than its file's: the title
    /// made safe for a file, with its time when another item goes out under it already.
    /// </summary>
    string? FileNameFor(ShelfItem item)
    {
        if (item.TitleSaysLittle || item.Title is not string title || Naming.FileName(title) is not string wanted) return null;
        if (item.FileName is string kept && Naming.IsMade(kept, wanted)) return kept;
        if (Naming.IsMade(SwiftSupport.NameWithoutExtension(item.Url), wanted)) return null;
        var taken = items.Where(i => i.Id != item.Id).Select(i => i.FileStem.ToLowerInvariant()).ToHashSet();
        return Naming.Unused(wanted, item.CreatedAt, name => taken.Contains(name.ToLowerInvariant()));
    }
}
