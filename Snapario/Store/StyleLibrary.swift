import AppKit
import CryptoKit
import Observation
import SnaparioCore

/// Imported images and wallpaper snapshots are local PNGs. A preset or a
/// screenshot keeps its image even after it is removed from the gallery.
@Observable
final class StyleLibrary {
    static let shared = StyleLibrary(folder: ShelfDisk.folder)
    struct Preset: Identifiable, Codable {
        let id: UUID
        var name: String
        var frame: CaptureFrame
    }
    struct Asset: Identifiable, Codable {
        let id: UUID
        let name: String
        let logo: Bool
    }
    enum Slot: String, Codable, CaseIterable, Identifiable {
        var id: String { rawValue }
        case window = "Windows", selection = "Cards and controls", plain = "Text, photos and areas"
    }
    private struct Contents: Codable {
        var assets: [Asset] = []
        var presets: [Preset] = []
        var favorites = Set<String>()
        var defaults: [Slot: CaptureFrame] = [:]
    }

    private var contents: Contents
    private let file: URL
    let folder: URL
    private let readable: Bool
    var error: String?
    var assets: [Asset] { contents.assets }
    var presets: [Preset] { contents.presets }
    var favorites: Set<String> { contents.favorites }

    init(folder: URL) {
        self.folder = folder.appendingPathComponent("StyleImages", isDirectory: true)
        file = folder.appendingPathComponent("styles.json")
        let loaded = (try? Data(contentsOf: file)).flatMap { try? JSONDecoder().decode(Contents.self, from: $0) }
        readable = loaded != nil || !FileManager.default.fileExists(atPath: file.path)
        contents = loaded ?? Contents()
    }

    private func change(_ update: (inout Contents) -> Void) {
        guard readable else { error = "Couldn’t read the style library. Your previous styles are still on disk."; return }
        var copy = contents
        update(&copy)
        do {
            try JSONEncoder().encode(copy).write(to: file, options: .atomic)
            contents = copy
        } catch { self.error = "Couldn’t save your styles." }
    }

    func favorite(_ key: String) {
        change { if !$0.favorites.insert(key).inserted { $0.favorites.remove(key) } }
    }

    func save(_ frame: CaptureFrame, named name: String) {
        let title = String(name.trimmingCharacters(in: .whitespacesAndNewlines).prefix(48))
        guard !title.isEmpty else { return }
        change { data in
            var unique = title
            var index = 2
            while data.presets.contains(where: { $0.name == unique }) {
                unique = "\(title) \(index)"
                index += 1
            }
            data.presets.append(Preset(id: UUID(), name: unique, frame: frame.applying(to: nil)))
        }
    }

    func removePreset(_ id: UUID) { change { $0.presets.removeAll { $0.id == id } } }

    func removeAsset(_ asset: Asset) {
        change {
            $0.assets.removeAll { $0.id == asset.id && $0.logo == asset.logo }
            $0.favorites.remove(asset.id.uuidString)
        }
    }

    func setDefault(_ frame: CaptureFrame?, for slot: Slot) {
        change { $0.defaults[slot] = frame?.applying(to: nil) }
    }

    func defaultFrame(for slot: Slot) -> CaptureFrame? { contents.defaults[slot] }

    func frame(for capture: Capture) -> CaptureFrame? {
        let slot: Slot = capture.windowID != nil ? .window :
            ((capture.frame?.background ?? .clean) == .clean ? .plain : .selection)
        if let configured = contents.defaults[slot] { return configured.applying(to: capture.frame) }
        if slot == .window { return CaptureFrame(UserDefaults.standard.on(Setting.frameWindowCaptures) ? .desktop : .clean) }
        var frame = capture.frame
        if !UserDefaults.standard.on(Setting.smartFrames) { frame?.background = .clean }
        return frame
    }

    func url(_ id: UUID) -> URL { folder.appendingPathComponent(id.uuidString + ".png") }

    func load(_ file: URL, logo: Bool) async -> UUID? {
        let target = folder
        let result = await Task.detached(priority: .userInitiated) {
            let access = file.startAccessingSecurityScopedResource()
            defer { if access { file.stopAccessingSecurityScopedResource() } }
            guard let image = Self.thumbnail(file, limit: logo ? 1024 : 4096) else { return nil as UUID? }
            return Self.keep(image, in: target)
        }.value
        guard let result else { error = "Couldn’t import this picture. Try another image."; return nil }
        if !assets.contains(where: { $0.id == result && $0.logo == logo }) {
            change { $0.assets.append(Asset(id: result, name: file.deletingPathExtension().lastPathComponent, logo: logo)) }
        }
        return result
    }

    nonisolated static func thumbnail(_ url: URL, limit: Int) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: limit
        ] as CFDictionary)
    }

    nonisolated static func keep(_ image: CGImage, in folder: URL) -> UUID? {
        guard let data = image.encoded(as: .png) else { return nil }
        let hash = SHA256.hash(data: data)
        let id = hash.withUnsafeBytes { UUID(uuid: $0.loadUnaligned(as: uuid_t.self)) }
        let destination = folder.appendingPathComponent(id.uuidString + ".png")
        do {
            if !FileManager.default.fileExists(atPath: destination.path) {
                try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
                try data.write(to: destination, options: .atomic)
            }
            return id
        } catch { return nil }
    }

    /// Only run after a successful shelf load. Styles being edited and Undo
    /// history can keep removed images alive until the app quits.
    func cleanUp(items: [ShelfItem]) {
        guard readable, let files = try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil) else { return }
        let frames = items.compactMap(\.frame) + presets.map(\.frame) + contents.defaults.values
        var used = Set(assets.map(\.id) + items.compactMap(\.desktopImage))
        for frame in frames {
            if let id = frame.wallpaper { used.insert(id) }
            if let id = frame.watermark { used.insert(id) }
        }
        for file in files where file.pathExtension == "png" {
            if let id = UUID(uuidString: file.deletingPathExtension().lastPathComponent), !used.contains(id) {
                try? FileManager.default.removeItem(at: file)
            }
        }
    }
}
