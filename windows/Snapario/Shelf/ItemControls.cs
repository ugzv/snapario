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

    const double ButtonWidth = 28, ButtonHeight = 22;
    // Keep the middle of the picture free for a drag or a double-click.
    const double RoomForTools = 68;

    /// <param name="size">The size of the item on the shelf.</param>
    /// <param name="isLine">True for a file's line, where there is only removal, at the line's end.</param>
    public static Grid Make(ShelfItem item, ShelfStore store, Windows.Foundation.Size size, bool isLine, bool offersActions)
    {
        var view = new Grid
        {
            Width = size.Width,
            Height = size.Height,
            Padding = new Thickness(isLine ? 6 : 3),
        };
        // Ctrl-click picks a picture out anywhere on it, and these cover much of a small one.
        void select() => store.ToggleSelection(item.Id);
        if (offersActions && size.Height < RoomForTools)
        {
            // A whole toolbar would cover a short picture. Very small pictures keep their
            // right-click menu and the entire surface stays available for dragging.
            if (size.Width >= 62)
            {
                var menu = Bar([More(item, store)], select);
                menu.HorizontalAlignment = HorizontalAlignment.Right;
                menu.VerticalAlignment = VerticalAlignment.Top;
                view.Children.Add(menu);
            }
            return view;
        }
        var remove = new Action("Remove from Shelf", ShelfGlyphs.Close, () => store.Clear([item.Id]), Width: ButtonHeight);
        var corner = Bar([remove], select);
        corner.HorizontalAlignment = HorizontalAlignment.Right;
        corner.VerticalAlignment = isLine ? VerticalAlignment.Center : VerticalAlignment.Top;
        view.Children.Add(corner);
        if (offersActions)
        {
            var bottom = Bar(Fitting(item, store, size), select);
            bottom.HorizontalAlignment = HorizontalAlignment.Center;
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            view.Children.Add(bottom);
        }
        return view;
    }

    static Action More(ShelfItem item, ShelfStore store) =>
        new("More", ShelfGlyphs.More, () => ItemMenu.Show([item], store, null), Width: ButtonHeight);

    static List<Action> Actions(ShelfItem item, ShelfStore store)
    {
        if (item.Kind == ShelfItem.Kinds.Video)
        {
            return
            [
                new Action("Play", ShelfGlyphs.Play, () => store.OnPreview?.Invoke(item)),
                new Action("Copy as Pictures", ShelfGlyphs.Photo, () => store.CopyKeyFrames(item.Id)),
            ];
        }
        var step = item.PrivacyStep();
        var privacy = new PrivacyToggle(step == ShelfItem.PrivacySteps.Show);
        var list = new List<Action>
        {
            new("Edit", ShelfGlyphs.Edit, () => Notes.MarkerEditor.Open(store.Item(item.Id) ?? item, store)),
            new(privacy.Title, privacy.Glyph, () => store.TogglePrivateDetails(item.Id), Dimmed: step == ShelfItem.PrivacySteps.Nothing),
        };
        if (item.IsReadyPicture)
            list.Insert(0, new Action("Next Background", ShelfGlyphs.Palette, () => store.NextBackground([item.Id])));
        return list;
    }

    /// <summary>
    /// As many of the buttons as fit across the picture. Failing all, the last one that is least
    /// needed goes first, and then they all give way to the menu.
    /// </summary>
    static List<Action> Fitting(ShelfItem item, ShelfStore store, Windows.Foundation.Size size)
    {
        var room = (int)((size.Width - 12) / ButtonWidth);
        var wanted = Actions(item, store);
        if (wanted.Count > room) return [.. wanted.Take(Math.Max(0, room - 1)), More(item, store)];
        if (item.CapturedArea is not null && wanted.Count < room)
            wanted.Add(new Action("Take Again", ShelfGlyphs.Refresh, () => store.OnCaptureAgain?.Invoke(item)));
        return wanted;
    }

    /// <summary>The dark bar that buttons on a picture sit in, so they read on any picture.</summary>
    static Border Bar(IEnumerable<Action> actions, System.Action select)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var action in actions)
        {
            row.Children.Add(Button(action, select));
        }
        return new Border
        {
            Background = Ui.Rgb(24, 24, 26, 0.84),
            BorderBrush = Ui.White(0.23),
            BorderThickness = new Thickness(0.5),
            // WinUI stretches an oversized radius into an ellipse on wide toolbars.
            CornerRadius = new CornerRadius(ButtonHeight / 2 + 2),
            Padding = new Thickness(1.5),
            Child = row,
        };
    }

    static Button Button(Action action, System.Action select)
    {
        var face = new Border
        {
            Width = action.Width,
            Height = ButtonHeight,
            CornerRadius = new CornerRadius(ButtonHeight / 2),
            Background = Ui.White(0),
            Child = Ui.Art(action.Glyph, 16, Ui.White(action.Dimmed ? 0.55 : 1)),
        };
        var button = Ui.Plain(face, () => (Capture.CaptureNative.Ctrl ? select : action.Run)(), hovering => face.Background = Ui.White(hovering ? 0.24 : 0));
        ToolTipService.SetToolTip(button, action.Title);
        AutomationProperties.SetName(button, action.Title);
        return button;
    }
}
