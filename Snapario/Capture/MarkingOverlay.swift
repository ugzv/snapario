import SnaparioCore
import SwiftUI

/// Draws a pick being marked: held still, with its boxes, numbers and notes.
struct MarkingOverlay: View {
    let marking: SelectionState.Marking

    @Environment(\.accessibilityReduceMotion) private var calm

    private var red: Color { Color(nsColor: Annotator.markerColor) }

    var body: some View {
        let rect = marking.rect
        let radius = SelectionState.Marking.numberRadius

        ZStack(alignment: .topLeading) {
            Dim(cutout: marking.picture == nil ? rect : .zero, radius: 0).fill(.black.opacity(marking.picture == nil ? 0.45 : 0.66), style: FillStyle(eoFill: true))
            if let picture = marking.picture {
                Image(decorative: picture, scale: 1)
                    .resizable()
                    .interpolation(.high)
                    .frame(width: rect.width, height: rect.height)
                    .offset(x: rect.minX, y: rect.minY)
            }
            Rectangle()
                .strokeBorder(.white.opacity(0.9), lineWidth: 1)
                .frame(width: rect.width, height: rect.height)
                .offset(x: rect.minX, y: rect.minY)

            // What a click would put a box round.
            if let hover = marking.hover {
                MarkShape(rect: hover.rect, bounds: rect, style: marking.style, color: Brand.orange,
                          unit: radius, corner: hover.cornerRadius ?? 4, pulse: true)
                    .modifier(FocusMotion(rect: hover.rect, stepped: marking.stepped))
            }
            if let draft = marking.draft {
                MarkShape(rect: draft, bounds: rect, style: marking.style, color: Brand.orange, unit: radius)
            }
            SnapLines(guides: marking.guides)

            ForEach(Array(marking.marks.enumerated()), id: \.offset) { index, mark in
                MarkShape(rect: mark.rect, bounds: rect, style: mark.style, color: red, unit: radius,
                          corner: mark.cornerRadius ?? 4)
                // The number sits where the finished picture will have it.
                let centre = marking.numberCentre(of: mark.rect)
                Text("\(index + 1)")
                    .font(.system(size: 12, weight: .bold))
                    .foregroundStyle(.white)
                    .frame(width: radius * 2, height: radius * 2)
                    .background(red, in: .circle)
                    .overlay { Circle().strokeBorder(.white, lineWidth: 2) }
                    .shadow(color: .black.opacity(0.35), radius: 2, y: 1)
                    .position(centre)
                    .transition(.scale(scale: 0.2).combined(with: .opacity))
                // The note being typed is the field's to show.
                if !mark.note.isEmpty, marking.editing != index {
                    note(mark.note, at: marking.notePlace(of: mark.rect, height: NoteField.size.height))
                }
            }
        }
        .animation(calm ? nil : .spring(response: 0.28, dampingFraction: 0.62), value: marking.marks.count)
    }

    private func note(_ text: String, at place: (right: Bool, centre: CGPoint)) -> some View {
        Text(text)
            .lineLimit(1)
            .noteBubble(red)
            .frame(width: 280, alignment: place.right ? .leading : .trailing)
            .position(x: place.centre.x + (place.right ? 140 : -140), y: place.centre.y)
    }
}

extension Marker.Style {
    var title: String {
        switch self {
        case .outline: "Outline"
        case .arrow: "Arrow"
        case .highlight: "Highlight"
        }
    }

    var icon: String {
        switch self {
        case .outline: "rectangle.dashed"
        case .arrow: "arrow.up.right"
        case .highlight: "highlighter"
        }
    }
}

/// A common preview for annotation during a freeze and in the notes editor.
struct MarkShape: View {
    var rect: CGRect
    var bounds: CGRect
    var style: Marker.Style
    var color: Color
    var unit: CGFloat
    var corner: CGFloat = 4
    var pulse = false

    var body: some View {
        if !rect.isEmpty {
            let shape = RoundedRectangle(cornerRadius: corner, style: .circular)
            // A highlight tints what is under it and keeps only a fine edge, as in the picture
            // that is sent; an outline is a bold line with a white edge.
            let highlighter = style == .highlight
            shape.fill(color.opacity(highlighter ? 0.34 : 0))
                .blendMode(highlighter ? .multiply : .normal)
                .overlay { if !highlighter { shape.stroke(.white, lineWidth: 5) } }
                .overlay { shape.stroke(color.opacity(highlighter ? 0.85 : 1), lineWidth: highlighter ? 1.5 : 3) }
                .overlay {
                    if pulse { FocusPulse(radius: corner, color: color).id(rect) }
                }
                .frame(width: rect.width, height: rect.height)
                .offset(x: rect.minX, y: rect.minY)
                .allowsHitTesting(false)
            if style == .arrow, let path = Marker.arrow(to: rect, in: bounds, unit: unit) {
                Path(path).fill(color).overlay { Path(path).stroke(.white, lineWidth: 1.5) }
                    .allowsHitTesting(false)
            }
        }
    }
}
