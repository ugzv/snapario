import Foundation
import SnaparioCore

/// The folders that what was captured may have been working in, read the moment it is
/// captured: a second later another tab may be in front.
nonisolated enum WorkingFolders {
    /// One folder when it is sure, several when any of them may be it, and nil among them for
    /// a place with no folder here. Empty when the app has no terminals.
    static func of(_ window: CapturedWindow) -> [String?] {
        if let folder = window.title.flatMap(codexFolder) { return [folder] }
        // Only the front window's tab is the last one used.
        guard window.isFrontWindow else { return [] }
        return OpenTabs.of(window.pid).maybeInFront.map(\.folder)
    }

    /// The folder of the Codex session a window is titled after, as ChatGPT titles its own.
    /// Nil when no session has that name, or several do in different folders.
    private static func codexFolder(title: String) -> String? {
        struct Session: Decodable { var id: String, thread_name: String }
        struct Opening: Decodable {
            struct Payload: Decodable { var cwd: String? }
            var payload: Payload
        }
        let codex = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(".codex")
        guard let index = try? String(contentsOf: codex.appendingPathComponent("session_index.jsonl"), encoding: .utf8) else { return nil }
        let sessions = index.split(separator: "\n").compactMap { try? JSONDecoder().decode(Session.self, from: Data($0.utf8)) }
        // A session renamed has a line for each name, and the last one counts.
        let names = Dictionary(sessions.map { ($0.id, $0.thread_name) }, uniquingKeysWith: { $1 })
        let ids = names.filter { $0.value == title }.map(\.key)
        guard !ids.isEmpty, let files = FileManager.default.enumerator(
            at: codex.appendingPathComponent("sessions"), includingPropertiesForKeys: nil)
        else { return nil }
        // Each session's file is named for its id, and its first line says where it runs.
        let folders = files.compactMap { $0 as? URL }.filter { file in ids.contains { file.lastPathComponent.hasSuffix($0 + ".jsonl") } }
            .compactMap { file -> String? in
                guard let line = firstLine(of: file) else { return nil }
                return (try? JSONDecoder().decode(Opening.self, from: line))?.payload.cwd
            }
        return Set(folders).count == 1 ? folders[0] : nil
    }

    /// A session's file can be very long, and its first line holds all that is needed.
    private static func firstLine(of file: URL) -> Data? {
        guard let handle = try? FileHandle(forReadingFrom: file) else { return nil }
        defer { try? handle.close() }
        var line = Data()
        while line.count < 4_000_000, let part = try? handle.read(upToCount: 65536), !part.isEmpty {
            if let end = part.firstIndex(of: UInt8(ascii: "\n")) { return line + part[..<end] }
            line += part
        }
        return line
    }
}
