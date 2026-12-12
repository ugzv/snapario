import AppKit
import SwiftUI

/// The small bar beside what is being recorded: start it, watch the time, stop it or throw
/// it away. Snapario's own windows are left out of recordings, so it never shows in one.
final class RecordingBar: NSPanel {
    private let session: RecordingSession
    /// The picked place, in AppKit screen points.
    private let area: CGRect
    /// The space between the bar and the place it belongs to, its own clear margin included.
    private static let gap: CGFloat = 2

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

private struct RecordingBarView: View {
    let session: RecordingSession

    var body: some View {
        HStack(spacing: 10) {
            switch session.phase {
            case .ready where !session.starting:
                Button(action: session.start) {
                    Label("Start Recording", systemImage: "record.circle")
                    Image(systemName: "return")
                        .imageScale(.small)
                }
                .buttonStyle(.glassProminent)
                .tint(.red)
                .checkpoint("recordStart")
                Button("Cancel") { session.cancel() }
                    .buttonStyle(.glass)
            case .recording(let since):
                Image(systemName: "record.circle.fill")
                    .foregroundStyle(.red)
                    .symbolEffect(.pulse)
                    .padding(.leading, 6)
                // The running time is what says it has started.
                TimelineView(.periodic(from: since, by: 1)) { timeline in
                    Text("Recording \(timeline.date.timeIntervalSince(since).asClock)")
                        .monospacedDigit()
                        .fontWeight(.semibold)
                }
                Button("Stop & Save", systemImage: "stop.fill") { session.stop() }
                    .buttonStyle(.glassProminent)
                    .tint(.red)
                    .checkpoint("recordStop")
                Button("Discard Recording", systemImage: "trash") { session.cancel() }
                    .labelStyle(.iconOnly)
                    .buttonStyle(.glass)
                    .help("Throw this recording away")
            case .ready, .saving:
                ProgressView()
                    .controlSize(.small)
                    .padding(.leading, 6)
                Text(session.starting ? "Starting…" : "Saving…")
                    .fontWeight(.semibold)
                    .padding(.trailing, 6)
            }
        }
        .controlSize(.large)
        .frame(height: 30)
        .padding(8)
        .background(.black.opacity(0.55), in: .capsule)
        .glassEffect(.regular, in: .capsule)
        .environment(\.colorScheme, .dark)
        .fontDesign(.rounded)
        .fixedSize()
        // Clear room round the glass for its shadow.
        .padding(10)
    }
}

/// A red line round the picked place: dashed while it waits, solid while it records.
final class RecordingOutline: NSWindow {
    init(around area: CGRect, session: RecordingSession) {
        var frame = area.insetBy(dx: -3, dy: -3)
        // A whole screen's line is drawn just inside it, where it can be seen.
        if let screen = NSScreen.screens.first(where: { $0.frame.contains(CGPoint(x: area.midX, y: area.midY)) }) {
            frame = frame.intersection(screen.frame)
        }
        super.init(contentRect: frame, styleMask: .borderless, backing: .buffered, defer: false)
        makeOverlay()
        ignoresMouseEvents = true
        let host = NSHostingView(rootView: OutlineView(session: session))
        host.leaveWindowAlone()
        contentView = host
        setFrame(frame, display: false)
        orderFrontRegardless()
    }

    private struct OutlineView: View {
        let session: RecordingSession

        var body: some View {
            RoundedRectangle(cornerRadius: 6)
                .strokeBorder(.red, style: StrokeStyle(lineWidth: 2.5, dash: session.phase == .ready ? [8, 6] : []))
        }
    }
}
