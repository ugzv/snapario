using Snapario.Core;
using Xunit;

namespace Snapario.Core.Tests;

/// <summary>Weekly and monthly totals are the sum of these flags, so one sent twice or missed makes them wrong for good.</summary>
public class DailyCountTests
{
    static int Day(int year, int month, int day) => DailyCount.Day(new DateTimeOffset(year, month, day, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public void ACopyIsCountedOncePerDayWeekAndMonth()
    {
        // Every day from Wednesday 23 December 2026 to the end of February.
        int start = Day(2026, 12, 23), end = Day(2027, 2, 28);
        int? last = null;
        List<int> weeks = [], months = [];
        for (var today = start; today <= end; today++)
        {
            var count = DailyCount.Due(last is null ? null : start, last, today);
            Assert.NotNull(count);
            if (count.Value.Week) weeks.Add(today);
            if (count.Value.Month) months.Add(today);
            last = today;
            Assert.Null(DailyCount.Due(start, last, today));
        }
        List<int> mondays = [start];
        for (var day = Day(2026, 12, 28); day <= end; day += 7) mondays.Add(day);
        Assert.Equal(mondays, weeks);
        Assert.Equal([start, Day(2027, 1, 1), Day(2027, 2, 1)], months);
    }

    [Fact]
    public void ACopysAgeGrowsFromItsFirstCount()
    {
        Assert.Equal("new", DailyCount.Due(null, null, 20_000)?.Age);
        Assert.Equal(["week", "week", "month", "month", "quarter", "quarter", "older"],
            new[] { 1, 6, 7, 29, 30, 89, 90 }.Select(days => DailyCount.Due(20_000, 20_000, 20_000 + days)?.Age));
    }
}
