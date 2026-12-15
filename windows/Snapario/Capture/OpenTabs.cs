namespace Snapario.Capture;

/// <summary>
/// The terminal tabs open in an app, read from the programs it started. Every terminal, and every
/// editor with a terminal in it, runs a shell for each tab as a program of its own, so this knows
/// no app by name. Windows does not say which tab is in front, so each folder is a candidate.
/// </summary>
static class OpenTabs
{
    /// <summary>Programs that give a tab its folder.</summary>
    static readonly HashSet<string> Shells =
    [
        "cmd.exe", "powershell.exe", "pwsh.exe", "bash.exe", "zsh.exe", "fish.exe", "sh.exe", "nu.exe", "tcsh.exe", "xonsh.exe", "elvish.exe",
    ];

    /// <summary>Programs that show another machine, or Linux, whose folders are not Windows ones.</summary>
    static readonly HashSet<string> Elsewhere = ["ssh.exe", "mosh-client.exe", "plink.exe", "wsl.exe", "wslhost.exe"];

    /// <summary>A terminal with more tabs than this is read for the first ones.</summary>
    const int Most = 16;

    /// <summary>
    /// The folder of each tab of the app whose process is <paramref name="app"/>, once each, with
    /// null for a tab that shows another machine. Empty when it has no tabs.
    /// </summary>
    public static List<string?> Folders(uint app)
    {
        var all = Processes.All();
        var roots = new List<uint> { app };
        // A console window belongs to the host that draws it, which its shell started.
        if (all.FirstOrDefault(p => p.Id == app) is { Name: "conhost.exe" or "openconsole.exe" } host && host.Parent != 0)
            roots.Add(host.Parent);
        var inside = roots.SelectMany(root => all.Where(p => p.Id == root).Concat(Processes.Descendants(all, root))).DistinctBy(p => p.Id).ToList();

        var tabs = new List<string?>();
        foreach (var program in inside)
        {
            if (tabs.Count >= Most) break;
            if (Shells.Contains(program.Name))
            {
                var shows = Processes.Descendants(all, program.Id).Any(p => Elsewhere.Contains(p.Name));
                if (shows) tabs.Add(null);
                else if (Processes.CurrentDirectory(program.Id) is string folder) tabs.Add(folder);
            }
            else if (Elsewhere.Contains(program.Name) && !HasShellAbove(program, inside))
            {
                // A tab that runs it directly, as a profile for Linux does.
                tabs.Add(null);
            }
        }
        return tabs.Distinct().ToList();
    }

    static bool HasShellAbove(Processes.Entry program, List<Processes.Entry> inside)
    {
        var byId = inside.ToDictionary(p => p.Id);
        for (var at = program; byId.TryGetValue(at.Parent, out var parent) && parent.Id != at.Id; at = parent)
            if (Shells.Contains(parent.Name)) return true;
        return false;
    }
}
