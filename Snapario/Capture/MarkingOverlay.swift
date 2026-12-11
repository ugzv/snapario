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
            Dim(cutout: rect, radius: 0).fill(.black.opacity(0.45), style: FillStyle(eoFill: true))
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
                let corner = hover.cornerRadius ?? 5
                RoundedRectangle(cornerRadius: corner, style: .circular)
                    .fill(red.opacity(0.1))
                    .strokeBorder(red.opacity(0.9), style: StrokeStyle(lineWidth: 1.5, dash: [5, 3]))
                    .overlay { FocusPulse(radius: corner, color: red).id(hover.rect) }
                    .frame(width: hover.rect.width, height: hover.rect.height)
                    .offset(x: hover.rect.minX, y: hover.rect.minY)
                    .modifier(FocusMotion(rect: hover.rect, stepped: marking.stepped))
            }
            if let draft = marking.draft { box(draft) }
            SnapLines(guides: marking.guides)

            ForEach(Array(marking.marks.enumerated()), id: \.offset) { index, mark in
                box(mark.rect, corner: mark.cornerRadius ?? 4)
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

    @ViewBuilder private func box(_ mark: CGRect, corner: CGFloat = 4) -> some View {
        if mark.width > 0, mark.height > 0 {
            RoundedRectangle(cornerRadius: corner, style: .circular)
                .stroke(.white, lineWidth: 5)
                .overlay { RoundedRectangle(cornerRadius: corner, style: .circular).stroke(red, lineWidth: 3) }
                .frame(width: mark.width, height: mark.height)
                .offset(x: mark.minX, y: mark.minY)
        }
    }

    private func note(_ text: String, at place: (right: Bool, centre: CGPoint)) -> some View {
        Text(text)
            .lineLimit(1)
            .noteBubble(red)
            .frame(width: 280, alignment: place.right ? .leading : .trailing)
            .position(x: place.centre.x + (place.right ? 140 : -140), y: place.centre.y)
    }
}
