using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;
using FontWeights = Microsoft.UI.Text.FontWeights;

namespace Snapario.Shelf;

/// <summary>
/// The controls for one item, drawn on it while it is pointed at: remove in its top corner, and
/// along its bottom what is most often done to a picture before sending it. A picture too narrow
/// for those gets one button that opens its menu.
/// </summary>
static class ItemControls
{
    sealed record Action(string Title, string Glyph, System.Action Run, bool Dimmed = false, double Width = ButtonWidth, double Height = ButtonHeight);

    const double ButtonWidth = 28, ButtonHeight = 22;
    /// <summary>The menu button's side on a small picture, of which it would otherwise cover much.</summary>
    const double SmallButton = 18;
    // Keep the middle of the picture free for a drag or a double-click.
    const double RoomForTools = 68;
    /// <summary>What a bar takes of a picture's edge, and a little air.</summary>
    const double BarRoom = ButtonHeight + 8;

    /// <param name="size">The size of the item on the shelf.</param>
    /// <param name="isLine">True for a file's line, where there is only removal, at the line's end.</param>
    /// <param name="room">The room to the left and right of the item, for a button's name to reach into.</param>
    public static Grid Make(ShelfItem item, ShelfStore store, Windows.Foundation.Size size, bool isLine, bool offersActions, (double Left, double Right) room)
    {
        var view = new Grid
        {
            Width = size.Width,
            Height = size.Height,
            Padding = new Thickness(isLine ? 6 : 3),
        };
        // The pointed button's name, at once: Windows' own hint comes late.
        var text = Ui.Text("", 11, FontWeights.Medium, Ui.White());
        var name = new Border
        {
            Background = Ui.Black(0.66), BorderBrush = Ui.White(0.16), BorderThickness = new Thickness(0.5),
            CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 3),
            Child = text, Visibility = Visibility.Collapsed,
        };
        // A canvas does not cut what reaches out of it.
        var names = new Canvas { IsHitTestVisible = false, Margin = new Thickness(-view.Padding.Left), Children = { name } };
        void point(string title, bool inside)
        {
            if (!inside)
            {
                if (text.Text == title) name.Visibility = Visibility.Collapsed;
                return;
            }
            text.Text = title;
            name.Visibility = Visibility.Visible;
            name.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
            var (width, height) = (name.DesiredSize.Width, name.DesiredSize.Height);
            // No further out than the row goes, and clear of the buttons.
            var over = Math.Max(0, (width - size.Width) / 2);
            Canvas.SetLeft(name, (size.Width - width) / 2 + Math.Max(0, over - room.Left) - Math.Max(0, over - room.Right));
            Canvas.SetTop(name, isLine ? size.Height - height : offersActions && size.Height < RoomForTools ? BarRoom : size.Height - BarRoom - height);
        }
        // Ctrl-click picks a picture out anywhere on it, and these cover much of a small one.
        void select() => store.ToggleSelection(item.Id);
        if (offersActions && size.Height < RoomForTools)
        {
            // A whole toolbar would cover a short picture. Very small pictures keep their
            // right-click menu and the entire surface stays available for dragging.
            if (size.Width >= 62)
            {
                var menu = Bar([More(item, store) with { Width = SmallButton, Height = SmallButton }], select, point);
                menu.HorizontalAlignment = HorizontalAlignment.Right;
                menu.VerticalAlignment = VerticalAlignment.Top;
                view.Children.Add(menu);
                view.Children.Add(names);
            }
            return view;
        }
        var remove = new Action("Remove from Shelf", ShelfGlyphs.Close, () => store.Clear([item.Id]), Width: ButtonHeight);
        var corner = Bar([remove], select, point);
        corner.HorizontalAlignment = HorizontalAlignment.Right;
        corner.VerticalAlignment = isLine ? VerticalAlignment.Center : VerticalAlignment.Top;
        view.Children.Add(corner);
        if (offersActions)
        {
            var bottom = Bar(Fitting(item, store, size), select, point);
            bottom.HorizontalAlignment = HorizontalAlignment.Center;
            bottom.VerticalAlignment = VerticalAlignment.Bottom;
            view.Children.Add(bottom);
        }
        view.Children.Add(names);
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
    static Border Bar(IReadOnlyList<Action> actions, System.Action select, Action<string, bool> point)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var action in actions)
        {
            row.Children.Add(Button(action, select, point));
        }
        return new Border
        {
            Background = Ui.Rgb(24, 24, 26, 0.84),
            BorderBrush = Ui.White(0.23),
            BorderThickness = new Thickness(0.5),
            // WinUI stretches an oversized radius into an ellipse on wide toolbars.
            CornerRadius = new CornerRadius((actions.Count > 0 ? actions[0].Height : ButtonHeight) / 2 + 2),
            Padding = new Thickness(1.5),
            Child = row,
        };
    }

    static Button Button(Action action, System.Action select, Action<string, bool> point)
    {
        var face = new Border
        {
            Width = action.Width,
            Height = action.Height,
            CornerRadius = new CornerRadius(action.Height / 2),
            Background = Ui.White(0),
            BackgroundTransition = Capture.Calm.On ? null : new BrushTransition { Duration = TimeSpan.FromMilliseconds(120) },
            Child = Ui.Art(action.Glyph, action.Height < ButtonHeight ? 12 : 16, Ui.White(action.Dimmed ? 0.55 : 1)),
        };
        var button = Ui.Plain(face, () => (Capture.CaptureNative.Ctrl ? select : action.Run)(), hovering =>
        {
            face.Background = Ui.White(hovering ? 0.24 : 0);
            point(action.Title, hovering);
        });
        AutomationProperties.SetName(button, action.Title);
        return button;
    }
}
