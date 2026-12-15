using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Platform.Native;

namespace Snapario.Store;

/// <summary>
/// Watches the clipboard for copied images, such as a screenshot the Snipping Tool or Print Screen
/// put there, and hands each one over as PNG so it can be dragged as a file.
/// </summary>
sealed class ClipboardWatcher : IDisposable
{
    readonly Action<byte[], int, int> onImage;
    readonly uint png = RegisterClipboardFormat("PNG");
    /// <summary>Password managers and the clipboard history mark secrets with these. Never read such a clipboard.</summary>
    readonly uint[] privateFormats =
    [
        RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing"),
        RegisterClipboardFormat("Clipboard Viewer Ignore"),
    ];
    readonly uint noHistory = RegisterClipboardFormat("CanIncludeInClipboardHistory");
    /// <summary>Snapario's own copies come back as a change too; they carry this mark.</summary>
    public static readonly uint OwnMark = RegisterClipboardFormat("Snapario.Own");

    /// <summary>
    /// How long a change rests before it is read. An app that copies often opens the clipboard again
    /// at once, to flush what it put there; holding the clipboard then, and asking that app for its
    /// picture, makes its copy fail.
    /// </summary>
    static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(250);
    const int Tries = 4;
    readonly DispatcherQueueTimer wait;
    int triesLeft;

    public ClipboardWatcher(Action<byte[], int, int> onImage)
    {
        this.onImage = onImage;
        wait = App.Current!.Queue.CreateTimer();
        wait.Interval = Settle;
        wait.IsRepeating = false;
        wait.Tick += (_, _) => Check();
        MessageWindow.Shared.ClipboardChanged += Changed;
        AddClipboardFormatListener(MessageWindow.Shared.Handle);
    }

    void Changed()
    {
        triesLeft = Tries;
        wait.Stop();
        wait.Start();
    }

    void Check()
    {
        if (!OpenClipboard(MessageWindow.Shared.Handle))
        {
            // Someone else has it open: look again in a moment.
            if (--triesLeft > 0) wait.Start();
            return;
        }
        byte[]? data = null;
        try
        {
            // Only a bare image counts. Copied files are already files, and an image that comes
            // with text is a copy from a document or spreadsheet, not a capture.
            if (IsClipboardFormatAvailable(CF_HDROP) || IsClipboardFormatAvailable(CF_UNICODETEXT)
                || IsClipboardFormatAvailable(OwnMark) || privateFormats.Any(IsClipboardFormatAvailable)
                || IsClipboardFormatAvailable(noHistory)) return;
            data = Read(png) is byte[] encoded ? encoded : Dib(Read(CF_DIBV5) ?? Read(CF_DIB));
        }
        finally { CloseClipboard(); }
        if (data is null || PixelImage.Decode(data) is not PixelImage image) return;
        if (image.Encoded(ImageFormat.Png) is byte[] pngData) onImage(pngData, image.Width, image.Height);
    }

    static byte[]? Read(uint format)
    {
        if (!IsClipboardFormatAvailable(format)) return null;
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero) return null;
        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            var bytes = new byte[(int)GlobalSize(handle)];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { GlobalUnlock(handle); }
    }

    /// <summary>A device-independent bitmap from the clipboard as a .bmp file, which the decoder reads.</summary>
    static byte[]? Dib(byte[]? dib)
    {
        if (dib is null || dib.Length < 40) return null;
        var headerSize = BitConverter.ToInt32(dib, 0);
        var bitCount = BitConverter.ToInt16(dib, 14);
        var compression = BitConverter.ToInt32(dib, 16);
        var colors = BitConverter.ToInt32(dib, 32);
        // Bit fields follow a plain header as three masks; a palette follows for 8 bits or fewer.
        var masks = headerSize == 40 && compression == 3 ? 12 : 0;
        var palette = (colors == 0 && bitCount <= 8 ? 1 << bitCount : colors) * 4;
        var file = new byte[14 + dib.Length];
        file[0] = (byte)'B';
        file[1] = (byte)'M';
        BitConverter.GetBytes(file.Length).CopyTo(file, 2);
        BitConverter.GetBytes(14 + headerSize + masks + palette).CopyTo(file, 10);
        dib.CopyTo(file, 14);
        return file;
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(MessageWindow.Shared.Handle);
        MessageWindow.Shared.ClipboardChanged -= Changed;
        wait.Stop();
    }
}
