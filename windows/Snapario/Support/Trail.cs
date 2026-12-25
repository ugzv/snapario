using System.Diagnostics;

namespace Snapario;

/// <summary>
/// What the app just did or failed to do, in a line. Under a scripted check (SNAPARIO_CHECK) the
/// lines also go to check.log in the data folder, for the check to show beside what it saw.
/// Otherwise they go only to the debugger's output.
/// </summary>
static class Trail
{
    static readonly string? file = Environment.GetEnvironmentVariable("SNAPARIO_CHECK") is { Length: > 0 }
        ? Path.Combine(Folders.Data, "check.log") : null;
    static readonly object gate = new();
    /// <summary>Whether a check reads along.</summary>
    public static bool Watched => file is not null;

    public static void Note(string line)
    {
        Debug.WriteLine(line);
        if (file is null) return;
        try
        {
            lock (gate) File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.f} {line}\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
