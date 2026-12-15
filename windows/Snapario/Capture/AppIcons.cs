using System.Runtime.InteropServices;
using SkiaSharp;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>The icon a program has in Explorer, for the label that names a window.</summary>
static class AppIcons
{
    static readonly Dictionary<string, SKImage?> cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The icon of the program at <paramref name="path"/>, or null when it has none. Use it from one thread.</summary>
    public static SKImage? Of(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (cache.TryGetValue(path, out var known)) return known;
        SKImage? image = null;
        try { image = Read(path); }
        catch (Exception e) when (e is COMException or ArgumentException or OverflowException) { }
        return cache[path] = image;
    }

    static SKImage? Read(string path)
    {
        var info = new SHFILEINFO();
        if (SHGetFileInfo(path, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_ICON) == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            if (!GetIconInfo(info.hIcon, out var icon)) return null;
            try
            {
                if (icon.hbmColor == IntPtr.Zero) return null;
                if (GetObject(icon.hbmColor, Marshal.SizeOf<BITMAP>(), out var bitmap) == 0) return null;
                int w = bitmap.bmWidth, h = bitmap.bmHeight;
                if (w <= 0 || h <= 0 || w > 512 || h > 512) return null;
                var colors = Bits(icon.hbmColor, w, h);
                if (colors is null) return null;
                // An icon from before alpha has none, and a mask says what is clear.
                var hasAlpha = false;
                for (var i = 3; i < colors.Length && !hasAlpha; i += 4) hasAlpha = colors[i] != 0;
                if (!hasAlpha)
                {
                    var mask = icon.hbmMask == IntPtr.Zero ? null : Bits(icon.hbmMask, w, h);
                    for (var i = 0; i < colors.Length; i += 4) colors[i + 3] = mask is not null && mask[i] != 0 ? (byte)0 : (byte)255;
                }
                return SKImage.FromPixelCopy(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Unpremul), colors);
            }
            finally
            {
                if (icon.hbmColor != IntPtr.Zero) DeleteObject(icon.hbmColor);
                if (icon.hbmMask != IntPtr.Zero) DeleteObject(icon.hbmMask);
            }
        }
        finally { DestroyIcon(info.hIcon); }
    }

    /// <summary>A bitmap's pixels as 32 bits each: blue, green, red, alpha, rows from the top.</summary>
    static byte[]? Bits(IntPtr bitmap, int w, int h)
    {
        var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var screen = GetDC(IntPtr.Zero);
        try
        {
            var bits = new byte[w * h * 4];
            return GetDIBits(screen, bitmap, 0, (uint)h, bits, ref header, 0) == h ? bits : null;
        }
        finally { ReleaseDC(IntPtr.Zero, screen); }
    }

    const uint SHGFI_ICON = 0x100;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ICONINFO
    {
        public bool fIcon;
        public uint xHotspot, yHotspot;
        public IntPtr hbmMask, hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] static extern int GetObject(IntPtr handle, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER info, uint usage);
}
