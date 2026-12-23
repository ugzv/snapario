import Foundation
import SnaparioCore

/// Lets an agent read the shelf itself, so nothing has to be dragged to it.
///
/// It speaks the Model Context Protocol over standard input and output: the agent's app
/// starts `Snapario mcp` and sends one JSON message per line. It runs as its own process, so
/// it reads the shelf as last saved and tells the running app what was fetched.
enum AgentServer {
    /// Posted with the fetched items' ids, joined by commas, so the app can mark them used.
    static let fetched = Notification.Name("com.futuristica.snapario.fetched")

    private static let toolName = "shelf"
    /// Shown to an agent from the start of a session, before it has loaded the tool.
    private static let instructions = """
        Snapario holds the user's recent screenshots and downloads. When they point at something \
        they captured or downloaded without attaching it, even loosely ("I just grabbed the \
        error"), call the shelf tool before searching folders or asking them to attach it. \
        Fetching marks items as used on their shelf, so call it only for such a request.
        """
    private static let maxSets = 5
    /// Pictures made for agents live here, one folder per item.
    private static let folder = ShelfDisk.folder.appendingPathComponent("Agent", isDirectory: true)

    static func run() {
        while let line = readLine() {
            guard let data = line.data(using: .utf8),
                  let message = try? JSONSerialization.jsonObject(with: data) as? [String: Any],
                  let method = message["method"] as? String,
                  // A message without an id is a notice and gets no answer.
                  let id = message["id"]
            else { continue }
            let params = message["params"] as? [String: Any] ?? [:]
            switch method {
            case "initialize":
                send(id, result: [
                    "protocolVersion": params["protocolVersion"] as? String ?? "2025-06-18",
                    "capabilities": ["tools": [:] as [String: Any]],
                    "serverInfo": ["name": "snapario", "version": "1"],
                    "instructions": instructions,
                ])
            case "ping":
                send(id, result: [:])
            case "tools/list":
                send(id, result: ["tools": [tool]])
            case "tools/call" where params["name"] as? String == toolName:
                let arguments = params["arguments"] as? [String: Any]
                let wanted = arguments?["sets"] as? Int ?? (arguments?["find"] == nil ? 1 : maxSets)
                let result = shelf(sets: min(max(wanted, 1), maxSets), find: arguments?["find"] as? String ?? "")
                send(id, result: ["content": [["type": "text", "text": result.text]],
                                  "structuredContent": ["items": result.items]])
            default:
                send(id, error: ["code": -32601, "message": "Unknown method: \(method)"])
            }
        }
    }

    private static var tool: [String: Any] {
        [
            "name": toolName,
            "description": """
                Find recent screenshots, recordings and files the user refers to without attaching. \
                Each available item includes its file path, source if known and any notes. \
                Use note numbers when \"numbered\" is true and coordinates otherwise. \
                Coordinates are fractions of the picture’s width and height, \
                measured from the top left. Box dimensions use the same units. \
                Read the list first. Open only the pictures needed for the request. \
                For recordings, use the key frames instead of the video. \
                For a long page, open its parts instead of the whole picture.
                """,
            "inputSchema": [
                "type": "object",
                "properties": [
                    "sets": [
                        "type": "integer", "minimum": 1, "maximum": maxSets,
                        "description": "Number of recent sets to return. Defaults to 1, or \(maxSets) when searching.",
                    ],
                    "find": [
                        "type": "string",
                        "description": "Search the shelf by project folder, app, site, title or filename. Each item must match every word.",
                    ],
                ],
            ],
        ]
    }

    /// Keep the text response for older clients. Both responses point at the same
    /// clean picture, with covers and numbered notes baked in.
    private static func shelf(sets count: Int, find: String) -> (text: String, items: [[String: Any]]) {
        guard let saved = ShelfDisk.items() else { return ("Snapario couldn’t read the shelf. Try again.", []) }
        let items = saved.filter { FileManager.default.fileExists(atPath: $0.url.path) }
        clearPictures(keeping: Set(items.map(\.id)))
        let sets = Grouper.sets(from: items).matching(find).suffix(count).reversed()
        guard !sets.isEmpty else { return (find.isEmpty ? "The shelf is empty." : "Nothing on the shelf matches \u{201C}\(find)\u{201D}.", []) }

        var entries: [[String: Any]] = []
        var given: [UUID] = []
        let options = Annotator.Options.agent
        // Without all the rules, nobody can say which recordings they withhold.
        let rules = ShelfDisk.rules()
        let text = sets.enumerated().map { index, set in
            let age = set.newest.formatted(.relative(presentation: .named))
            let heading = "Set \(index + 1): \(set.items.count) item\(set.items.count == 1 ? "" : "s"), newest \(age)"
            let shared = set.items.filter { item in
                rules.map { !$0.withholds(item, isBrowser: Browser.isOne(item.sourceBundleID)) } ?? (item.kind != .video)
            }
            let kept = set.items.count - shared.count
            let reason = rules == nil ? "because Snapario couldn’t read the privacy rules." : "by privacy rules. Snapario can’t hide details in video."
            let note = kept == 0 ? "" : "\n\(kept) recording\(kept == 1 ? "" : "s") withheld \(reason)"
            return heading + note + "\n" + ShelfStore.details(for: shared, frames: { frames(of: $0) }, parts: { file in
                let made = parts(of: file)
                if !made.isEmpty, !entries.isEmpty { entries[entries.count - 1]["parts"] = made.map(\.path) }
                return made
            }) { item in
                let target = folder.appendingPathComponent(item.id.uuidString, isDirectory: true)
                try? FileManager.default.removeItem(at: target)
                let file = item.kind == .image && (item.source.isCapture || Annotator.hasAdditions(item, options))
                    ? Annotator.export(item, options, into: target) : item.handout(finished: nil)
                guard let file else { return nil }
                var entry: [String: Any] = ["file": file.path, "set": index + 1, "source": item.agentSource,
                                            "type": item.kind.rawValue, "protected": item.keepsWordsIn]
                entry["numbered"] = item.showsNumbers
                entry["notes"] = (item.markers ?? []).enumerated().map { n, mark -> [String: Any] in
                    var note: [String: Any] = ["number": n + 1, "text": mark.note, "x": mark.x, "y": mark.y]
                    if let width = mark.width, let height = mark.height {
                        note["width"] = width
                        note["height"] = height
                    }
                    return note
                }
                entries.append(entry)
                given.append(item.id)
                return file
            }
        }.joined(separator: "\n\n")

        let ids = given.map(\.uuidString).joined(separator: ",")
        DistributedNotificationCenter.default().postNotificationName(fetched, object: ids, userInfo: nil, deliverImmediately: true)
        return (text, entries)
    }

    /// The key frames of a recording, written where the agent can read them.
    private static func frames(of item: ShelfItem) -> [KeyFrames.Frame] {
        guard item.kind == .video else { return [] }
        let target = folder.appendingPathComponent(item.id.uuidString, isDirectory: true)
        try? FileManager.default.removeItem(at: target)
        return KeyFrames.waitFor(item.url, into: target)
    }

    /// Rows in one part of a long page. Models shrink anything much larger.
    private static let partHeight = 1600

    /// A long page in parts that can be read, written beside it. None for any other picture.
    private static func parts(of file: URL) -> [URL] {
        guard file.path.hasPrefix(folder.path), let size = Upright.pixelSize(at: file), size.height > Annotator.maxLongSide,
              TallPicture.isTall(CGSize(width: size.width, height: size.height)), let image = Upright.image(at: file) else { return [] }
        return TallPicture.parts(of: image, most: partHeight).enumerated().compactMap { number, rows in
            let part = file.deletingLastPathComponent().appendingPathComponent("Part \(number + 1).png")
            return image.cropping(to: CGRect(x: 0, y: rows.lowerBound, width: image.width, height: rows.count))?.writePNG(to: part) == true ? part : nil
        }
    }

    /// Removes pictures made for items that have since left the shelf.
    private static func clearPictures(keeping ids: Set<UUID>) {
        let made = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        for entry in made where !ids.contains(where: { $0.uuidString == entry.lastPathComponent }) {
            try? FileManager.default.removeItem(at: entry)
        }
    }

    private static func send(_ id: Any, result: [String: Any]) {
        write(["jsonrpc": "2.0", "id": id, "result": result])
    }

    private static func send(_ id: Any, error: [String: Any]) {
        write(["jsonrpc": "2.0", "id": id, "error": error])
    }

    private static func write(_ message: [String: Any]) {
        guard var data = try? JSONSerialization.data(withJSONObject: message) else { return }
        data.append(0x0A)
        FileHandle.standardOutput.write(data)
    }
}
