import AppKit
import os
import UniformTypeIdentifiers

extension NSPasteboard {
    /// Where the shelf copies to and takes from: the clipboard, except in the click-through
    /// check, which leaves yours alone.
    static var shelf: NSPasteboard {
        #if DEBUG
        if SelfCheck.isOn { return NSPasteboard(name: NSPasteboard.Name("com.futuristica.snapario.check.\(ProcessInfo.processInfo.processIdentifier)")) }
        #endif
        return .general
    }
}

/// A capture Snapario puts on the clipboard, set up to tell whether it gets pasted.
///
/// The file and the picture are first copied the ordinary way, so a clipboard history keeps
/// them. Shortly after, they are written again marked transient, which such tools leave
/// alone, with the picture held back: an app that pastes it has to ask for it. Some apps
/// also ask with nobody pasting, so a request counts only while ⌘ or ⌃ is held. A paste
/// from a menu goes unnoticed, which is better than the shelf leaving on a paste that
/// never happened.
final class OwnClipboard: NSObject, NSPasteboardItemDataProvider {
    private static let transient = NSPasteboard.PasteboardType("org.nspasteboard.TransientType")
    private static let jpeg = NSPasteboard.PasteboardType(UTType.jpeg.identifier)
    /// Long enough for a clipboard history to take the ordinary copy first.
    private static let armDelay: Duration = .seconds(1.5)
    /// After a request that was no paste, the watch is set again this soon, so a paste right
    /// behind it still counts. Only so often, in case something asks after every write.
    private static let rearmDelay: Duration = .milliseconds(200)
    private static let rearms = 20
    private static let log = Logger.snapario("paste")

    /// The item whose picture was last put on the clipboard.
    private(set) var item: UUID?
    private(set) var forAgent = false
    private var file: URL?
    private var onPaste: (() -> Void)?
    /// The clipboard's change count after the last write.
    private var written = -1
    private var rearmsLeft = 0
    private var arming: Task<Void, Never>?

    /// True while the clipboard still holds what was last put on it here.
    var holds: Bool { NSPasteboard.shelf.changeCount == written }

    /// Copies the picture as both a named file and an image, so a paste gives the file where
    /// files are taken and the image elsewhere. The clipboard watcher skips anything that
    /// carries a file. Nothing happens when the picture cannot be read.
    func put(_ file: URL, of item: UUID, forAgent: Bool = false, onPaste: @escaping () -> Void) {
        let pictures = Self.pictures(file)
        guard pictures.allSatisfy({ $0.data != nil }) else { return }
        self.item = item
        self.file = file
        self.forAgent = forAgent
        self.onPaste = onPaste
        rearmsLeft = Self.rearms
        write(file) { entry in
            for picture in pictures { picture.data.map { _ = entry.setData($0, forType: picture.type) } }
        }
        arm()
    }

    /// A lighter picture comes first, for apps that take pictures and not files. Some take only a PNG.
    private static func pictures(_ file: URL) -> [(type: NSPasteboard.PasteboardType, data: Data?)] {
        let exact = Annotator.exact(file)
        let png = (type: NSPasteboard.PasteboardType.png, data: try? Data(contentsOf: exact))
        return exact == file ? [png] : [(jpeg, try? Data(contentsOf: file)), png]
    }

    func stopWatching() {
        onPaste = nil
    }

    private func write(_ file: URL, picture: (NSPasteboardItem) -> Void) {
        let entry = NSPasteboardItem()
        entry.setString(file.absoluteString, forType: .fileURL)
        picture(entry)
        NSPasteboard.shelf.clearContents()
        NSPasteboard.shelf.writeObjects([entry])
        written = NSPasteboard.shelf.changeCount
    }

    /// Writes the same entry again with the picture held back, unless something else was
    /// copied meanwhile.
    private func arm(after delay: Duration = armDelay) {
        arming?.cancel()
        arming = Task {
            try? await Task.sleep(for: delay)
            guard !Task.isCancelled, holds, let file else { return }
            write(file) {
                $0.setData(Data(), forType: Self.transient)
                $0.setDataProvider(self, forTypes: Self.pictures(file).map(\.type))
            }
        }
    }

    /// Someone wants the picture that was held back.
    nonisolated func pasteboard(_ pasteboard: NSPasteboard?, item: NSPasteboardItem, provideDataForType type: NSPasteboard.PasteboardType) {
        guard let picture = MainActor.assumeIsolated({ heldPictureAsked(as: type) }) else { return }
        item.setData(picture, forType: type)
    }

    /// The picture to answer with. Counts the request as a paste, or sets the watch again.
    private func heldPictureAsked(as type: NSPasteboard.PasteboardType) -> Data? {
        guard let file, let picture = Self.pictures(file).first(where: { $0.type == type })?.data else { return nil }
        guard let onPaste else { return picture }
        let pasted = !NSEvent.modifierFlags.isDisjoint(with: [.command, .control])
        // For telling, from the log, what asked when a paste seems to have been missed.
        Self.log.notice("Held picture asked for with \(pasted ? "a key" : "no key", privacy: .public) held, front app \(NSWorkspace.shared.frontmostApplication?.bundleIdentifier ?? "unknown", privacy: .public)")
        if pasted {
            self.onPaste = nil
            // Marking it used can write the clipboard, which must wait until this paste has its data.
            DispatchQueue.main.async { onPaste() }
        } else if rearmsLeft > 0 {
            rearmsLeft -= 1
            arm(after: Self.rearmDelay)
        }
        return picture
    }
}
