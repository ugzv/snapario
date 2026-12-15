namespace Snapario;

/// <summary>
/// Writes what went wrong to crash.log in Snapario's data folder, newest last, so a fault seen on
/// someone's PC can be traced. It holds the error and where in the code it happened, nothing else.
/// </summary>
static class CrashLog
{
    const long Limit = 256 * 1024;

    public static void Write(Exception? error)
    {
        if (error is null) return;
        try
        {
            var file = Path.Combine(Folders.Data, "crash.log");
            Directory.CreateDirectory(Folders.Data);
            if (File.Exists(file) && new FileInfo(file).Length > Limit) File.Delete(file);
            File.AppendAllText(file, $"{DateTimeOffset.Now:u} Snapario {typeof(CrashLog).Assembly.GetName().Version}\n{error}\n\n");
        }
        catch (Exception) { }
    }
}
