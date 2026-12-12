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
                The newest screenshots and files on the user's Snapario shelf, for when they point at \
                something they captured without attaching it. Lists each item with the app and page it \
                shows or where it came from, its file path, and the user's numbered notes, which say \
                what to look at and are drawn on the picture at that spot. Note x and y are fractions from the top left. Boxes also \
                have fractional width and height. A recording comes with still \
                frames of the moments where the screen changed: read those, not the video. Read the \
                list first, then open only the pictures the request needs.
                """,
            "inputSchema": [
                "type": "object",
                "properties": [
                    "sets": [
                        "type": "integer", "minimum": 1, "maximum": maxSets,
                        "description": "How many of the newest sets to return. A set is a group of items captured together. Default 1, or all it can when searching.",
                    ],
                    "find": [
                        "type": "string",
                        "description": "Words to look for further back than the newest sets: a project (its folder's name), an app, a site, part of a page address or title. Only items matching all of them are returned.",
                    ],
                ],
            ],
        ]
    }

    /// Keep the text response for older clients. Both responses point at the same
    /// clean picture, with covers and numbered notes baked in.
    private static func shelf(sets count: Int, find: String) -> (text: String, items: [[String: Any]]) {
        let items = ShelfDisk.items().filter { FileManager.default.fileExists(atPath: $0.url.path) }
        clearPictures(keeping: Set(items.map(\.id)))
        let sets = Grouper.sets(from: items).matching(find).suffix(count).reversed()
        guard !sets.isEmpty else { return (find.isEmpty ? "The shelf is empty." : "Nothing on the shelf matches \u{201C}\(find)\u{201D}.", []) }

        var entries: [[String: Any]] = []
        let options = Annotator.Options.agent
        let rules = ShelfDisk.rules()
        let text = sets.enumerated().map { index, set in
            let age = set.newest.formatted(.relative(presentation: .named))
            let heading = "Set \(index + 1): \(set.items.count) item\(set.items.count == 1 ? "" : "s"), newest \(age)"
            let shared = set.items.filter { item in
                !rules.withholds(item, isBrowser: Browser.isOne(item.sourceBundleID))
            }
            let kept = set.items.count - shared.count
            let note = kept == 0 ? "" : "\n\(kept) recording\(kept == 1 ? "" : "s") held back: from a place set to be hidden, and video cannot be covered."
            return heading + note + "\n" + ShelfStore.details(for: shared, frames: { frames(of: $0) }) { item in
                let target = folder.appendingPathComponent(item.id.uuidString, isDirectory: true)
                try? FileManager.default.removeItem(at: target)
                let file = item.kind == .image && (item.source.isCapture || Annotator.hasAdditions(item, options))
                    ? Annotator.export(item, options, into: target) : item.handout(finished: nil)
                guard let file else { return nil }
                var entry: [String: Any] = ["file": file.path, "set": index + 1, "source": item.agentSource,
                                            "type": item.kind.rawValue, "protected": item.keepsWordsIn]
                entry["notes"] = (item.markers ?? []).enumerated().map { n, mark -> [String: Any] in
                    var note: [String: Any] = ["number": n + 1, "text": mark.note, "x": mark.x, "y": mark.y]
                    if let width = mark.width, let height = mark.height {
                        note["width"] = width
                        note["height"] = height
                    }
                    return note
                }
                entries.append(entry)
                return file
            }
        }.joined(separator: "\n\n")

        let ids = sets.flatMap { $0.items.map(\.id.uuidString) }.joined(separator: ",")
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
