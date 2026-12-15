using System.Diagnostics;
using System.Runtime.InteropServices;
using Snapario.Core;

namespace Snapario.Capture;

/// <summary>
/// Where the server answering on a local port runs from. It can only be asked the moment a page
/// is captured: tomorrow the same port may be another project's.
/// </summary>
sealed class LocalServer : ILocalServers
{
    /// <summary>Programs that forward a container's port: the server is inside, not here.</summary>
    static readonly HashSet<string> Docker = ["com.docker.backend.exe", "docker desktop.exe", "vpnkit.exe", "com.docker.proxy.exe"];

    public Task<IReadOnlyList<string>> Folders(int port) => Task.Run<IReadOnlyList<string>>(() => FoldersOf(port));

    /// <summary>The folders of whatever listens on <paramref name="port"/>, as paths. A server in a Docker container gives the folder its compose file is in.</summary>
    static List<string> FoldersOf(int port)
    {
        try
        {
            var listening = Listening(port);
            if (listening.Count == 0) return [];
            var names = Processes.All().ToDictionary(p => p.Id, p => p.Name);
            if (listening.Any(id => names.TryGetValue(id, out var name) && Docker.Contains(name))) return ComposeFolders(port);
            return listening.Select(Processes.CurrentDirectory).OfType<string>().Distinct().ToList();
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { return []; }
    }

    static List<string> ComposeFolders(int port)
    {
        // An app started from the Start menu has no shell PATH to find docker by.
        var programs = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var places = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Concat([Path.Combine(programs, "Docker", "Docker", "resources", "bin")])
            .Select(folder => Path.Combine(folder.Trim('"'), "docker.exe"));
        if (places.FirstOrDefault(File.Exists) is not string docker) return [];
        var label = "{{.Label \"com.docker.compose.project.working_dir\"}}";
        var found = Output(docker, ["ps", "--filter", $"publish={port}", "--format", label]);
        return found?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(Windowed).Distinct().ToList() ?? [];
    }

    /// <summary>A Linux path that Docker reports for a folder on a Windows drive, as the folder is called here.</summary>
    static string Windowed(string folder)
    {
        if (folder.Length > 7 && folder.StartsWith("/mnt/", StringComparison.Ordinal) && folder[6] == '/' && char.IsAsciiLetter(folder[5]))
            return char.ToUpperInvariant(folder[5]) + ":" + folder[6..].Replace('/', '\\');
        return folder;
    }

    /// <summary>What a program prints, or null when it fails or takes more than a few seconds.</summary>
    static string? Output(string file, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(file) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start);
        if (process is null) return null;
        var text = process.StandardOutput.ReadToEndAsync();
        if (!process.WaitForExit(4000))
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
            return null;
        }
        return process.ExitCode == 0 ? text.GetAwaiter().GetResult() : null;
    }

    /// <summary>The programs that listen on a port, on either kind of address.</summary>
    static HashSet<uint> Listening(int port)
    {
        var found = new HashSet<uint>();
        foreach (var (family, row, portAt, idAt) in new[] { (2, 24, 8, 20), (23, 56, 20, 52) })
        {
            var size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, ListenersWithProgram, 0);
            // The table may grow between asking for its size and reading it.
            for (var attempt = 0; attempt < 5 && size > 0; attempt++)
            {
                var table = Marshal.AllocHGlobal(size);
                try
                {
                    if (GetExtendedTcpTable(table, ref size, false, family, ListenersWithProgram, 0) == 0)
                    {
                        var count = Marshal.ReadInt32(table);
                        for (var i = 0; i < count; i++)
                        {
                            var at = table + 4 + i * row;
                            // The port is kept as two bytes in network order.
                            var raw = (uint)Marshal.ReadInt32(at, portAt);
                            var local = (int)(((raw & 0xFF) << 8) | ((raw >> 8) & 0xFF));
                            if (local == port) found.Add((uint)Marshal.ReadInt32(at, idAt));
                        }
                        break;
                    }
                }
                finally { Marshal.FreeHGlobal(table); }
            }
        }
        return found;
    }

    const int ListenersWithProgram = 3;

    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr table, ref int size, bool sorted, int family, int kind, uint reserved);
}
