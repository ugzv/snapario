import AppKit
import SnaparioCore
import SwiftUI

/// The small bar beside what is being recorded: start it, watch the time, stop it or throw
/// it away. Snapario's own windows are left out of recordings, so it never shows in one.
final class RecordingBar: NSPanel {
    private let session: RecordingSession
    /// The picked place, in AppKit screen points.
    private let area: CGRect
    /// The space between the bar and the place it belongs to, its own clear margin included.
    private static let gap: CGFloat = 0

    init(beside area: CGRect, session: RecordingSession) {
        self.area = area
        self.session = session
        super.init(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        makeOverlay()
        hidesOnDeactivate = false
        let host = NSHostingView(rootView: RecordingBarView(session: session).onGeometryChange(for: CGSize.self, of: \.size) { [weak self] size in
            self?.place(size)
        })
        host.leaveWindowAlone()
        contentView = host
        place(host.fittingSize)
        orderFrontRegardless()
        // Key without activating Snapario, so Return and Escape work and the app below
        // keeps its state.
        makeKey()
    }

    override var canBecomeKey: Bool { true }

    override func keyDown(with event: NSEvent) {
        switch event.keyCode {
        case let key where Key.returns.contains(key): if !event.isARepeat { session.start() }
        case Key.escape: if session.phase == .ready { session.cancel() } // Escape never throws away
        default: super.keyDown(with: event)
        }
    }

    /// Start on the selection. Move the timer and Stop out of the way once recording.
    private func place(_ size: CGSize) {
        guard size.width > 0, size.height > 0 else { return }
        let middle = CGPoint(x: area.midX, y: area.midY)
        guard let screen = NSScreen.screens.first(where: { $0.frame.contains(middle) }) ?? NSScreen.main else { return }
        let room = screen.visibleFrame
        let y: CGFloat
        if session.phase == .ready {
            y = min(max(area.midY - size.height / 2, room.minY), room.maxY - size.height)
        } else {
            let below = area.minY - Self.gap - size.height
            let above = area.maxY + Self.gap
            y = below >= room.minY ? below : above + size.height <= room.maxY ? above : max(area.minY, room.minY) + 16
        }
        let x = min(max(area.midX - size.width / 2, room.minX), room.maxX - size.width)
        setFrame(NSRect(x: x, y: y, width: size.width, height: size.height), display: true)
    }
}

/// The capture bar carrying on: the same glass and buttons. The red button is the next step, and
/// shows a spinner while that is under way, so the bar keeps its shape.
struct RecordingBarView: View {
    let session: RecordingSession

    /// Room for "Start Recording" on one line.
    private static let mainWidth: CGFloat = 104
    /// Deeper than the system's, to stand apart from the orange and carry white text.
    private static let red = Color(.sRGB, red: 0.86, green: 0.13, blue: 0.17)

    var body: some View {
        let starting = session.starting, saving = session.phase == .saving
        BarGlass {} content: {
            if session.phase == .ready {
                Choice(starting ? "Starting…" : "Start Recording", icon: .record, key: starting ? "" : "↩", on: false, tint: Self.red, main: true, busy: starting,
                       width: Self.mainWidth, name: "recordStart", action: session.start)
                BarSeparator()
                Choice("Cancel", icon: .cancel, key: "esc", on: false, action: session.cancel)
                    .disabled(starting)
                    .opacity(starting ? 0.35 : 1)
            } else {
                clock
                Choice(saving ? "Saving…" : "Stop & Save", icon: .stop, key: saving ? "" : Shortcut.chosen(.record)?.label ?? "", on: false, tint: saving ? nil : Self.red, main: true, busy: saving,
                       width: Self.mainWidth, name: "recordStop", action: session.stop)
                BarSeparator()
                Choice("Discard", icon: .trash, key: "", on: false, action: session.cancel)
                    .help("Discard without saving")
                    .disabled(saving)
                    .opacity(saving ? 0.35 : 1)
            }
        }
        .fixedSize()
    }

    /// The running time is what says it has started. It stands still once it is over.
    private var clock: some View {
        HStack(spacing: 7) {
            if case .recording(let since) = session.phase {
                // It pulses over a still one, so it never fades away.
                dot(.red).symbolEffect(.pulse).background { dot(.red.opacity(0.7)) }.accessibilityLabel("Recording")
                TimelineView(.periodic(from: since, by: 1)) { time($0.date.timeIntervalSince(since)) }
            } else {
                dot(.white.opacity(0.4)).accessibilityLabel("Recorded")
                time(session.recorded)
            }
        }
        .frame(width: 84)
        .accessibilityElement(children: .combine)
    }

    private func dot(_ color: Color) -> some View {
        Image(systemName: "circle.fill").font(.system(size: 10)).foregroundStyle(color)
    }

    private func time(_ seconds: TimeInterval) -> some View {
        Text(seconds.asClock).font(.title2.weight(.semibold)).monospacedDigit().foregroundStyle(.white)
    }
}

/// A line round a place on screen.
final class PlaceOutline: NSWindow {
    init(around area: CGRect, line: some View) {
        var frame = area.insetBy(dx: -3, dy: -3)
        // A whole screen's line is drawn just inside it, where it can be seen.
        if let screen = NSScreen.screens.first(where: { $0.frame.contains(CGPoint(x: area.midX, y: area.midY)) }) {
            frame = frame.intersection(screen.frame)
        }
        super.init(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
        makeOverlay()
        ignoresMouseEvents = true
        let host = NSHostingView(rootView: line)
        host.leaveWindowAlone()
        contentView = host
        setFrame(frame, display: false)
        orderFrontRegardless()
    }
}

/// The line round what is recorded: dashed while it waits, solid while it records.
struct RecordingLine: View {
    let session: RecordingSession

    var body: some View {
        RoundedRectangle(cornerRadius: 6)
            .strokeBorder(.red, style: StrokeStyle(lineWidth: 2.5, dash: session.phase == .ready ? [8, 6] : []))
    }
}
