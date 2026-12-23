import SnaparioCore
import SwiftUI

/// Draws a pick being marked: held still, with its marks and notes.
struct MarkingOverlay: View {
    let marking: SelectionState.Marking

    @Environment(\.accessibilityReduceMotion) private var calm

    private var red: Color { Color(nsColor: Annotator.markerColor) }

    var body: some View {
        let rect = marking.rect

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

            // What a click would leave, faintly, and then what the drag under way would.
            if let hover = marking.hover {
                shape(of: hover, color: Brand.orange, faint: true)
                    .opacity(hover.style == .arrow ? 0.55 : 0.8)
                    .transition(.opacity)
            }
            if let draft = marking.draft { shape(of: draft, color: Brand.orange) }

            ForEach(Array(marking.marks.enumerated()), id: \.offset) { _, mark in shape(of: mark, color: red) }
            // Words and numbers go on top of every line.
            ForEach(Array(marking.marks.enumerated()), id: \.offset) { index, mark in
                if marking.numbers {
                    let center = marking.spot(of: mark).center
                    NumberBadge(number: index + 1, color: red, radius: SelectionState.Marking.numberRadius)
                        .position(x: rect.minX + center.x, y: rect.minY + center.y)
                        .transition(.scale(scale: 0.2).combined(with: .opacity))
                }
                // The note being typed is the field's to show.
                if !mark.note.isEmpty, marking.editing != index {
                    let place = marking.place(of: NoteField.size(for: mark.note), on: mark)
                    Text(mark.note)
                        .fontDesign(.default)
                        .lineLimit(1)
                        .noteBubble(red)
                        .frame(maxWidth: NoteField.widest)
                        .position(x: place.midX, y: place.midY)
                }
            }
        }
        .animation(calm ? nil : .spring(response: 0.28, dampingFraction: 0.62), value: marking.marks.count)
        .animation(calm ? nil : .easeOut(duration: 0.14), value: marking.hover)
    }

    /// Drawn from the mark as it will be saved, so this is what the picture gets.
    @ViewBuilder private func shape(of mark: SelectionState.Mark, color: Color, faint: Bool = false) -> some View {
        if mark.style != .arrow {
            MarkShape(rect: mark.rect, bounds: marking.rect, style: mark.style, color: color,
                      unit: SelectionState.Marking.numberRadius, corner: mark.cornerRadius ?? 4, faint: faint)
        } else if let path = mark.marker(on: marking.rect).arrowPath(in: marking.rect.size, unit: SelectionState.Marking.numberRadius) {
            ArrowShape(path: path, color: color)
                .offset(x: marking.rect.minX, y: marking.rect.minY)
        }
    }
}
