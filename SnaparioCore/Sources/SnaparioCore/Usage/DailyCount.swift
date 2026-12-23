import Foundation

/// What a copy says when it is counted, worked out here so that no ID has to be sent: whether
/// this is its first count this week and this month, and roughly how long it has been in use.
/// Days are whole days since 1970 in UTC, as the server counts them.
public struct DailyCount: Equatable, Sendable {
    public enum Age: String, Sendable { case new, week, month, quarter, older }

    public let week: Bool
    public let month: Bool
    public let age: Age

    public static func day(of date: Date) -> Int { Int((date.timeIntervalSince1970 / 86400).rounded(.down)) }

    /// Nil when today was counted already. `first` and `last` are the days of the first and
    /// the latest count, nil in a copy that was never counted.
    public static func due(first: Int?, last: Int?, today: Int) -> DailyCount? {
        guard let first, let last else { return DailyCount(week: true, month: true, age: .new) }
        guard last != today else { return nil }
        let age: Age = switch today - first {
        case ..<7: .week
        case ..<30: .month
        case ..<90: .quarter
        default: .older
        }
        return DailyCount(week: week(today) != week(last), month: month(today) != month(last), age: age)
    }

    /// 1 January 1970 was a Thursday, and weeks start on Monday.
    private static func week(_ day: Int) -> Int { (day + 3) / 7 }

    private static func month(_ day: Int) -> DateComponents {
        var calendar = Calendar(identifier: .gregorian)
        calendar.timeZone = .gmt
        return calendar.dateComponents([.year, .month], from: Date(timeIntervalSince1970: Double(day) * 86400))
    }
}
