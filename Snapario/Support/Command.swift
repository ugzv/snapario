import Foundation

/// Runs a program and returns what it printed, or nil when it could not be run or failed.
nonisolated enum Command {
    static func output(_ path: String, _ arguments: [String]) async -> String? {
        await withCheckedContinuation { continuation in
            // Off the main thread: a program may take a while, or wait on a permission prompt.
            DispatchQueue.global(qos: .userInitiated).async {
                continuation.resume(returning: run(path, arguments))
            }
        }
    }

    private static func run(_ path: String, _ arguments: [String]) -> String? {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: path)
        process.arguments = arguments
        let pipe = Pipe()
        process.standardOutput = pipe
        process.standardError = FileHandle.nullDevice
        guard (try? process.run()) != nil else { return nil }
        let data = pipe.fileHandleForReading.readDataToEndOfFile()
        process.waitUntilExit()
        guard process.terminationStatus == 0 else { return nil }
        return String(data: data, encoding: .utf8)?.trimmingCharacters(in: .whitespacesAndNewlines)
    }
}
