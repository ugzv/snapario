import Observation
import SnaparioCore
import SwiftUI

extension View {
    /// Marks a control so the click-through check can find it and click it. Nothing in a
    /// release build.
    func checkpoint(_ name: String) -> some View {
        #if DEBUG
        background(Checkpoint(name: name))
        #else
        self
        #endif
    }
}

#if DEBUG
private struct Checkpoint: NSViewRepresentable {
    let name: String

    func makeNSView(context: Context) -> NSView { Mark() }

    func updateNSView(_ view: NSView, context: Context) {
        SelfCheck.marks.setObject(name as NSString, forKey: view)
    }

    private final class Mark: NSView {
        override func hitTest(_ point: NSPoint) -> NSView? { nil }
    }
}

/// Runs the app on a made-up shelf in a temporary folder and says what broke. `Tools/check.sh`
/// starts it. It keeps to itself: its own clipboard, and no shortcuts or watched folders.
final class SelfCheck {
    /// What `SNAPARIO_CHECK` can be set to.
    enum Mode: String, CaseIterable {
        /// Everything that needs no visible screen (`StoreCheck`).
        case store
        /// Draws the app's windows and exports to pictures, out of sight (`LookCheck`).
        case look
        /// Follows made-up pages while they scroll, out of sight (`ScrollCheck`).
        case scroll
        /// Clicks through the app, or only the part named (`ClickCheck`). Takes the screen.
        case clicks, isolation, video

        var takesTheScreen: Bool { [.clicks, .isolation, .video].contains(self) }
    }

    nonisolated static let isOn = ProcessInfo.processInfo.environment["SNAPARIO_CHECK"] != nil
    private static let mode = ProcessInfo.processInfo.environment["SNAPARIO_CHECK"].flatMap(Mode.init)
    /// True for a check that shows nothing on the screen.
    static let isUnseen = isOn && mode?.takesTheScreen != true
    nonisolated static let folder = FileManager.default.temporaryDirectory.appendingPathComponent("snapario-check-\(UUID().uuidString)", isDirectory: true)
    /// The marked controls now in some window.
    static let marks = NSMapTable<NSView, NSString>.weakToStrongObjects()

    /// More sets than one screenful, so the list has to load as it goes.
    static let olderCount = 80

    let store: ShelfStore
    let panel: ShelfPanel
    let capture: AreaCapture
    let menuBarTitle: () -> String
    private var failures = 0

    init(store: ShelfStore, panel: ShelfPanel, capture: AreaCapture, menuBarTitle: @escaping () -> String) {
        self.store = store
        self.panel = panel
        self.capture = capture
        self.menuBarTitle = menuBarTitle
        guard Self.isUnseen else { return }
        // Behind the wallpaper, where it is drawn as ever and no click of yours can land on it.
        panel.level = Self.behindTheWallpaper
        panel.ignoresMouseEvents = true
    }

    static let behindTheWallpaper = NSWindow.Level(Int(CGWindowLevelForKey(.desktopWindow)) - 1)

    func run() async {
        guard let mode = Self.mode else {
            print("SNAPARIO_CHECK is one of: " + Mode.allCases.map(\.rawValue).joined(separator: ", "))
            exit(2)
        }
        switch mode {
        case .store: await checkStore()
        case .look: await drawLooks()
        case .scroll: await checkScrolling()
        case .clicks, .isolation, .video: await checkByClicking(mode)
        }
        finish()
    }

    /// Someone may be typing in another app meanwhile. A check they do not see must never come to
    /// the front, nor take the keyboard for one of its panels, which AppKit does by a way of its own.
    private static func leaveTheKeyboard() {
        guard isUnseen else { return }
        func turnOff(_ type: AnyClass, _ name: String, _ nothing: Any) {
            guard let method = class_getInstanceMethod(type, NSSelectorFromString(name)) else {
                print("FAIL  \(name) is gone, so this check could take the keyboard. It was not run.")
                exit(1)
            }
            method_setImplementation(method, imp_implementationWithBlock(nothing))
        }
        let steal: @convention(block) (AnyObject, UInt32) -> Int32 = { _, _ in 0 }
        let obtain: @convention(block) (AnyObject) -> Void = { _ in }
        let activateOver: @convention(block) (AnyObject, Bool) -> Void = { _, _ in }
        let activateOther: @convention(block) (AnyObject, UInt) -> Bool = { _, _ in false }
        turnOff(NSApplication.self, "_stealKeyFocusWithOptions:", steal)
        turnOff(NSApplication.self, "_obtainKeyFocus", obtain)
        turnOff(NSApplication.self, "activate", obtain)
        turnOff(NSApplication.self, "activateIgnoringOtherApps:", activateOver)
        turnOff(NSRunningApplication.self, "activateWithOptions:", activateOther)
        // Whatever finds another way in ends the check at once.
        NotificationCenter.default.addObserver(forName: NSApplication.didBecomeActiveNotification, object: nil, queue: nil) { _ in
            print("FAIL  the check came to the front, over whatever you were doing. It was stopped.")
            exit(1)
        }
    }

    /// Writes the made-up shelf the check starts from. Called before the store reads it.
    static func seed() {
        leaveTheKeyboard()
        if mode == .look { return seedLook() }
        let pictures = folder.appendingPathComponent("Captures", isDirectory: true)
        try? FileManager.default.createDirectory(at: pictures, withIntermediateDirectories: true)
        let now = Date()
        // The shelf has two different pictures. Encode each once, then give every item its own file.
        let wide = picture(wide: true), regular = picture(wide: false)
        // The newest two arrived just now; the rest, far enough apart to be a set each, are older.
        let items = (0..<(olderCount + 2)).map { index in
            let url = pictures.appendingPathComponent("\(index).png")
            try? (index % 3 == 0 ? wide : regular).write(to: url)
            let age = index < 2 ? Double(index) * 60 : 3600 + Double(index) * 25 * 60
            var item = ShelfItem(url: url, kind: .image, source: .snapario, createdAt: now - age, ownsFile: true)
            item.title = "Made-up capture \(index)"
            // The name that once pushed the whole shelf out of shape.
            if index == 0 {
                item.title = String(repeating: "A very long name for a capture ", count: 4)
                item.sourceHost = "an-extremely-long-made-up-subdomain-for-the-layout-check.trycloudflare.example"
            }
            return item
        }
        try? JSONEncoder().encode(items).write(to: folder.appendingPathComponent("items.json"))
    }

    static func picture(wide: Bool) -> Data {
        let size = wide ? CGSize(width: 900, height: 300) : CGSize(width: 600, height: 460)
        let image = NSImage(size: size, flipped: false) { rect in
            NSColor.darkGray.setFill()
            rect.fill()
            NSColor.systemIndigo.setFill()
            NSRect(x: 30, y: 30, width: rect.width / 2, height: 24).fill()
            if !wide {
                let legend = NSAttributedString(string: "marigold.test", attributes: [
                    .foregroundColor: NSColor.white, .font: NSFont.systemFont(ofSize: 44, weight: .semibold)
                ])
                legend.draw(at: NSPoint(x: 55, y: 120))
            }
            return true
        }
        return image.tiffRepresentation.flatMap(NSBitmapImageRep.init(data:))?.representation(using: .png, properties: [:]) ?? Data()
    }

    func finish() -> Never {
        print(failures == 0 ? "All checks passed." : "\(failures) checks failed.")
        fflush(stdout)
        try? FileManager.default.removeItem(at: Self.folder)
        NSPasteboard.shelf.clearContents()
        exit(failures == 0 ? 0 : 1)
    }

    func expect(_ ok: Bool, _ what: String) {
        if !ok { failures += 1 }
        print(ok ? "ok    \(what)" : "FAIL  \(what)")
        fflush(stdout)
    }

    func pause(_ seconds: Double) async {
        try? await Task.sleep(for: .seconds(seconds))
    }

    func wait(_ seconds: Double = 5, until ready: () -> Bool) async -> Bool {
        let end = Date().addingTimeInterval(seconds)
        while !ready() {
            if Date() > end { return false }
            await pause(0.1)
        }
        return true
    }
}
#endif
