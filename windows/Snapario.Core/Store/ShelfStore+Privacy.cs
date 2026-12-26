namespace Snapario.Core;

/// <summary>Finding and covering private details, by hand or by the rule for a site or app.</summary>
public sealed partial class ShelfStore
{
    /// <summary>
    /// Hides what is private in a picture at one level, or shows it again when it is hidden. The
    /// boxes stay on file either way, so going back and forth is instant. With
    /// <paramref name="onlyFound"/> covers drawn by hand are left as they are.
    /// </summary>
    public void TogglePrivateDetails(Guid id, PrivacyLevel level = PrivacyLevel.Details, bool onlyFound = false)
    {
        if (Item(id) is not ShelfItem item || item.Kind != ShelfItem.Kinds.Image) return;
        switch (item.PrivacyStep(level, onlyFound))
        {
            case ShelfItem.PrivacySteps.Show:
                Update(id, (ref ShelfItem i) =>
                {
                    var areas = i.Hidden ?? [];
                    i.Hidden = areas.Switching(areas.At(level, onlyFound), off: true);
                    // Asking to see it all again lets its words out too.
                    i.Guarded = null;
                    i.StampMarkup();
                });
                Show(level == PrivacyLevel.People ? "Names are showing." : "Private details are showing.");
                break;
            case ShelfItem.PrivacySteps.Search:
                SearchForPrivate(id, level, thenHide: true);
                break;
            default:
                HidePrivateDetails(id, level, onlyFound);
                break;
        }
    }

    /// <summary>Covers all that is on file at this level.</summary>
    void HidePrivateDetails(Guid id, PrivacyLevel level, bool onlyFound)
    {
        var areas = (Item(id)?.Hidden ?? []).At(level, onlyFound);
        if (areas.Length == 0)
        {
            Show(level == PrivacyLevel.People ? "No other names found." : "No private details found.");
            return;
        }
        Update(id, (ref ShelfItem i) =>
        {
            i.Hidden = i.Hidden?.Switching(areas, off: false);
            i.StampMarkup();
        });
        if (level == PrivacyLevel.People)
        {
            Show("Names and faces hidden.");
            return;
        }
        bool one = areas.Length == 1, swapped = areas.All(a => a.StandIn is not null);
        Show((one ? "1 private detail " : $"{areas.Length} private details ")
            + (!swapped ? "hidden." : one ? "swapped for a made-up one." : "swapped for made-up ones."));
    }

    /// <summary>
    /// Finds what is private in a picture and keeps the boxes, switched off. Done as each picture
    /// arrives, so hiding them later takes no time. Other people's names are looked for only
    /// when asked: that search goes over the whole picture for faces, which takes a few seconds.
    /// </summary>
    public void SearchForPrivate(Guid id, PrivacyLevel level = PrivacyLevel.Details, bool thenHide = false)
    {
        if (Item(id) is not ShelfItem item || item.Kind != ShelfItem.Kinds.Image || item.Searched.Contains(level)) return;
        if (level == PrivacyLevel.People) Show("Looking for names…");
        ui.Track(SearchAsync(item, id, level, thenHide));
    }

    async Task SearchAsync(ShelfItem item, Guid id, PrivacyLevel level, bool thenHide)
    {
        await ui.Yield();
        var found = await Find(level, item.Url).ConfigureAwait(false);
        await ui.Switch();
        if (found is null || Item(id) is not ShelfItem current)
        {
            if (thenHide) Show("Couldn’t check the picture. Hide private details yourself in Edit.");
            return;
        }
        var areas = (current.Hidden ?? []).SearchedAgain(level, found);
        Record(id, (ref ShelfItem i) =>
        {
            i.Searched |= level;
            i.Hidden = areas.Length == 0 ? null : areas;
        });
        if (thenHide) HidePrivateDetails(id, level, onlyFound: true);
        else if (!areas.Covered().SequenceEqual(current.Covered)) RefreshExport(id);
    }

    Task<List<HiddenArea>?> Find(PrivacyLevel levels, string path) => Task.Run(() => FindPrivate(levels, path));

    /// <summary>Decides what a held capture needs, hides it, and only then copies it.</summary>
    public void Release(Guid id, bool copy = true)
    {
        if (Item(id) is not ShelfItem item || item.AwaitingCheck != true) return;
        var levels = rules.Levels(item.SourceBundleID, item.SourceHost, Browser.IsOne(item.SourceBundleID));
        if (levels == PrivacyLevel.None)
        {
            // No rule after all: copied as any capture is, then searched as any is.
            Update(id, (ref ShelfItem i) => i.AwaitingCheck = null);
            if (Item(id) is ShelfItem current)
            {
                // What was marked or hidden while capturing never goes out bare.
                if (TakeCopyRequest(id, out _) && copy)
                {
                    if (current.KeepsWordsIn || current.Markers is { Length: > 0 }) CopyFinishedPicture(id);
                    else PutOnClipboard(current, current.Url);
                }
                SearchForPrivate(id);
            }
            return;
        }
        ui.Track(ReleaseAsync(item, id, levels, copy));
    }

    async Task ReleaseAsync(ShelfItem item, Guid id, PrivacyLevel levels, bool copy)
    {
        await ui.Yield();
        var found = await Find(levels, item.Url).ConfigureAwait(false);
        await ui.Switch();
        // It may have been let go meanwhile, when its rule was taken back.
        if (Item(id) is not { AwaitingCheck: true } current) return;
        // Not checked is not clean: it stays held, and is checked again at the next launch.
        if (found is null)
        {
            Show(PrivateDetails.CanFind(levels) ? "Couldn’t check for private details. Quit and reopen Snapario to try again."
                : "This PC can’t find names to hide, so nothing was copied. Take it off the list in Settings → Privacy.");
            return;
        }
        var known = current.Hidden ?? [];
        HiddenArea[] areas = [.. known, .. known.New(found)];
        // Through `Update`, so a picture still being drawn from before the check is overtaken and
        // never reaches the clipboard.
        Update(id, (ref ShelfItem i) =>
        {
            i.Hidden = areas.Length == 0 ? null : areas;
            i.Searched |= levels;
            i.Guarded = true;
            i.AwaitingCheck = null;
        });
        if (TakeCopyRequest(id, out _) && copy) CopyFinishedPicture(id, "Screenshot checked and copied.");
    }
}
