using System.Net;
using System.Net.Http.Json;
using System.Runtime.InteropServices;
using Snapario.Core;

namespace Snapario;

/// <summary>
/// Tells snapario.com once a day that a copy is in use, so that we know how many there are and
/// which versions. It sends the version, the Windows version, the chip and what
/// <see cref="DailyCount"/> says, and no ID. functions/count.js adds it to a total.
///
/// Nothing is sent before the person was told, by the setup window or by a line on the shelf.
/// </summary>
static class UsageCount
{
    /// <summary>Leaves time to turn counting off first.</summary>
    static readonly TimeSpan Wait = TimeSpan.FromMinutes(1), Between = TimeSpan.FromHours(1);
    const string Address = "https://snapario.com/count";
    static System.Threading.Timer? timer;

    /// <summary>True while the shelf has to say that copies are counted.</summary>
    public static bool Asks { get; private set; }

    /// <summary>Only an installed copy counts, and not on a build server or in a check.</summary>
    public static void Start()
    {
        if (!Updater.IsOn || new[] { "CI", "SNAPARIO_DATA" }.Any(name => Environment.GetEnvironmentVariable(name) is not null)) return;
        Asks = Setting.On(Setting.CountCopies) && Setting.Get<string>(Setting.CountTold) != "answered" && Setting.Get<string>(Setting.Setup) == "done";
        // Asked every hour whether today was counted, since a PC sleeps through longer waits.
        timer = new(_ => _ = Count(), null, Wait, Between);
    }

    /// <summary>The shelf is up, with the line on it.</summary>
    public static void Shown()
    {
        if (Asks && !Setting.Has(Setting.CountTold)) Setting.Set(Setting.CountTold, "shown");
    }

    public static void Answered()
    {
        Asks = false;
        Setting.Set(Setting.CountTold, "answered");
    }

    /// <summary>
    /// The setup window has closed, and it said so. Someone who tries Snapario for a few minutes is
    /// counted too, instead of at the next full hour.
    /// </summary>
    public static void SetUp()
    {
        Answered();
        timer?.Change(Wait, Between);
    }

    static async Task Count()
    {
        var today = DailyCount.Day(DateTimeOffset.UtcNow);
        var first = Setting.Get<int?>(Setting.CountFirstDay);
        if (!Setting.On(Setting.CountCopies) || !Setting.Has(Setting.CountTold)
            || DailyCount.Due(first, Setting.Get<int?>(Setting.CountLastDay), today) is not DailyCount due) return;
        var system = Environment.OSVersion.Version;
        var said = new
        {
            platform = "windows",
            version = Updater.Version,
            system = $"{system.Major}.{system.Minor}.{system.Build}",
            chip = RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64",
            age = due.Age,
            week = due.Week,
            month = due.Month,
        };
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseCookies = false });
            using var answer = await client.PostAsJsonAsync(Address, said);
            // One that did not arrive is sent again within the hour.
            if (answer.StatusCode != HttpStatusCode.NoContent) return;
            Setting.Set(Setting.CountFirstDay, first ?? today);
            Setting.Set(Setting.CountLastDay, today);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { }
    }
}
