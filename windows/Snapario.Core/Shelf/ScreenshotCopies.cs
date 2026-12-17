using System.Security.Cryptography;
using System.Text.Json;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Snapario.Core;

/// <summary>Track only copies saved while cleanup is on. Never search the user's folder.</summary>
public sealed class ScreenshotCopies
{
    public static IReadOnlyList<int> Periods { get; } = [1, 7, 30, 90];

    // A replacement may have the same bytes and timestamps as the original.
    [StructLayout(LayoutKind.Sequential)]
    struct FileIdentity
    {
        public ulong Volume;
        public Guid Id;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, out FileIdentity info, int bytes);

    sealed record Stamp(ulong Volume, Guid Id, DateTime Modified, string Digest);
    sealed record Copy(DateTimeOffset Saved, Stamp Stamp);
    readonly string index;
    readonly Dictionary<string, Copy> copies;
    readonly object gate = new();
    int generation;

    public ScreenshotCopies(string directory)
    {
        index = Path.Combine(directory, "screenshot-copies.json");
        try { copies = JsonSerializer.Deserialize<Dictionary<string, Copy>>(File.ReadAllBytes(index)) ?? []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { copies = []; }
    }

    void Save()
    {
        try
        {
            var temp = index + ".tmp";
            File.WriteAllBytes(temp, JsonSerializer.SerializeToUtf8Bytes(copies));
            File.Move(temp, index, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static Stamp? Identify(string file)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0) return null;
            using var stream = File.OpenRead(file);
            const int FileIdInfo = 18;
            FileIdentity id = default;
            if (OperatingSystem.IsWindows() &&
                (!GetFileInformationByHandleEx(stream.SafeFileHandle, FileIdInfo, out id, Marshal.SizeOf<FileIdentity>()) || id.Id == Guid.Empty))
                return null;
            return new Stamp(id.Volume, id.Id, info.LastWriteTimeUtc, Convert.ToHexString(SHA256.HashData(stream)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return null; }
    }

    // Identify the temporary file before publishing it. Remember only the name that won.
    internal Action<string>? Prepare(string file, DateTimeOffset at)
    {
        int initial;
        lock (gate) initial = generation;
        if (Identify(file) is not Stamp stamp) return null;
        return target =>
        {
            if (!target.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
            lock (gate)
            {
                if (initial != generation) return;
                copies[target] = new Copy(at, stamp);
                Save();
            }
        };
    }

    public void Record(string file, DateTimeOffset at) => Prepare(file, at)?.Invoke(file);

    public void Forget()
    {
        lock (gate)
        {
            generation++;
            copies.Clear();
            Save();
        }
    }

    public void Purge(string folder, int days, DateTimeOffset now, Func<string, bool> trash)
    {
        if (!Periods.Contains(days) || !Directory.Exists(folder)) return;
        var cutoff = now.AddDays(-days);
        Dictionary<string, Copy> snapshot;
        lock (gate) snapshot = new(copies);
        List<string> finished = [];
        foreach (var (path, copy) in snapshot)
        {
            if (copy?.Stamp is null || copy.Saved >= cutoff || !path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                || Path.GetDirectoryName(path) != Path.TrimEndingDirectorySeparator(folder)) continue;
            if (Identify(path) == copy.Stamp)
            {
                lock (gate) if (copies.GetValueOrDefault(path) != copy) continue;
                if (!trash(path)) continue;
            }
            finished.Add(path);
        }
        if (finished.Count == 0) return;
        lock (gate)
        {
            foreach (var path in finished)
                if (copies.GetValueOrDefault(path) == snapshot[path]) copies.Remove(path);
            Save();
        }
    }
}
