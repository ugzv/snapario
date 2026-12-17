using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Snapario.Core;
using Snapario.Platform;
using Windows.Graphics;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.System;
using static Snapario.Platform.Native;

namespace Snapario.Shelf;

/// <summary>The large look at one item, opened with Space while it is pointed at or from its menu.</summary>
sealed class ShelfPreview
{
    /// <summary>The id the Space shortcut is registered under, among those of the other shortcuts.</summary>
    const int KeyId = 0x5350;

    readonly ShelfPanel shelf;
    Window? window;
    MediaPlayer? player;
    CancellationTokenSource? timeout;
    Guid? pointed;
    bool keyOn;
    int preview;

    public ShelfPreview(ShelfPanel shelf)
    {
        this.shelf = shelf;
        MessageWindow.Shared.HotKey += id =>
        {
            if (id == KeyId && keyOn) Pressed();
        };
    }

    public bool IsOpen => window is not null;

    /// <summary>
    /// Space, taken only while the pointer is over a picture. The shelf must leave keyboard focus
    /// with the destination app during an ordinary drag.
    /// </summary>
    public void Point(ShelfItem? item)
    {
        var id = item is { IsReadyPicture: true } ? item?.Id : null;
        if (pointed == id) return;
        StopPointing();
        if (id is not Guid wanted || !shelf.IsShown || IsOpen) return;
        pointed = wanted;
        // A parked pointer must not keep taking spaces from another app.
        var cancel = timeout = new CancellationTokenSource();
        var queue = App.Current!.Queue;
        _ = Task.Delay(TimeSpan.FromSeconds(3), cancel.Token).ContinueWith(t =>
        {
            if (!t.IsCanceled) queue.TryEnqueue(StopPointing);
        });
        keyOn = RegisterHotKey(MessageWindow.Shared.Handle, KeyId, MOD_NOREPEAT, 0x20);
    }

    public void StopPointing()
    {
        timeout?.Cancel();
        timeout = null;
        if (keyOn) UnregisterHotKey(MessageWindow.Shared.Handle, KeyId);
        keyOn = false;
        pointed = null;
    }

    void Pressed()
    {
        var id = pointed;
        StopPointing();
        if (!shelf.IsShown || shelf.HoveredRow is not { } row || id is not Guid wanted) return;
        if (shelf.Store.Item(wanted) is ShelfItem item && row.PointedItemId == wanted) Show(item, shelf.Store);
    }

    public async void Show(ShelfItem item, ShelfStore store)
    {
        StopPointing();
        if (item.Kind == ShelfItem.Kinds.File || item.AwaitingCheck == true) return;
        Close();
        var request = preview;
        if (item.Kind == ShelfItem.Kinds.Image) await store.WaitForExports([item]);
        if (request != preview || store.Item(item.Id) is not ShelfItem current) return;
        item = current;
        // What the shelf would send: a picture with parts to hide is never shown whole.
        string? file = item.Kind == ShelfItem.Kinds.Video ? item.Url : store.FileFor(item);
        if (file is null)
        {
            store.Show("The picture isn’t ready. Try again in a moment.");
            return;
        }
        var screen = shelf.Screen ?? Screen.UnderPointer() ?? Screen.All()[0];
        var scale = screen.Scale;
        var visible = screen.WorkArea;
        var size = new Size(Math.Min(visible.Width / scale * 0.84, 1200), Math.Min(visible.Height / scale * 0.86, 900));
        if (item.Kind == ShelfItem.Kinds.Video && item.TrueSize(1) is Size pixels && pixels.Width > 0 && pixels.Height > 0)
        {
            var fit = Math.Min(size.Width / pixels.Width, size.Height / pixels.Height);
            size = new Size(Math.Max(pixels.Width * fit, 320), Math.Max(pixels.Height * fit, 180));
        }
        var made = new Window { Title = item.OutgoingTitle };
        window = made;
        made.SystemBackdrop = new MicaBackdrop();
        if (made.AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsAlwaysOnTop = true;
        if (item.Kind == ShelfItem.Kinds.Video)
        {
            player = new MediaPlayer { Source = MediaSource.CreateFromUri(new Uri(file)), AutoPlay = true };
            made.Content = new MediaPlayerElement { AreTransportControlsEnabled = true, Stretch = Stretch.Uniform };
            ((MediaPlayerElement)made.Content).SetMediaPlayer(player);
        }
        else
        {
            made.Content = new Grid
            {
                Padding = new Thickness(12),
                Children = { new Image { Source = new BitmapImage(new Uri(file)), Stretch = Stretch.Uniform } },
            };
        }
        Chrome.MatchTitleBar(made);
        // Escape closes it, as it does on the Mac.
        ((UIElement)made.Content).KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape) { made.Close(); e.Handled = true; }
        };
        made.Closed += (_, _) =>
        {
            player?.Pause();
            player?.Dispose();
            player = null;
            if (window == made) window = null;
        };
        var w = (int)(size.Width * scale);
        var h = (int)(size.Height * scale);
        made.AppWindow.MoveAndResize(new RectInt32((int)(visible.MidX - w / 2), (int)(visible.MidY - h / 2), w, h));
        made.Activate();
    }

    public void Close()
    {
        preview++;
        var closing = window;
        window = null;
        closing?.Close();
    }
}
