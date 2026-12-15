using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// The controls for one item, drawn on it while it is pointed at: remove in its top corner, and
/// along its bottom what is most often done to a picture before sending it. A picture too narrow
/// for those gets one button that opens its menu.
/// </summary>
static class ItemControls
{
    sealed record Action(string Title, string Glyph, System.Action Run, bool Dimmed = false, double Width = ButtonWidth);

    const double ButtonWidth = 26, ButtonHeight = 20;
    /// <summary>Shorter than this, the corner button would sit on the bottom ones.</summary>
    const double CornerHeight = 56;

    /// <param name="size">The size of the item on the shelf.</param>
    /// <param name="isLine">True for a file's line, where there is only removal, at the line's end.</param>
    public static Grid Make(ShelfItem item, ShelfStore store, Windows.Foundation.Size size, bool isLine, bool offersActions)
    {
        var cornered = !offersActions || size.Height >= CornerHeight;
        var view = new Grid
        {
            Width = size.Width,
            Height = size.Height,
            Padding = new Thickness(isLine ? 6 : 3),
        };
        var remove = new Action(item.OwnsFile ? "Move to Recycle Bin" : "Remove from Shelf", ShelfGlyphs.Close, () => store.Remove([item.Id]), Width: ButtonHeight);
        if (cornered)
        {
            var corner = Bar([remove]);
            corner.HorizontalAlignment = HorizontalAlignment.Right;
            corner.VerticalAlignment = isLine ? VerticalAlignment.Center : VerticalAlignment.Top;
            view.Children.Add(corner);
        }
        if (offersActions)
        {
            var wanted = Actions(item, store);
            var bottom = Bar(Fitting(item, store, cornered ? wanted : [.. wanted, remove], size));
            bottom.HorizontalAlignment = HorizontalAlignment.Center;
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            view.Children.Add(bottom);
        }
        return view;
    }

    static List<Action> Actions(ShelfItem item, ShelfStore store)
    {
        if (item.Kind == ShelfItem.Kinds.Video)
        {
            return
            [
                new Action("Play", ShelfGlyphs.Play, () => store.OnPreview?.Invoke(item)),
                new Action("Copy Key Frames", ShelfGlyphs.Photo, () => store.CopyKeyFrames(item.Id)),
            ];
        }
        var step = item.PrivacyStep();
        var privacy = new PrivacyToggle(step == ShelfItem.PrivacySteps.Show);
        var list = new List<Action>
        {
            new("Edit Picture", ShelfGlyphs.Edit, () => Notes.MarkerEditor.Open(store.Item(item.Id) ?? item, store)),
            new(privacy.Title, privacy.Glyph, () => store.TogglePrivateDetails(item.Id), Dimmed: step == ShelfItem.PrivacySteps.Nothing),
        };
        if (item.IsReadyPicture)
            list.Insert(0, new Action("Next Background", ShelfGlyphs.Sparkle, () => store.NextBackground([item.Id])));
        // Only captures that remember where they were taken can be taken again.
        if (item.CapturedArea is not null)
            list.Add(new Action("Capture Again", ShelfGlyphs.Refresh, () => store.OnCaptureAgain?.Invoke(item)));
        return list;
    }

    /// <summary>
    /// As many of the buttons as fit across the picture. Failing all, the last one that is least
    /// needed goes first, and then they all give way to the menu.
    /// </summary>
    static List<Action> Fitting(ShelfItem item, ShelfStore store, List<Action> wanted, Windows.Foundation.Size size)
    {
        var room = (int)((size.Width - 10) / ButtonWidth);
        if (wanted.Count <= room) return wanted;
        var main = wanted.Where(a => a.Title != "Capture Again").ToList();
        if (main.Count <= room) return main;
        var shown = main.Take(Math.Max(0, room - 1)).ToList();
        shown.Add(new Action("More", ShelfGlyphs.More, () => ItemMenu.Show([item], store, null)));
        return shown;
    }

    /// <summary>The dark bar that buttons on a picture sit in, so they read on any picture.</summary>
    static Border Bar(IEnumerable<Action> actions)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var action in actions)
        {
            row.Children.Add(Button(action));
        }
        return new Border
        {
            Background = Ui.Black(0.66),
            BorderBrush = Ui.White(0.16),
            BorderThickness = new Thickness(0.5),
            CornerRadius = new CornerRadius(100),
            Padding = new Thickness(1.5),
            Child = row,
        };
    }

    static Button Button(Action action)
    {
        var face = new Border
        {
            Width = action.Width,
            Height = ButtonHeight,
            CornerRadius = new CornerRadius(100),
            Background = Ui.White(0),
            Child = Ui.Glyph(action.Glyph, 11, Ui.White(action.Dimmed ? 0.45 : 1)),
        };
        var button = Ui.Plain(face, action.Run, hovering => face.Background = Ui.White(hovering ? 0.24 : 0));
        ToolTipService.SetToolTip(button, action.Title);
        AutomationProperties.SetName(button, action.Title);
        return button;
    }
}
