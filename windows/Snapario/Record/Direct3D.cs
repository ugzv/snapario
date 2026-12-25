using System.Runtime.InteropServices;
using Windows.Graphics.DirectX.Direct3D11;
using WinRT;

namespace Snapario.Record;

/// <summary>
/// The few Direct3D 11 calls a recording needs: a device shared with the screen capture and the
/// video encoder, pictures to copy a part of each frame into, and the bridges between those
/// pictures and Windows' own surface type. No package wraps them: calls go straight through the
/// objects' function tables (slot numbers are the order of the methods in d3d11.h).
///
/// Every call here that touches the device's context takes <see cref="Gate"/> first. The device
/// itself is switched to multithread-safe, as the video encoder uses it from its own threads.
/// </summary>
sealed unsafe class Direct3D : IDisposable
{
    static readonly Guid DxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    static readonly Guid DxgiSurface = new("cafcb56c-6ac3-4889-bf47-9e23bbd260ec");
    static readonly Guid Multithread = new("9b7e4e00-342c-4106-a19f-4f2704f689f0");
    static readonly Guid Texture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    static readonly Guid DxgiInterfaceAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");

    const uint DriverHardware = 1, DriverWarp = 5, BgraSupport = 0x20, SdkVersion = 7;
    const uint UsageStaging = 3, CpuRead = 0x20000, MapRead = 1;
    const uint FormatBgra = 87, BindShaderResource = 0x8, BindRenderTarget = 0x20;

    [StructLayout(LayoutKind.Sequential)]
    struct TextureDescription
    {
        public uint Width, Height, MipLevels, ArraySize, Format, SampleCount, SampleQuality, Usage, BindFlags, CpuAccess, MiscFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Box { public uint Left, Top, Front, Right, Bottom, Back; }

    [StructLayout(LayoutKind.Sequential)]
    struct Mapped { public IntPtr Data; public uint RowPitch, DepthPitch; }

    [DllImport("d3d11.dll")]
    static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags, IntPtr levels, uint count,
        uint sdk, out IntPtr device, out uint level, out IntPtr context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr device);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11SurfaceFromDXGISurface(IntPtr dxgiSurface, out IntPtr surface);

    IntPtr device, context;
    bool disposed;

    /// <summary>Held while the device's context is in use.</summary>
    public object Gate { get; } = new();
    /// <summary>The device in the form the capture and the frame pool take.</summary>
    public IDirect3DDevice Device { get; }

    public Direct3D()
    {
        var hr = D3D11CreateDevice(IntPtr.Zero, DriverHardware, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out device, out _, out context);
        // A machine with no graphics driver, such as a basic virtual one, still has the software renderer.
        if (hr < 0) hr = D3D11CreateDevice(IntPtr.Zero, DriverWarp, IntPtr.Zero, BgraSupport, IntPtr.Zero, 0, SdkVersion, out device, out _, out context);
        Marshal.ThrowExceptionForHR(hr);
        try
        {
            var multithread = Query(device, Multithread);
            try { ((delegate* unmanaged<IntPtr, int, int>)Slot(multithread, 5))(multithread, 1); }
            finally { Marshal.Release(multithread); }

            var dxgi = Query(device, DxgiDevice);
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try { Device = MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>A blank picture of this size, in the format the capture and the encoder use. The caller releases it.</summary>
    public IntPtr CreateTexture(int width, int height)
    {
        var description = new TextureDescription
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = FormatBgra, SampleCount = 1,
            BindFlags = BindShaderResource | BindRenderTarget,
        };
        IntPtr texture;
        // ID3D11Device::CreateTexture2D
        var hr = ((delegate* unmanaged<IntPtr, TextureDescription*, IntPtr, IntPtr*, int>)Slot(device, 5))(device, &description, IntPtr.Zero, &texture);
        Marshal.ThrowExceptionForHR(hr);
        return texture;
    }

    /// <summary>A picture the program can read back, filled with <see cref="Copy"/>. The caller releases it.</summary>
    public IntPtr CreateStaging(int width, int height)
    {
        var description = new TextureDescription
        {
            Width = (uint)width, Height = (uint)height, MipLevels = 1, ArraySize = 1, Format = FormatBgra, SampleCount = 1,
            Usage = UsageStaging, CpuAccess = CpuRead,
        };
        IntPtr texture;
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, TextureDescription*, IntPtr, IntPtr*, int>)Slot(device, 5))(device, &description, IntPtr.Zero, &texture));
        return texture;
    }

    /// <summary>
    /// Hands the pixels of a staging picture to <paramref name="read"/>, with the bytes from one row to the
    /// next. Call with <see cref="Gate"/> held.
    /// </summary>
    public void Read(IntPtr staging, Action<IntPtr, int> read)
    {
        if (disposed) return;
        Mapped mapped;
        // ID3D11DeviceContext::Map and Unmap
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, Mapped*, int>)Slot(context, 14))(context, staging, 0, MapRead, 0, &mapped));
        try { read(mapped.Data, (int)mapped.RowPitch); }
        finally { ((delegate* unmanaged<IntPtr, IntPtr, uint, void>)Slot(context, 15))(context, staging, 0); }
    }

    /// <summary>
    /// Copies the part of <paramref name="source"/> from (<paramref name="left"/>, <paramref name="top"/>) to
    /// (<paramref name="right"/>, <paramref name="bottom"/>) onto the top left of <paramref name="target"/>.
    /// Call with <see cref="Gate"/> held.
    /// </summary>
    public void Copy(IntPtr target, IntPtr source, int left, int top, int right, int bottom)
    {
        if (disposed) return;
        var box = new Box { Left = (uint)left, Top = (uint)top, Front = 0, Right = (uint)right, Bottom = (uint)bottom, Back = 1 };
        // ID3D11DeviceContext::CopySubresourceRegion
        ((delegate* unmanaged<IntPtr, IntPtr, uint, uint, uint, uint, IntPtr, uint, Box*, void>)Slot(context, 46))(
            context, target, 0, 0, 0, 0, source, 0, &box);
    }

    /// <summary>Makes a picture from <see cref="CreateTexture"/> black. Call with <see cref="Gate"/> held.</summary>
    public void Clear(IntPtr target)
    {
        if (disposed) return;
        IntPtr view;
        // ID3D11Device::CreateRenderTargetView
        Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, IntPtr, IntPtr, IntPtr*, int>)Slot(device, 9))(device, target, IntPtr.Zero, &view));
        var black = stackalloc float[] { 0, 0, 0, 1 };
        // ID3D11DeviceContext::ClearRenderTargetView
        ((delegate* unmanaged<IntPtr, IntPtr, float*, void>)Slot(context, 50))(context, view, black);
        Marshal.Release(view);
    }

    /// <summary>The whole of <paramref name="source"/>, copied into a picture of its own. Call with <see cref="Gate"/> held.</summary>
    public IntPtr Duplicate(IntPtr source, int width, int height)
    {
        var copy = CreateTexture(width, height);
        Copy(copy, source, 0, 0, width, height);
        return copy;
    }

    /// <summary>The Direct3D picture behind a capture frame's surface. The caller releases it.</summary>
    public IntPtr TextureOf(IDirect3DSurface surface)
    {
        // The marshaler owns the pointer it shows: it is only borrowed here, until the marshaler is let go.
        var marshaler = MarshalInterface<IDirect3DSurface>.CreateMarshaler2(surface);
        try
        {
            var access = Query(MarshalInterface<IDirect3DSurface>.GetAbi(marshaler), DxgiInterfaceAccess);
            try
            {
                var iid = Texture2D;
                IntPtr texture;
                // IDirect3DDxgiInterfaceAccess::GetInterface
                Marshal.ThrowExceptionForHR(((delegate* unmanaged<IntPtr, Guid*, IntPtr*, int>)Slot(access, 3))(access, &iid, &texture));
                return texture;
            }
            finally { Marshal.Release(access); }
        }
        finally { MarshalInterface<IDirect3DSurface>.DisposeMarshaler(marshaler); }
    }

    /// <summary>A picture as the surface type the video encoder takes. The picture stays the caller's to release.</summary>
    public static IDirect3DSurface SurfaceOf(IntPtr texture)
    {
        var dxgi = Query(texture, DxgiSurface);
        try
        {
            Marshal.ThrowExceptionForHR(CreateDirect3D11SurfaceFromDXGISurface(dxgi, out var inspectable));
            try { return MarshalInterface<IDirect3DSurface>.FromAbi(inspectable); }
            finally { Marshal.Release(inspectable); }
        }
        finally { Marshal.Release(dxgi); }
    }

    public static void Release(IntPtr texture)
    {
        if (texture != IntPtr.Zero) Marshal.Release(texture);
    }

    public void Dispose()
    {
        lock (Gate)
        {
            if (disposed) return;
            disposed = true;
        }
        if (context != IntPtr.Zero) Marshal.Release(context);
        if (device != IntPtr.Zero) Marshal.Release(device);
        context = device = IntPtr.Zero;
        // The WinRT wrapper of the device lets go of its own reference when it is collected.
        (Device as IDisposable)?.Dispose();
    }

    static IntPtr Slot(IntPtr instance, int index) => ((IntPtr*)*(IntPtr*)instance)[index];

    static IntPtr Query(IntPtr instance, Guid iid)
    {
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(instance, in iid, out var found));
        return found;
    }
}
