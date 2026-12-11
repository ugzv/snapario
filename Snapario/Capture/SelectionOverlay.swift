import AppKit
import Observation
import SwiftUI

/// Draws the selection: the dimmed screen with a clear cut-out, the frame around the choice,
/// and small glass labels. It takes no input; the AppKit view beneath it does.
struct SelectionOverlay: View {
    let state: SelectionState

    private static let windowRadius: CGFloat = 12

    var body: some View {
        GeometryReader { proxy in
            let bounds = CGRect(origin: .zero, size: proxy.size)
            if let marking = state.marking {
                marked(marking)
            } else {
            let windowRect = state.windowMode ? state.window?.rect.intersection(bounds) : nil
            let cutout = windowRect ?? state.area

            ZStack(alignment: .topLeading) {
                Dim(cutout: cutout ?? collapsed(at: state.pointer, in: bounds), radius: windowRect == nil ? 0 : Self.windowRadius)
                    .fill(.black.opacity(state.windowMode ? 0.38 : 0.3), style: FillStyle(eoFill: true))

                if let window = state.window, let windowRect {
                    windowHighlight(window, in: windowRect)
                } else if let area = state.area, area.width > 0, area.height > 0 {
                    areaFrame(area, in: bounds)
                } else if !state.windowMode, !state.overBar, let pointer = state.pointer {
                    guides(at: pointer, in: bounds)
                }
            }
            // The highlight glides from one window to the next instead of jumping.
            .animation(.snappy(duration: 0.2), value: state.window)
            .animation(.easeOut(duration: 0.15), value: state.windowMode)
            .animation(.easeOut(duration: 0.15), value: state.area == nil)
            }
        }
        .ignoresSafeArea()
        .fontDesign(.rounded)
    }

    // MARK: Marking

    /// The pick held still, with what has been marked on it.
    private func marked(_ marking: SelectionState.Marking) -> some View {
        let red = Color(nsColor: Annotator.markerColor)
        let radius: CGFloat = 11
        return ZStack(alignment: .topLeading) {
            Dim(cutout: marking.rect, radius: 0).fill(.black.opacity(0.45), style: FillStyle(eoFill: true))
            if let picture = marking.picture {
                Image(decorative: picture, scale: 1)
                    .resizable()
                    .interpolation(.high)
                    .frame(width: marking.rect.width, height: marking.rect.height)
                    .offset(x: marking.rect.minX, y: marking.rect.minY)
            }
            Rectangle()
                .strokeBorder(.white.opacity(0.9), lineWidth: 1)
                .frame(width: marking.rect.width, height: marking.rect.height)
                .offset(x: marking.rect.minX, y: marking.rect.minY)
            ForEach(Array((marking.marks + [marking.draft].compactMap { $0 }).enumerated()), id: \.offset) { index, mark in
                if mark.width > 0, mark.height > 0 {
                    RoundedRectangle(cornerRadius: 4)
                        .stroke(.white, lineWidth: 5)
                        .overlay { RoundedRectangle(cornerRadius: 4).stroke(red, lineWidth: 3) }
                        .frame(width: mark.width, height: mark.height)
                        .offset(x: mark.minX, y: mark.minY)
                }
                // The number sits where the finished picture will have it.
                let off = mark.width > 0 ? radius * NoteLayout.numberOffset : 0
                Text("\(index + 1)")
                    .font(.system(size: 12, weight: .bold))
                    .foregroundStyle(.white)
                    .frame(width: radius * 2, height: radius * 2)
                    .background(red, in: .circle)
                    .overlay { Circle().strokeBorder(.white, lineWidth: 2) }
                    .shadow(color: .black.opacity(0.35), radius: 2, y: 1)
                    .position(
                        x: max(mark.minX - off, marking.rect.minX + radius),
                        y: max(mark.minY - off, marking.rect.minY + radius))
            }
        }
    }

    /// With nothing chosen the cut-out shrinks to a point, so it can grow from the pointer.
    private func collapsed(at pointer: CGPoint?, in bounds: CGRect) -> CGRect {
        CGRect(origin: pointer ?? CGPoint(x: bounds.midX, y: bounds.midY), size: .zero)
    }

    // MARK: Area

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

    // MARK: Window

    private func windowHighlight(_ window: SelectionState.Target, in rect: CGRect) -> some View {
        ZStack(alignment: .topLeading) {
            RoundedRectangle(cornerRadius: Self.windowRadius)
                .fill(.tint.opacity(0.12))
                .strokeBorder(.tint, lineWidth: 2.5)
                .shadow(color: .black.opacity(0.4), radius: 14, y: 6)
                .frame(width: rect.width, height: rect.height)
                .offset(x: rect.minX, y: rect.minY)
            HStack(spacing: 8) {
                if let icon = NSRunningApplication(processIdentifier: window.pid)?.icon {
                    Image(nsImage: icon).resizable().frame(width: 22, height: 22)
                }
                Text(window.name ?? "Window")
                    .font(.headline)
            }
            .padding(.horizontal, 14)
            .padding(.vertical, 9)
            .glassEffect(.regular, in: .capsule)
            .fixedSize()
            .frame(width: rect.width, height: rect.height, alignment: .center)
            .offset(x: rect.minX, y: rect.minY)
        }
    }

    // MARK: Before a drag

    /// Hairlines through the pointer, to line the first corner up with an edge, and where it is.
    private func guides(at pointer: CGPoint, in bounds: CGRect) -> some View {
        ZStack(alignment: .topLeading) {
            Rectangle().fill(.white.opacity(0.45))
                .frame(width: bounds.width, height: 1)
                .offset(y: pointer.y.rounded())
            Rectangle().fill(.white.opacity(0.45))
                .frame(width: 1, height: bounds.height)
                .offset(x: pointer.x.rounded())
            let right = pointer.x + 110 < bounds.maxX
            let down = pointer.y + 44 < bounds.maxY
            badge("\(Int(pointer.x)), \(Int(pointer.y))")
                .fixedSize()
                .offset(x: right ? pointer.x + 14 : pointer.x - 96, y: down ? pointer.y + 14 : pointer.y - 38)
        }
    }

    private func badge(_ text: String) -> some View {
        Text(text)
            .font(.caption.weight(.medium).monospacedDigit())
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .glassEffect(.regular, in: .capsule)
    }
}

/// The dimmed screen with one clear hole. The hole animates as its rect changes.
private struct Dim: Shape {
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
        path.addRoundedRect(in: cutout, cornerSize: CGSize(width: radius, height: radius))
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
