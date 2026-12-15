using System.Runtime.InteropServices;
using System.Text;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>What Windows says about running programs: who started whom, and where each works.</summary>
static class Processes
{
    public sealed record Entry(uint Id, uint Parent, string Exe)
    {
        /// <summary>The program's file name in lower case.</summary>
        public string Name => Exe.ToLowerInvariant();
    }

    /// <summary>Every running program.</summary>
    public static List<Entry> All()
    {
        var all = new List<Entry>();
        var snapshot = CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0);
        if (snapshot == InvalidHandle) return all;
        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            for (var more = Process32FirstW(snapshot, ref entry); more; more = Process32NextW(snapshot, ref entry))
                all.Add(new Entry(entry.th32ProcessID, entry.th32ParentProcessID, entry.szExeFile));
        }
        finally { CloseHandle(snapshot); }
        return all;
    }

    /// <summary>Everything a program started, and what those started in turn.</summary>
    public static List<Entry> Descendants(IReadOnlyList<Entry> all, uint root)
    {
        var found = new List<Entry>();
        var seen = new HashSet<uint> { root };
        var queue = new Queue<uint>([root]);
        var children = all.ToLookup(p => p.Parent);
        while (queue.Count > 0)
        {
            foreach (var child in children[queue.Dequeue()])
            {
                // Windows reuses numbers, so a program that names itself as a parent is no parent.
                if (!seen.Add(child.Id)) continue;
                found.Add(child);
                queue.Enqueue(child.Id);
            }
        }
        return found;
    }

    /// <summary>
    /// The folder a program works in, read from its own memory: the current directory is kept in
    /// the process parameters its first thread block points to. Null when it cannot be read: a
    /// program that runs as administrator, one of the other kind of 32 bits, or one that is gone.
    /// </summary>
    public static string? CurrentDirectory(uint id)
    {
        // The offsets below are those of the 64-bit layout.
        if (!Environment.Is64BitProcess) return null;
        var process = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, id);
        if (process == IntPtr.Zero) return null;
        try
        {
            if (IsWow64Process(process, out var is32Bit) && is32Bit) return null;
            var info = new PROCESS_BASIC_INFORMATION();
            if (NtQueryInformationProcess(process, 0, ref info, Marshal.SizeOf<PROCESS_BASIC_INFORMATION>(), out _) != 0
                || info.PebBaseAddress == IntPtr.Zero) return null;
            // PEB.ProcessParameters, then RTL_USER_PROCESS_PARAMETERS.CurrentDirectory.DosPath.
            if (ReadPointer(process, info.PebBaseAddress + 0x20) is not { } parameters) return null;
            var text = Read(process, parameters + 0x38, 16);
            if (text is null) return null;
            int length = BitConverter.ToUInt16(text, 0);
            var buffer = (IntPtr)BitConverter.ToInt64(text, 8);
            if (length == 0 || length > 2 * 32767 || length % 2 != 0 || buffer == IntPtr.Zero) return null;
            var characters = Read(process, buffer, length);
            if (characters is null) return null;
            var path = Encoding.Unicode.GetString(characters);
            if (path.Length > 3) path = path.TrimEnd('\\');
            // Anything else is not a place on this PC.
            return path.Length >= 2 && (path[1] == ':' || path.StartsWith(@"\\", StringComparison.Ordinal)) && Directory.Exists(path) ? path : null;
        }
        catch (Exception e) when (e is OverflowException or ArgumentException or InvalidOperationException) { return null; }
        finally { CloseHandle(process); }
    }

    static IntPtr? ReadPointer(IntPtr process, IntPtr at) =>
        Read(process, at, IntPtr.Size) is { } bytes && BitConverter.ToInt64(bytes, 0) is var value && value != 0 ? (IntPtr)value : null;

    static byte[]? Read(IntPtr process, IntPtr at, int length)
    {
        var buffer = new byte[length];
        return ReadProcessMemory(process, at, buffer, (IntPtr)length, out var done) && (int)done == length ? buffer : null;
    }

    const uint TH32CS_SNAPPROCESS = 2, PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_VM_READ = 0x0010;
    static readonly IntPtr InvalidHandle = new(-1);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct PROCESSENTRY32W
    {
        public uint dwSize, cntUsage, th32ProcessID;
        public UIntPtr th32DefaultHeapID;
        public uint th32ModuleID, cntThreads, th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_BASIC_INFORMATION
    {
        public IntPtr ExitStatus, PebBaseAddress, AffinityMask, BasePriority, UniqueProcessId, InheritedFromUniqueProcessId;
    }

    [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint process);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);
    [DllImport("kernel32.dll")] static extern bool IsWow64Process(IntPtr process, out bool wow64);
    [DllImport("kernel32.dll")] static extern bool ReadProcessMemory(IntPtr process, IntPtr address, byte[] buffer, IntPtr size, out IntPtr read);
    [DllImport("ntdll.dll")] static extern int NtQueryInformationProcess(IntPtr process, int info, ref PROCESS_BASIC_INFORMATION data, int size, out int returned);
}
