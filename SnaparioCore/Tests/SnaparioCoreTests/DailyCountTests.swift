import Foundation
import SnaparioCore
import Testing

/// Weekly and monthly totals are the sum of these flags, so one sent twice or missed makes
/// them wrong for good.
@Test func aCopyIsCountedOncePerDayWeekAndMonth() {
    func day(_ text: String) -> Int { DailyCount.day(of: try! Date(text + "T12:00:00Z", strategy: .iso8601)) }
    // Every day from Wednesday 23 December 2026 to the end of February.
    let start = day("2026-12-23"), end = day("2027-02-28")
    var last: Int?, weeks: [Int] = [], months: [Int] = []
    for today in start...end {
        guard let count = DailyCount.due(first: last == nil ? nil : start, last: last, today: today) else { Issue.record("day \(today) is missed"); return }
        if count.week { weeks.append(today) }
        if count.month { months.append(today) }
        last = today
        #expect(DailyCount.due(first: start, last: last, today: today) == nil)
    }
    #expect(weeks == [start] + stride(from: day("2026-12-28"), through: end, by: 7))
    #expect(months == [start, day("2027-01-01"), day("2027-02-01")])
}

@Test func aCopysAgeGrowsFromItsFirstCount() {
    func age(_ days: Int) -> DailyCount.Age? { DailyCount.due(first: 20_000, last: 20_000, today: 20_000 + days)?.age }
    #expect(DailyCount.due(first: nil, last: nil, today: 20_000) == DailyCount.due(first: nil, last: 19_999, today: 20_000))
    #expect([1, 6, 7, 29, 30, 89, 90].map(age) == [.week, .week, .month, .month, .quarter, .quarter, .older])
}
