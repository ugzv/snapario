import Foundation

extension TimeInterval {
    /// As a running clock shows it, such as "1:05".
    var asClock: String {
        Duration.seconds(max(self, 0).rounded(.down)).formatted(.time(pattern: .minuteSecond))
    }
}
