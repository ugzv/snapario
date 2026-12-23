import AppKit
import SwiftUI

/// The strip beside a screenshot that is getting longer: Done at the top, and under it the
/// picture so far, coming out like a receipt. Snapario's own windows are left out of what is
/// captured, so it never shows in it.
final class LongCaptureStrip: NSPanel {
    private static let width: CGFloat = 148
    /// Its clear margin included.
    private static let gap: CGFloat = 0
    private let capture: LongCapture

    init(beside area: CGRect, capture: LongCapture) {
        self.capture = capture
        super.init(contentRect: .zero, styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        makeOverlay()
        hidesOnDeactivate = false
        let room = (NSScreen.screens.first { $0.frame.contains(CGPoint(x: area.midX, y: area.midY)) } ?? NSScreen.main)?.visibleFrame ?? area
        let place = Self.place(beside: area, in: room, avoiding: NSApp.windows.filter { $0 is ShelfPanel && $0.isVisible }.map(\.frame))
        let host = NSHostingView(rootView: LongCaptureView(capture: capture, height: place.height))
        host.leaveWindowAlone()
        contentView = host
        setFrame(place, display: true)
        alphaValue = 0
        orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { $0.duration = 0.18; animator().alphaValue = 1 }
    }

    override var canBecomeKey: Bool { false }

    /// To the right of the place, or the left where the right is full. A place as wide as the
    /// screen gets it inside, on the right.
    static func place(beside area: CGRect, in room: CGRect, avoiding taken: [CGRect]) -> CGRect {
        let height = min(max(area.height + 24, 320), 620, room.height)
        let y = min(max(area.maxY + 12 - height, room.minY), room.maxY - height)
        let sides = [area.maxX + gap, area.minX - gap - width].map { CGRect(x: $0, y: y, width: width, height: height) }
            .filter { $0.minX >= room.minX && $0.maxX <= room.maxX }
        return sides.first { side in !taken.contains { $0.intersects(side) } } ?? sides.first
            ?? CGRect(x: min(area.maxX, room.maxX) - width - 16, y: y, width: width, height: height)
    }

    /// Where the small picture is, in global top-left-origin points, for the finished one to
    /// lift off from.
    var picturePlace: CGRect {
        let size = LongCaptureView.pictureSize(for: capture, in: frame.height)
        return CGRect(x: frame.midX - size.width / 2, y: frame.maxY - LongCaptureView.top(for: capture) - size.height, width: size.width, height: size.height).flippedOnMainScreen
    }

    func leave() {
        NSAnimationContext.runAnimationGroup({ $0.duration = 0.15; animator().alphaValue = 0 }, completionHandler: { [self] in
            MainActor.assumeIsolated { orderOut(nil) }
        })
    }
}

struct LongCaptureView: View {
    let capture: LongCapture
    let height: CGFloat

    /// What is above the picture: the window's margin, and one row of buttons or two.
    static func top(for capture: LongCapture) -> CGFloat { 12 + 8 + 34 + 8 + (hasScrollButton(capture) ? 6 + 28 : 0) }
    /// Only for those who switched it on.
    private static func hasScrollButton(_ capture: LongCapture) -> Bool { capture.scrollsItself || capture.isAsking || AutoScroll.isReady }
    private static let across: CGFloat = 100
    /// The margin, and the line of text under the picture.
    private static let bottom: CGFloat = 12 + 8 + 38

    static func pictureSize(for capture: LongCapture, in height: CGFloat) -> CGSize {
        guard let image = capture.preview else { return CGSize(width: across, height: 40) }
        return CGSize(width: across, height: min(across * CGFloat(image.height) / CGFloat(image.width), height - top(for: capture) - bottom - (capture.offersItself ? 36 : 0)))
    }

    var body: some View {
        let size = Self.pictureSize(for: capture, in: height)
        VStack(spacing: 8) {
            VStack(spacing: 6) {
                HStack(spacing: 4) {
                    Button { capture.done() } label: {
                        HStack(spacing: 4) {
                            Text("Done")
                            if capture.takesKeys { Image(systemName: "return").imageScale(.small).opacity(0.8) }
                        }
                        .font(.callout.weight(.semibold))
                        .foregroundStyle(.white)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(Brand.orange, in: .rect(cornerRadius: 10))
                        .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .checkpoint("longDone")
                    Button { capture.cancel() } label: {
                        Image(systemName: "xmark")
                            .font(.caption.weight(.semibold))
                            .foregroundStyle(.white.opacity(0.8))
                            .frame(width: 28)
                            .frame(maxHeight: .infinity)
                            .background(.white.opacity(0.12), in: .rect(cornerRadius: 10))
                            .contentShape(.rect)
                    }
                    .buttonStyle(.plain)
                    .help(capture.wasAsked ? "Cancel" : "Keep only the short screenshot")
                    .accessibilityLabel(capture.wasAsked ? "Cancel" : "Keep only the short screenshot")
                    .checkpoint("longCancel")
                }
                .frame(width: 108, height: 34)
                if Self.hasScrollButton(capture) { scrollButton }
            }
            .opacity(capture.phase == .saving ? 0 : 1)
            .overlay { if capture.phase == .saving { ProgressView().controlSize(.small) } }

            if let image = capture.preview {
                // The end that is growing is the one in sight.
                Color.clear
                    .frame(width: size.width, height: size.height)
                    .overlay(alignment: capture.growsUp ? .top : .bottom) {
                        Image(decorative: image, scale: 1)
                            .resizable()
                            .interpolation(.medium)
                            .frame(width: size.width, height: size.width * CGFloat(image.height) / CGFloat(image.width))
                    }
                    .clipShape(.rect(cornerRadius: 5))
                    .opacity(capture.phase == .lost ? 0.45 : 1)
            }
            if let message {
                Text(message)
                    .contentTransition(.opacity)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(.white)
                    .multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(width: 108)
            }
            if capture.offersItself, !Self.hasScrollButton(capture), capture.phase != .saving { scrollButton }
        }
        .padding(8)
        .background(.black.opacity(0.6), in: .rect(cornerRadius: 18))
        .glassEffect(.regular, in: .rect(cornerRadius: 18))
        .environment(\.colorScheme, .dark)
        .fontDesign(.rounded)
        .animation(.easeOut(duration: 0.15), value: capture.phase)
        .padding(12)
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
    }

    /// Starts and stops the page scrolling by itself, and says which it is doing.
    private var scrollButton: some View {
        let on = capture.scrollsItself
        return Button { capture.toggleScrolling() } label: {
            Label(on ? "Pause" : capture.isAsking ? "By hand" : capture.offersItself ? "Scroll for me" : "Auto-scroll", systemImage: on ? "pause.fill" : capture.isAsking ? "hand.point.up.left" : "play.fill")
                .labelStyle(TightLabel())
                .font(.caption.weight(.semibold))
                .foregroundStyle(.white)
                .frame(width: 108, height: 28)
                .background(.white.opacity(0.14), in: .rect(cornerRadius: 9))
                .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .disabled(capture.phase == .full)
        .opacity(capture.phase == .full ? 0.35 : 1)
        .help(on ? "Go on by hand" : "Snapario scrolls to the end of the page")
        .checkpoint("longAuto")
    }

    private var message: String? {
        if capture.isAsking { return "Turn on Snapario in Accessibility. Then it scrolls." }
        if capture.isHeld { return "Point at the page to go on." }
        if capture.scrollsItself, capture.phase == .waiting || capture.phase == .growing { return capture.takesKeys ? "Scrolling to the end. ↩ stops here." : "Scrolling to the end." }
        if capture.cannotScroll, capture.phase != .lost, capture.phase != .saving { return "This page has to be scrolled by hand." }
        return switch capture.phase {
        case .waiting: "Scroll down the page."
        case .growing: capture.takesKeys ? "Keep scrolling, then press ↩." : "Keep scrolling, then click Done."
        case .lost: "Too fast to follow. Scroll back \(capture.growsUp ? "down" : "up") a little."
        case .full: "One picture can’t get longer. \(capture.takesKeys ? "Press ↩" : "Click Done") to save it."
        case .saving: "Putting it together…"
        }
    }
}

/// An icon close to its word.
private struct TightLabel: LabelStyle {
    func makeBody(configuration: Configuration) -> some View {
        HStack(spacing: 5) {
            configuration.icon.imageScale(.small)
            configuration.title
        }
    }
}

/// Says over the page that scrolling makes the picture longer: after the first few screenshots,
/// and each time a scrolling one was asked for. It takes no clicks.
final class LongCaptureHint: NSWindow {
    let words: LongCaptureHintView.Words

    init(in area: CGRect, text: LongCaptureHintView.Words = .canScroll) {
        words = text
        super.init(contentRect: .zero, styleMask: .borderless, backing: .buffered, defer: false)
        makeOverlay()
        ignoresMouseEvents = true
        let host = NSHostingView(rootView: LongCaptureHintView(words: text))
        host.leaveWindowAlone()
        contentView = host
        let size = host.fittingSize
        setFrame(CGRect(x: area.midX - size.width / 2, y: area.minY + 12, width: size.width, height: size.height), display: true)
        alphaValue = 0
        orderFrontRegardless()
        NSAnimationContext.runAnimationGroup { $0.duration = 0.25; animator().alphaValue = 1 }
    }

    func leave() {
        NSAnimationContext.runAnimationGroup({ $0.duration = 0.2; animator().alphaValue = 0 }, completionHandler: { [self] in
            MainActor.assumeIsolated { orderOut(nil) }
        })
    }
}

struct LongCaptureHintView: View {
    enum Words: String {
        case canScroll = "Scroll on for a longer picture"
        case scrollNow = "Now scroll down the page"
        case scrollsItself = "Scrolling for you. Press ↩ to stop."
        case tooFast = "Too fast. Scroll back up a little."
        case tooFastUp = "Too fast. Scroll back down a little."

        var isLost: Bool { self == .tooFast || self == .tooFastUp }
    }

    var words = Words.canScroll

    var body: some View {
        Label(words.rawValue, systemImage: words == .tooFast ? "arrow.up" : "arrow.down")
            .symbolEffect(words == .tooFast ? WiggleSymbolEffect.wiggle.up : .wiggle.down, options: .repeat(.periodic(delay: 1.2)), isActive: words != .canScroll && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion)
            .font(.callout.weight(.medium))
            .foregroundStyle(.white)
            .padding(.horizontal, 14)
            .frame(height: 34)
            .background(.black.opacity(0.6), in: .capsule)
            .glassEffect(.regular, in: .capsule)
            .environment(\.colorScheme, .dark)
            .fontDesign(.rounded)
            .fixedSize()
            .padding(12)
    }
}
