using System.Runtime.InteropServices;
using static Snapario.Platform.Native;

namespace Snapario.Platform;

/// <summary>
/// Sees the wheel, the touchpad, mouse buttons and keys while other apps have them, without
/// standing in their way. Raw input rather than a hook: a precision touchpad scrolls Chrome, Edge
/// and most new apps without any wheel message a hook would see. Only one at a time, on the UI
/// thread, and only while something is watching.
/// </summary>
sealed class RawInput : IDisposable
{
    /// <summary>What Snapario's own wheel turns carry, so they are not taken for the person's.</summary>
    public const uint Own = 0x534E4150;

    /// <summary>The wheel turned. True when Snapario turned it.</summary>
    public event Action<bool>? Wheel;
    /// <summary>Two fingers or more moved on the touchpad.</summary>
    public event Action? Touch;
    public event Action? Button;
    /// <summary>A key went down, by its virtual-key code. One that stays held is told of once.</summary>
    public event Action<int>? Key;

    const ushort Generic = 1, Mouse = 2, Keyboard = 6, Digitizer = 0x0D, Touchpad = 5, ContactCount = 0x54;
    const uint Remove = 0x1, InputSink = 0x100, Read = 0x10000003, PreparsedData = 0x20000005;
    const uint TypeMouse = 0, TypeKeyboard = 1, TypeHid = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Device { public ushort Page, Usage; public uint Flags; public IntPtr Target; }

    [StructLayout(LayoutKind.Sequential)]
    struct Header { public uint Type, Size; public IntPtr Handle, Param; }

    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterRawInputDevices(Device[] devices, uint count, uint size);
    [DllImport("user32.dll")] static extern uint GetRawInputData(IntPtr input, uint command, IntPtr data, ref uint size, uint headerSize);
    [DllImport("user32.dll")] static extern uint GetRawInputDeviceInfo(IntPtr device, uint command, IntPtr data, ref uint size);
    [DllImport("hid.dll")] static extern int HidP_GetUsageValue(int type, ushort page, ushort link, ushort usage, out uint value, IntPtr preparsed, IntPtr report, uint length);

    /// <summary>Each touchpad's own description of its reports, read once.</summary>
    readonly Dictionary<IntPtr, IntPtr> layouts = [];
    bool closed;
    /// <summary>The keys held, from those already down when the watching began.</summary>
    readonly HashSet<int> down = [];

    public RawInput()
    {
        // Space held to pick a window must not read as something typed afterwards.
        for (var key = 0x08; key < 0xFF; key++)
            if (Capture.CaptureNative.IsDown(key)) down.Add(key);
        MessageWindow.Shared.Input += Receive;
        if (!Register(InputSink, MessageWindow.Shared.Handle))
            Trail.Note($"[scroll] Raw input could not be asked for: {Marshal.GetLastWin32Error()}");
    }

    static bool Register(uint flags, IntPtr target)
    {
        Device[] devices =
        [
            new() { Page = Generic, Usage = Mouse, Flags = flags, Target = target },
            new() { Page = Generic, Usage = Keyboard, Flags = flags, Target = target },
            new() { Page = Digitizer, Usage = Touchpad, Flags = flags, Target = target },
        ];
        return RegisterRawInputDevices(devices, (uint)devices.Length, (uint)Marshal.SizeOf<Device>());
    }

    void Receive(IntPtr input)
    {
        var headerSize = (uint)Marshal.SizeOf<Header>();
        uint size = 0;
        GetRawInputData(input, Read, IntPtr.Zero, ref size, headerSize);
        if (size < headerSize || size > 4096) return;
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            if (GetRawInputData(input, Read, buffer, ref size, headerSize) != size) return;
            var header = Marshal.PtrToStructure<Header>(buffer);
            var body = buffer + (int)headerSize;
            switch (header.Type)
            {
                case TypeMouse:
                    // RAWMOUSE: the button flags at 4, what the sender marked it with at 20.
                    var buttons = (ushort)Marshal.ReadInt16(body, 4);
                    if ((buttons & 0x400 /* wheel */) != 0) Wheel?.Invoke((uint)Marshal.ReadInt32(body, 20) == Own);
                    if ((buttons & 0x15 /* left, right or middle went down */) != 0) Button?.Invoke();
                    break;
                case TypeKeyboard:
                    // RAWKEYBOARD: flags at 2, where 1 is the key coming up, and the virtual key at 6.
                    var key = (int)Marshal.ReadInt16(body, 6);
                    if ((Marshal.ReadInt16(body, 2) & 1) != 0) down.Remove(key);
                    // 0xFF is no key, only part of how some keys are sent.
                    else if (key < 0xFF && down.Add(key)) Key?.Invoke(key);
                    break;
                case TypeHid:
                    if (Fingers(header.Handle, body) >= 2) Touch?.Invoke();
                    break;
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    /// <summary>How many fingers a touchpad report is about.</summary>
    int Fingers(IntPtr device, IntPtr body)
    {
        // RAWHID: the size of one report, how many there are, then the reports.
        int length = Marshal.ReadInt32(body), count = Marshal.ReadInt32(body, 4);
        var layout = Layout(device);
        if (length <= 0 || count <= 0 || layout == IntPtr.Zero) return 0;
        var most = 0;
        for (var i = 0; i < count; i++)
        {
            // Zero is HidP_Input, and 0x00110000 is success.
            if (HidP_GetUsageValue(0, Digitizer, 0, ContactCount, out var contacts, layout, body + 8 + i * length, (uint)length) == 0x00110000)
                most = Math.Max(most, (int)contacts);
        }
        return most;
    }

    IntPtr Layout(IntPtr device)
    {
        if (layouts.TryGetValue(device, out var known)) return known;
        uint size = 0;
        GetRawInputDeviceInfo(device, PreparsedData, IntPtr.Zero, ref size);
        var data = IntPtr.Zero;
        if (size > 0)
        {
            data = Marshal.AllocHGlobal((int)size);
            if (GetRawInputDeviceInfo(device, PreparsedData, data, ref size) == uint.MaxValue)
            {
                Marshal.FreeHGlobal(data);
                data = IntPtr.Zero;
            }
        }
        return layouts[device] = data;
    }

    public void Dispose()
    {
        if (closed) return;
        closed = true;
        MessageWindow.Shared.Input -= Receive;
        Register(Remove, IntPtr.Zero);
        foreach (var data in layouts.Values)
            if (data != IntPtr.Zero) Marshal.FreeHGlobal(data);
        layouts.Clear();
    }
}
