using System.Diagnostics;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Snapario.Core;
using Snapario.Platform;
using Windows.System;
using Windows.UI.Core;
using static Snapario.Platform.Native;
using Field = Microsoft.UI.Xaml.Controls.TextBox;
using Tools = Snapario.Notes.MarkupModel.Tools;

namespace Snapario.Notes;

/// <summary>
/// The picture editor: one picture on its background, just as it will be shared, with the tools under
/// it. Click a thing to mark it and type what is off, hide what is private, or change the
/// background. Every change is saved as it is made, and changes made on the shelf show up here, so
/// the window and the shelf never disagree.
/// </summary>
static class MarkerEditor
{
    static readonly Dictionary<Guid, EditorWindow> windows = [];

    /// <summary>True while an editor window is open, when the app must not restart for an update.</summary>
    public static bool HasOpen => windows.Count > 0 || SetLooks.HasOpen;

    /// <summary>Opens the editor for an item, sized to the picture. Another kind of file opens in its own app.</summary>
    public static void Open(ShelfItem item, ShelfStore store, Tools tool = Tools.Mark)
    {
        if (item.Kind != ShelfItem.Kinds.Image)
        {
            try { Process.Start(new ProcessStartInfo(item.Url) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or FileNotFoundException) { App.Beep(); }
            return;
        }
        if (windows.TryGetValue(item.Id, out var open))
        {
            open.Raise(tool);
            return;
        }
        Keep(item, new EditorWindow(item, store, tool));
    }

    /// <summary>Opens a picture for a closer look, over everything else in <paramref name="frame"/>. Escape or Space closes it.</summary>
    public static Window Preview(ShelfItem item, ShelfStore store, Core.Rect frame)
    {
        if (!windows.TryGetValue(item.Id, out var open)) return Keep(item, new EditorWindow(item, store, Tools.Mark, frame));
        open.Raise(Tools.Mark);
        return open;
    }

    static EditorWindow Keep(ShelfItem item, EditorWindow window)
    {
        windows[item.Id] = window;
        window.WhenClosed(() => windows.Remove(item.Id));
        return window;
    }
}

/// <summary>The window of one editor, which moves on to the copy when the picture is cropped.</summary>
sealed class EditorWindow : Window
{
    readonly ShelfStore store;
    /// <summary>The pictures being edited, last, after the ones it was cropped from.</summary>
    readonly List<MarkupModel> models = [];
    readonly bool preview;
    EditorContent? content;

    public EditorWindow(ShelfItem item, ShelfStore store, Tools tool, Core.Rect? preview = null)
    {
        this.store = store;
        this.preview = preview is not null;
        Title = item.Title ?? "Edit Picture";
        models.Add(new MarkupModel(store.Item(item.Id) ?? item, store) { Tool = tool });
        // Before the title bar's own, so that the marks are saved while everything is still there.
        this.WhenClosed(() =>
        {
            content?.Detach();
            content = null;
            // Windows can keep a closed window itself for good, but not its pictures with it.
            models.Clear();
        });
        Mount();
        if (preview is { } frame) Float(frame); else Place(item);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) content?.ReleaseKeys();
        };
        Activate();
        Chrome.MakeRoom(this);
        // The app lives in the tray, so Windows may not bring a new window to the front by itself.
        SetForegroundWindow(this.Handle());
    }

    /// <summary>Asked to open a picture that is already open: brings it forward.</summary>
    public void Raise(Tools tool)
    {
        if (tool != Tools.Mark && models[^1].Tool != tool) models[^1].Tool = tool;
        Activate();
        Chrome.MakeRoom(this);
        SetForegroundWindow(this.Handle());
    }

    /// <summary>Shows the picture last in the list, and lets go of the one before.</summary>
    void Mount()
    {
        content?.Detach();
        var model = models[^1];
        model.OnCropped = GoOn;
        content = new EditorContent(model, () => Close(), preview);
        Content = content;
        Chrome.ApplyTheme(this);
    }

    void GoOn(ShelfItem copy)
    {
        models.Add(new MarkupModel(copy, store, uncrop: () =>
        {
            models.RemoveAt(models.Count - 1);
            models[^1].ComeBack();
            // Once the editor has left it, or it would close along with its picture.
            DispatcherQueue.TryEnqueue(() => store.Remove([copy.Id]));
            Mount();
        }));
        Mount();
    }

    void Float(Core.Rect frame)
    {
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
        AppWindow.MoveAndResize(new Windows.Graphics.RectInt32((int)frame.X, (int)frame.Y, (int)frame.Width, (int)frame.Height));
    }

    /// <summary>Sizes the window to the picture, on the screen the pointer is on, and puts it in the middle.</summary>
    void Place(ShelfItem item)
    {
        var screen = Screen.UnderPointer() ?? Screen.All().FirstOrDefault();
        if (screen is null) return;
        var aspect = (double)(item.PixelWidth ?? 16) / Math.Max(item.PixelHeight ?? 10, 1);
        const double pictureHeight = 600;
        var width = Math.Min(Math.Max(pictureHeight * aspect, 640), 1180) + 48;
        // The tools with the room above them, and the title bar.
        var height = pictureHeight + 136 + 32;
        var work = screen.WorkArea;
        if (AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)Math.Min(460 * screen.Scale, work.Width);
            presenter.PreferredMinimumHeight = (int)Math.Min(360 * screen.Scale, work.Height);
        }
        // First onto the screen, so that its scale is the window's, then to size.
        AppWindow.Move(new Windows.Graphics.PointInt32((int)work.X + 80, (int)work.Y + 80));
        double w = Math.Min(width * screen.Scale, work.Width - 40), h = Math.Min(height * screen.Scale, work.Height - 80);
        AppWindow.ResizeClient(new Windows.Graphics.SizeInt32((int)w, (int)h));
        var outer = AppWindow.Size;
        double left = work.X + Math.Max((work.Width - outer.Width) / 2, 0), top = work.Y + Math.Max((work.Height - outer.Height) / 2, 0);
        // In the middle, or beside the shelf, which floats over every window and would cover a part of it.
        var shelf = App.Current!.Panel.IsShown ? App.Current.Panel.Frame : Core.Rect.Null;
        if (shelf.Intersects(new Core.Rect(left, top, outer.Width, outer.Height)))
        {
            var gap = 12 * screen.Scale;
            double before = shelf.X - gap - work.X, after = work.X + work.Width - (shelf.X + shelf.Width + gap), room = Math.Max(before, after);
            if (room >= 700 * screen.Scale)
            {
                if (outer.Width > room)
                {
                    AppWindow.Resize(new Windows.Graphics.SizeInt32((int)room, outer.Height));
                    outer = AppWindow.Size;
                }
                left = before >= after ? Math.Min(left, shelf.X - gap - outer.Width) : Math.Max(left, shelf.X + shelf.Width + gap);
            }
        }
        AppWindow.Move(new Windows.Graphics.PointInt32((int)left, (int)top));
    }
}

/// <summary>
/// What fills the editor's window: the actions, the picture and the tools. Keys are watched here, since
/// the text field of a note swallows them before the window sees them.
/// </summary>
sealed class EditorContent : Grid
{
    readonly MarkupModel model;
    readonly Action close;
    readonly PictureZoom zoom = new();
    readonly EditorPicture picture;
    readonly EditorActions actions;
    readonly EditorBar bar;
    readonly bool preview;
    bool started, detached, drawing, siteIcon;
    Request? rendered;

    ShelfStore Store => model.Store;

    public EditorContent(MarkupModel model, Action close, bool preview)
    {
        this.model = model;
        this.preview = preview;
        this.close = close;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        actions = new EditorActions(model, zoom, close) { Margin = new Thickness(18, 8, 18, 0) };
        picture = new EditorPicture(model, zoom) { Margin = new Thickness(0, 10, 0, 0) };
        bar = new EditorBar(model) { Margin = new Thickness(0, 14, 0, 18) };
        SetRow(actions, 0);
        SetRow(picture, 1);
        SetRow(bar, 2);
        Children.Add(actions);
        Children.Add(picture);
        Children.Add(bar);

        model.Changed += OnModel;
        model.EditingChanged += OnEditing;
        zoom.Changed += OnZoom;
        Store.Changed += OnStore;
        PreviewKeyDown += Pressing;
        PreviewKeyUp += Releasing;
        Loaded += (_, _) => Start();
    }

    // What is shown

    async void Start()
    {
        if (started || detached) return;
        started = true;
        picture.Focus(FocusState.Programmatic);
        RefreshIcon();
        Draw();
        var url = model.Item.Url;
        var small = await Task.Run(() => Upright.Image(url, 480));
        if (detached) return;
        model.SetSmall(small);
        var found = await MarkupModel.ThingsIn(url);
        if (detached) return;
        model.Learn(found.Boxes, found.Size, found.Picture);
    }

    void OnModel()
    {
        if (detached) return;
        actions.Update();
        bar.Update();
        picture.Refresh();
        Draw();
    }

    /// <summary>What was typed is saved a moment after the note closes, not in the middle of what closed it.</summary>
    void OnEditing() => DispatcherQueue.TryEnqueue(() =>
    {
        if (!detached) model.Save();
    });

    void OnZoom()
    {
        if (detached) return;
        actions.Update();
        picture.Refresh();
        Draw();
    }

    /// <summary>The shelf can hide and show details too, or change the background, while this window is open.</summary>
    void OnStore()
    {
        if (detached) return;
        if (Store.Item(model.Item.Id) is not { } saved)
        {
            close();
            return;
        }
        // The store can change export settings and assets independently of the editor.
        rendered = null;
        model.FollowHidden(saved.Hidden);
        model.Follow(saved.Frame);
        RefreshIcon();
        actions.Update();
        bar.Update();
        Draw();
    }

    void RefreshIcon()
    {
        var options = Store.Exports.Options;
        siteIcon = model.Item.SourceHost is { } host && options.Favicons is { } folder
            && CaptureStrip.SourceIcon.Favicon(host, folder, options.Projects) is not null;
    }

    /// <summary>All that changes how the picture is drawn. Marks are drawn on top, so they are not part of it.</summary>
    sealed record Request(ShelfItem Item, bool Bare, string[]? Strip, bool HasSiteIcon, int Pixels)
    {
        /// <summary>A crop is picked from the whole picture, without its background.</summary>
        public bool Same(Request other) =>
            Item.Covered.SequenceEqual(other.Item.Covered) && Item.Frame == other.Item.Frame
            && Item.DesktopImage == other.Item.DesktopImage && Item.AwaitingCheck == other.Item.AwaitingCheck
            && Bare == other.Bare && (Strip is null) == (other.Strip is null) && (Strip ?? []).SequenceEqual(other.Strip ?? [])
            && HasSiteIcon == other.HasSiteIcon && Pixels == other.Pixels;
    }

    Request Wanted()
    {
        var item = Store.Item(model.Item.Id) ?? model.Item;
        item.Hidden = model.Hidden.Count == 0 ? null : [.. model.Hidden];
        item.Frame = model.Look;
        return new Request(item, model.Tool == Tools.Crop, item.Strip, siteIcon, zoom.Pixels(XamlRoot?.RasterizationScale ?? 1));
    }

    /// <summary>
    /// Draws the picture as it will be shared. While one is being drawn newer requests wait, and only
    /// the last of them is drawn next, so it keeps up with a slider.
    /// </summary>
    async void Draw()
    {
        if (drawing) return;
        drawing = true;
        try
        {
            while (!detached)
            {
                var now = Wanted();
                if (rendered is not null && now.Same(rendered)) break;
                rendered = now;
                var options = await Store.Exports.Presentation(now.Item);
                var made = await Task.Run(() => Build(now, options));
                if (detached || rendered is null || !now.Same(Wanted()))
                {
                    made?.Dispose();
                    rendered = null;
                    continue;
                }
                picture.Stage = made;
                if (made is null) { rendered = null; break; }
            }
        }
        finally { drawing = false; }
    }

    static Stage? Build(Request now, Annotator.Options options)
    {
        var item = now.Item;
        if (item.AwaitingCheck == true) return null;
        if (!now.Bare && Annotator.Stage(item, options, now.Pixels) is { } made)
            return new Stage(made.Image, item.Covered, item.Frame?.Background, made.Place);
        return Redactor.Picture(item.Url, item.Covered, now.Pixels) is { } plain ? new Stage(plain, item.Covered, null) : null;
    }

    // Keys

    static bool Held(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);

    /// <summary>True when the event came from this window's own content, and not from a menu or a dialog over it.</summary>
    bool Inside(object? source)
    {
        for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (ReferenceEquals(node, this)) return true;
        return false;
    }

    void Pressing(object sender, KeyRoutedEventArgs e)
    {
        if (detached || !Inside(e.OriginalSource)) return;
        if (Pressed(e.Key, Chrome.CtrlHeld, Held(VirtualKey.Shift), again: e.KeyStatus.WasKeyDown)) e.Handled = true;
    }

    void Releasing(object sender, KeyRoutedEventArgs e)
    {
        if (!detached && zoom.KeyUp(e.Key)) e.Handled = true;
    }

    public void ReleaseKeys() => zoom.ReleaseKeys();

    /// <summary>True when the key was taken.</summary>
    bool Pressed(VirtualKey key, bool ctrl, bool shift, bool again)
    {
        // Ctrl+Enter ends the edit, whatever else is going on.
        if (key == VirtualKey.Enter && ctrl)
        {
            actions.Finish(close);
            return true;
        }
        if (key == VirtualKey.S && ctrl)
        {
            if (!again) actions.SaveAs();
            return true;
        }
        if (key is VirtualKey.Space or VirtualKey.Enter && Chrome.IsOnButton(XamlRoot)) return false;
        // Delete takes the open mark away, when the keyboard is not in its note.
        if (key == VirtualKey.Delete && !ctrl && model.Open is { } mark && FocusManager.GetFocusedElement(XamlRoot) is not Field)
        {
            model.Remove(mark);
            return true;
        }
        if (model.Open is { } open)
        {
            // While a note is being typed the keys are the field's, but for those that end it and
            // those that zoom. Until it has words, Space, Ctrl+Z and Ctrl+Y are about the picture.
            var empty = open.Note.Length == 0;
            var undoes = ctrl && key is VirtualKey.Z or VirtualKey.Y;
            if (!(empty && (key == VirtualKey.Space || undoes) || ctrl && !undoes)) return model.EndNote(key);
        }
        if (model.Tool == Tools.Crop && key == VirtualKey.Escape)
        {
            model.EndCrop();
            return true;
        }
        if (preview && !ctrl && (key == VirtualKey.Escape || key == VirtualKey.Space && zoom.Scale == zoom.Home))
        {
            // The Space that opened it may still be down.
            if (!again) close();
            return true;
        }
        if (key == VirtualKey.Enter && !ctrl && bar.Confirm()) return true;
        if (zoom.KeyDown(key, ctrl)) return true;
        // Ctrl+Z takes back the last change, Ctrl+Shift+Z or Ctrl+Y puts it back. While a note is being
        // typed it undoes typing instead. Matched by letter, not by key position.
        if (ctrl && key == VirtualKey.Z)
        {
            if (shift) model.Redo(); else model.Undo();
            return true;
        }
        if (ctrl && key == VirtualKey.Y)
        {
            model.Redo();
            return true;
        }
        return false;
    }

    /// <summary>Saves what is left, copies the finished picture if it was changed, and stops listening.</summary>
    public void Detach()
    {
        if (detached) return;
        detached = true;
        model.Changed -= OnModel;
        model.EditingChanged -= OnEditing;
        zoom.Changed -= OnZoom;
        Store.Changed -= OnStore;
        zoom.Stop();
        picture.Detach();
        model.Save();
        model.KeepLook();
        if (model.Edited) Store.CopyFinishedPicture(model.Item.Id);
    }
}
