namespace Snapario.Core;

/// <summary>A name for each picture once it is on the shelf, made on this PC.</summary>
public sealed partial class ShelfStore
{
    /// <summary>
    /// Asks the language model what an image shows. Does nothing while the model is not ready,
    /// so <see cref="NameUnnamed"/> tries again later.
    /// </summary>
    public void Name(ShelfItem item)
    {
        if (!settings.On(SettingKeys.NameImages) || item.Kind != ShelfItem.Kinds.Image || item.Title is not null || naming.Contains(item.Id)) return;
        naming.Add(item.Id);
        ui.Track(NameAsync(item));
    }

    async Task NameAsync(ShelfItem item)
    {
        await ui.Yield();
        var title = await Task.Run(() => NameOf(item.Url, item.SourceApp)).ConfigureAwait(false);
        await ui.Switch();
        naming.Remove(item.Id);
        if (!settings.On(SettingKeys.NameImages) || title is null || Item(item.Id) is not ShelfItem current || current.Title is not null) return;
        var renamed = Rename(current, title);
        Update(item.Id, (ref ShelfItem i) =>
        {
            i.Title = title;
            i.Url = renamed ?? i.Url;
        });
    }

    public void NameUnnamed()
    {
        if (!settings.On(SettingKeys.NameImages) || !NamerIsReady()) return;
        foreach (var item in items.ToArray()) Name(item);
    }

    /// <summary>
    /// Gives a clipboard capture a file name that says what it is, since the name shows
    /// wherever the file is dropped, and returns where the file is now. Files in the user's own
    /// folders are never renamed.
    /// </summary>
    string? Rename(ShelfItem item, string title)
    {
        // A Snapario capture is left alone: its path is on the clipboard.
        if (!item.OwnsFile || item.Source == ShelfItem.Sources.Snapario || item.UsedAt is not null || dragging.Count != 0) return null;
        var target = ShelfDisk.Unused(PathText.Parent(item.Url), title, Path.GetExtension(item.Url).TrimStart('.'));
        try
        {
            File.Move(item.Url, target);
            return target;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
