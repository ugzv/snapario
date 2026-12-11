import os

extension Logger {
    /// Everything Snapario logs goes under one subsystem, so Console shows it together.
    nonisolated static func snapario(_ category: String) -> Logger {
        Logger(subsystem: "com.futuristica.snapario", category: category)
    }
}
