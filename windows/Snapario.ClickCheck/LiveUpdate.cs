using System.Diagnostics;
using FlaUI.Core.Definitions;

// After a release is public: the previous public version finds it through the real feed,
// downloads it, applies it on quit and keeps the shelf. Set SNAPARIO_UPDATE_TO to the new version.
sealed partial class Check
{
    void ChooseFromMore(string title)
    {
        var shelf = SettledShelf() ?? throw new Exception("No shelf");
        Click(shelf.FindFirstDescendant(Find.ByName("More")));
        var entry = Wait(() => automation.GetDesktop().FindAllDescendants(Find.ByControlType(ControlType.MenuItem))
            .FirstOrDefault(m => m.Name.Contains(title)), 5);
        Say("Click " + entry?.Name);
        Click(entry);
    }

    int LiveUpdate(ProcessStartInfo launch, string to)
    {
        if (Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted")
            throw new InvalidOperationException("Run the live update check only on a disposable GitHub-hosted runner.");
        var packages = Path.Combine(Path.GetDirectoryName(exe)!, "..", "packages");
        Say("Installed " + FileVersionInfo.GetVersionInfo(exe).ProductVersion);
        ClickTakesWhatIsUnderIt(mark: false);
        var saved = Items().First(i => i.Kind == "image");
        var picture = File.ReadAllBytes(saved.Url);
        ChooseFromMore("Check for Updates");
        if (!Wait(() => Directory.Exists(packages) && Directory.GetFiles(packages, $"*-{to}-*-full.nupkg").Length > 0, 130))
            throw new Exception($"Did not download {to}");
        Say($"Downloaded {to} from the public feed");
        Pause(2);
        ChooseFromMore("Quit Snapario");
        if (!app.WaitForExit(30000)) throw new Exception("Could not quit");
        if (!Wait(() =>
        {
            try { return FileVersionInfo.GetVersionInfo(exe).ProductVersion?.StartsWith(to + "+") == true; }
            catch (IOException) { return false; }
        }, 90)) throw new Exception($"Did not apply {to} on quit");
        Pause(3);
        Say("Applied " + FileVersionInfo.GetVersionInfo(exe).ProductVersion);
        app = Process.Start(launch)!;
        Pause(6);
        Expect(TallestPicture() != null, "the updated app shows the shelf");
        Expect(Items().Any(i => i.Id == saved.Id && File.ReadAllBytes(i.Url).SequenceEqual(picture)), "the capture and its ID survived the update");
        Expect(Settings()?["setup"]?.ToString() == "done", "setup stayed complete");
        Shot("live-update");
        return Finish();
    }
}
