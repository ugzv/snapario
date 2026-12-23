namespace Snapario.Core;

/// <summary>
/// What a copy says when it is counted, worked out here so that no ID has to be sent: whether this
/// is its first count this week and this month, and roughly how long it has been in use. Days are
/// whole days since 1970 in UTC, as the server counts them.
/// </summary>
public readonly record struct DailyCount(bool Week, bool Month, string Age)
{
    public static int Day(DateTimeOffset date) => (int)Math.Floor(date.ToUnixTimeMilliseconds() / 86_400_000.0);

    /// <summary>
    /// Null when today was counted already. <paramref name="first"/> and <paramref name="last"/> are
    /// the days of the first and the latest count, null in a copy that was never counted.
    /// </summary>
    public static DailyCount? Due(int? first, int? last, int today)
    {
        if (first is null || last is null) return new(true, true, "new");
        if (last == today) return null;
        var age = (today - first.Value) switch { < 7 => "week", < 30 => "month", < 90 => "quarter", _ => "older" };
        return new(WeekOf(today) != WeekOf(last.Value), MonthOf(today) != MonthOf(last.Value), age);
    }

    /// <summary>1 January 1970 was a Thursday, and weeks start on Monday.</summary>
    static int WeekOf(int day) => (day + 3) / 7;

    static (int, int) MonthOf(int day)
    {
        var date = DateTime.UnixEpoch.AddDays(day);
        return (date.Year, date.Month);
    }
}
