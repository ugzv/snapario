import AppKit
import Observation
import SnaparioCore
import SwiftUI

/// Draws the selection: the dimmed screen with a clear cut-out, the highlight that glides to
/// whatever is under the pointer, the frame of a drag, and small glass labels. It takes no
/// input; the AppKit view beneath it does.
struct SelectionOverlay: View {
    let state: SelectionState

    @Environment(\.accessibilityReduceMotion) private var calm
    @State private var shown = false

    private static let windowRadius: CGFloat = 12
    private static let thingRadius: CGFloat = 7

    /// How the highlight moves from one thing to the next.
    static let glide = Animation.spring(response: 0.24, dampingFraction: 0.82)

    var body: some View {
        GeometryReader { proxy in
            let bounds = CGRect(origin: .zero, size: proxy.size)
            if let marking = state.marking {
                MarkingOverlay(marking: marking)
            } else {
                picking(in: bounds)
            }
        }
        .ignoresSafeArea()
        .fontDesign(.rounded)
        // The screen dims in as the selection opens, so the freeze is felt and not a jolt.
        .opacity(shown || calm ? 1 : 0)
        .onAppear { withAnimation(.easeOut(duration: 0.16)) { shown = true } }
    }

    private func picking(in bounds: CGRect) -> some View {
        let target = state.target
        let cutout = target?.rect ?? state.area
        let radius = target.map { $0.cornerRadius ?? ($0.window == nil ? Self.thingRadius : Self.windowRadius) } ?? 0

        return ZStack(alignment: .topLeading) {
            Dim(cutout: cutout ?? collapsed(at: state.pointer, in: bounds), radius: radius)
                .fill(.black.opacity(state.windowMode ? 0.38 : 0.3), style: FillStyle(eoFill: true))

            // Hairlines through the pointer, to line the first corner of a drag up with an edge.
            if !state.windowMode, !state.overBar, state.area == nil, let pointer = state.pointer {
                guides(at: pointer, in: bounds, labelled: target == nil)
            }
            if let target {
                highlight(target, radius: radius, in: bounds)
            } else if let area = state.area, area.width > 0, area.height > 0 {
                areaFrame(area, in: bounds)
            }
            SnapLines(guides: state.guides)
        }
        .animation(calm ? nil : Self.glide, value: state.target)
        .animation(calm ? nil : .easeOut(duration: 0.15), value: state.windowMode)
    }

    /// With nothing chosen the cut-out shrinks to a point, so it can grow from the pointer.
    private func collapsed(at pointer: CGPoint?, in bounds: CGRect) -> CGRect {
        CGRect(origin: pointer ?? CGPoint(x: bounds.midX, y: bounds.midY), size: .zero)
    }

    // MARK: What a click takes

    private func highlight(_ target: SelectionState.Target, radius: CGFloat, in bounds: CGRect) -> some View {
        let rect = target.rect
        let frame = rect.insetBy(dx: -2, dy: -2).intersection(bounds)
        // Below it, or above where the screen ends, or else inside.
        let below = rect.maxY + 38 < bounds.maxY
        let above = rect.minY - 38 > bounds.minY
        let y = below ? rect.maxY + 21 : above ? rect.minY - 21 : rect.maxY - 22

        return ZStack(alignment: .topLeading) {
            RoundedRectangle(cornerRadius: radius + 2, style: .circular)
                .fill(.tint.opacity(target.window == nil ? 0.06 : 0.12))
                .strokeBorder(.tint, lineWidth: 2)
                .shadow(color: .accentColor.opacity(0.65), radius: 9)
                .frame(width: frame.width, height: frame.height)
                .offset(x: frame.minX, y: frame.minY)

            HStack(spacing: 7) {
                if let window = target.window {
                    if let icon = NSRunningApplication(processIdentifier: window.pid)?.icon {
                        Image(nsImage: icon).resizable().frame(width: 18, height: 18)
                    }
                    Text(window.name ?? "Window").fontWeight(.semibold)
                }
                Text("\(Int(rect.width)) × \(Int(rect.height))")
                    .monospacedDigit()
                    .contentTransition(.numericText())
                if target.hasLevels {
                    Image(systemName: "chevron.up.chevron.down")
                        .imageScale(.small)
                        .foregroundStyle(.secondary)
                }
            }
            .font(.caption.weight(.medium))
            .padding(.horizontal, 11)
            .padding(.vertical, 6)
            .glassEffect(.regular, in: .capsule)
            .fixedSize()
            .position(x: min(max(rect.midX, 110), bounds.maxX - 110), y: y)
        }
    }

    // MARK: A drag

    private func areaFrame(_ area: CGRect, in bounds: CGRect) -> some View {
        ZStack(alignment: .topLeading) {
            Rectangle()
                .strokeBorder(.white.opacity(0.9), lineWidth: 1)
                .shadow(color: .black.opacity(0.45), radius: 1.5)
                .frame(width: area.width, height: area.height)
                .offset(x: area.minX, y: area.minY)
            Corners(length: min(14, area.width / 3, area.height / 3))
                .stroke(.white, style: StrokeStyle(lineWidth: 3, lineCap: .round, lineJoin: .round))
                .shadow(color: .black.opacity(0.35), radius: 2)
                .frame(width: area.width, height: area.height)
                .offset(x: area.minX, y: area.minY)

            let below = area.maxY + 34 < bounds.maxY
            badge("\(Int(area.width)) × \(Int(area.height))")
                .fixedSize()
                .frame(width: area.width, alignment: .center)
                .offset(x: area.minX, y: below ? area.maxY + 10 : area.maxY - 34)
        }
    }

    // MARK: Before a drag

    private func guides(at pointer: CGPoint, in bounds: CGRect, labelled: Bool) -> some View {
        ZStack(alignment: .topLeading) {
            Rectangle().fill(.white.opacity(labelled ? 0.45 : 0.22))
                .frame(width: bounds.width, height: 1)
                .offset(y: pointer.y.rounded())
            Rectangle().fill(.white.opacity(labelled ? 0.45 : 0.22))
                .frame(width: 1, height: bounds.height)
                .offset(x: pointer.x.rounded())
            if labelled {
                let right = pointer.x + 110 < bounds.maxX
                let down = pointer.y + 44 < bounds.maxY
                badge("\(Int(pointer.x)), \(Int(pointer.y))")
                    .fixedSize()
                    .offset(x: right ? pointer.x + 14 : pointer.x - 96, y: down ? pointer.y + 14 : pointer.y - 38)
            }
        }
        // They follow the pointer exactly, whatever else is gliding.
        .animation(nil, value: pointer)
    }

    private func badge(_ text: String) -> some View {
        Text(text)
            .font(.caption.weight(.medium).monospacedDigit())
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .glassEffect(.regular, in: .capsule)
    }
}

/// A line along each edge a drag has caught on.
struct SnapLines: View {
    let guides: [SmartSelect.Guide]

    var body: some View {
        ZStack(alignment: .topLeading) {
            ForEach(Array(guides.enumerated()), id: \.offset) { _, guide in
                // A little past the corners, so it reads as a line caught and not a side.
                let length = guide.to - guide.from + 36
                Rectangle()
                    .fill(.tint)
                    .shadow(color: .accentColor.opacity(0.8), radius: 4)
                    .frame(width: guide.vertical ? 1.5 : length, height: guide.vertical ? length : 1.5)
                    .offset(
                        x: guide.vertical ? guide.at - 0.75 : guide.from - 18,
                        y: guide.vertical ? guide.from - 18 : guide.at - 0.75)
            }
        }
    }
}

/// The dimmed screen with one clear hole. The hole animates as its rect changes.
struct Dim: Shape {
    var cutout: CGRect
    var radius: CGFloat

    var animatableData: AnimatablePair<CGRect.AnimatableData, CGFloat> {
        get { AnimatablePair(cutout.animatableData, radius) }
        set {
            cutout.animatableData = newValue.first
            radius = newValue.second
        }
    }

    nonisolated func path(in rect: CGRect) -> Path {
        var path = Path(rect)
        path.addRoundedRect(in: cutout, cornerSize: CGSize(width: radius, height: radius), style: .circular)
        return path
    }
}

/// Short strokes at the four corners of a rect, the handles of a selection.
private struct Corners: Shape {
    var length: CGFloat

    nonisolated func path(in rect: CGRect) -> Path {
        var path = Path()
        let corners: [(CGPoint, CGFloat, CGFloat)] = [
            (CGPoint(x: rect.minX, y: rect.minY), 1, 1), (CGPoint(x: rect.maxX, y: rect.minY), -1, 1),
            (CGPoint(x: rect.maxX, y: rect.maxY), -1, -1), (CGPoint(x: rect.minX, y: rect.maxY), 1, -1),
        ]
        for (corner, dx, dy) in corners {
            path.move(to: CGPoint(x: corner.x + dx * length, y: corner.y))
            path.addLine(to: corner)
            path.addLine(to: CGPoint(x: corner.x, y: corner.y + dy * length))
        }
        return path
    }
}
