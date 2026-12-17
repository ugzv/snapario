import CryptoKit
import Foundation
import Synchronization

/// Only copies saved while cleanup is on belong here. Never search the user's folder.
public final class ScreenshotCopies: Sendable {
    public static let periods = [1, 7, 30, 90]

    private struct Stamp: Codable, Equatable, Sendable {
        let volume: UInt64
        let inode: UInt64
        let modified: Date
        let digest: Data

        init?(_ file: URL) {
            guard let attrs = try? FileManager.default.attributesOfItem(atPath: file.path),
                  attrs[.type] as? FileAttributeType == .typeRegular,
                  let volume = attrs[.systemNumber] as? NSNumber,
                  let inode = attrs[.systemFileNumber] as? NSNumber,
                  let modified = attrs[.modificationDate] as? Date,
                  let bytes = try? Data(contentsOf: file, options: .mappedIfSafe) else { return nil }
            self.volume = volume.uint64Value
            self.inode = inode.uint64Value
            self.modified = modified
            digest = Data(SHA256.hash(data: bytes))
        }
    }

    private struct Copy: Codable, Equatable, Sendable {
        let saved: Date
        let stamp: Stamp
    }

    private struct State {
        var copies: [String: Copy]
        var generation = 0
    }

    private let index: URL
    private let state: Mutex<State>

    public init(directory: URL) {
        index = directory.appendingPathComponent("screenshot-copies.json")
        let copies = (try? Data(contentsOf: index)).flatMap { try? JSONDecoder().decode([String: Copy].self, from: $0) }
        state = Mutex(State(copies: copies ?? [:]))
    }

    private func save(_ copies: [String: Copy]) {
        try? JSONEncoder().encode(copies).write(to: index, options: .atomic)
    }

    /// Identify the temporary file before publishing it. Remember only the name that won.
    public func prepare(_ file: URL, at date: Date) -> (@Sendable (URL) -> Void)? {
        let generation = state.withLock { $0.generation }
        guard let stamp = Stamp(file) else { return nil }
        return { [self] target in
            guard target.pathExtension.lowercased() == "png" else { return }
            state.withLock {
                guard $0.generation == generation else { return }
                $0.copies[target.path] = Copy(saved: date, stamp: stamp)
                save($0.copies)
            }
        }
    }

    public func record(_ file: URL, at date: Date) {
        prepare(file, at: date)?(file)
    }

    public func forget() {
        state.withLock {
            $0.generation += 1
            $0.copies.removeAll()
            save([:])
        }
    }

    public func purge(in folder: URL, after days: Int, now: Date, trash: (URL) -> Bool) {
        guard Self.periods.contains(days), FileManager.default.fileExists(atPath: folder.path) else { return }
        let cutoff = now.addingTimeInterval(-Double(days) * 86400)
        let snapshot = state.withLock { $0.copies }
        var finished = [String]()
        for (path, copy) in snapshot where copy.saved < cutoff {
            let file = URL(fileURLWithPath: path, isDirectory: false)
            guard file.pathExtension.lowercased() == "png", file.deletingLastPathComponent().path == folder.path else { continue }
            if Stamp(file) == copy.stamp {
                guard state.withLock({ $0.copies[path] == copy }), trash(file) else { continue }
            }
            finished.append(path)
        }
        guard !finished.isEmpty else { return }
        state.withLock { current in
            for path in finished where snapshot[path] == current.copies[path] { current.copies[path] = nil }
            save(current.copies)
        }
    }
}
