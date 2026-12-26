import SnaparioCore
import SwiftUI

/// Draws a pick being marked: held still, with its marks and notes.
struct MarkingOverlay: View {
    let marking: SelectionState.Marking

    @Environment(\.accessibilityReduceMotion) private var calm

    private func color(of mark: SelectionState.Mark) -> Color { Color(nsColor: marking.color(of: mark)) }

    var body: some View {
        let rect = marking.rect

        ZStack(alignment: .topLeading) {
            Dim(cutout: marking.picture == nil ? rect : .zero, radius: 0).fill(.black.opacity(marking.picture == nil ? 0.45 : 0.66), style: FillStyle(eoFill: true))
            if let picture = marking.covered?.picture ?? marking.picture {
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

            ForEach(marking.hidden) { area in
                // What was erased leaves nothing to see, so while hiding it says where it was.
                let box = area.rect.scaled(to: rect.size), ready = marking.covered?.areas.contains(area) == true, shows = ready && marking.hiding && area.erased == true
                RoundedRectangle(cornerRadius: 3)
                    .strokeBorder(.gray.opacity(shows ? 0.6 : 0), style: StrokeStyle(lineWidth: 1, dash: [2, 3]))
                    .animation(shows && !calm ? .easeOut(duration: 0.3).delay(0.7) : nil, value: shows)
                    .frame(width: box.width, height: box.height)
                    .offset(x: rect.minX + box.minX, y: rect.minY + box.minY)
            }
            VanishLayer(hidden: marking.hidden, covered: marking.covered?.areas ?? [], picture: marking.covered?.picture ?? marking.source, hand: marking.hand, thing: marking.went)
                .frame(width: rect.width, height: rect.height)
                .offset(x: rect.minX, y: rect.minY)
            if let thing = marking.hides {
                HideOutline(thing: thing, size: rect.size).offset(x: rect.minX, y: rect.minY)
            }

            // What a click would leave, faintly, and then what the drag under way would.
            if let hover = marking.hover {
                shape(of: hover, faint: true)
                    .opacity(hover.style == .arrow || hover.style == .pencil ? 0.55 : 0.8)
                    .transition(.opacity)
            }
            if let draft = marking.draft { shape(of: draft) }

            ForEach(Array(marking.marks.enumerated()), id: \.offset) { _, mark in shape(of: mark) }
            // Words and numbers go on top of every line.
            ForEach(Array(marking.marks.enumerated()), id: \.offset) { index, mark in
                if marking.numbers {
                    let center = marking.spot(of: mark).center
                    NumberBadge(number: index + 1, color: color(of: mark), radius: marking.radius)
                        .position(x: rect.minX + center.x, y: rect.minY + center.y)
                        .transition(.scale(scale: 0.2).combined(with: .opacity))
                }
                // The note being typed is the field's to show.
                if !mark.note.isEmpty, marking.editing != index {
                    let place = marking.place(of: marking.bubble(mark.note), on: mark)
                    Text(mark.note)
                        .fontDesign(.default)
                        .lineLimit(1)
                        .noteBubble(color(of: mark), size: marking.font)
                        .frame(maxWidth: place.width)
                        .position(x: place.midX, y: place.midY)
                }
            }
        }
        .animation(calm ? nil : .spring(response: 0.28, dampingFraction: 0.62), value: marking.marks.count)
        .animation(calm ? nil : .easeOut(duration: 0.14), value: marking.hover)
    }

    /// Drawn from the mark as it will be saved, so this is what the picture gets.
    @ViewBuilder private func shape(of mark: SelectionState.Mark, faint: Bool = false) -> some View {
        let color = color(of: mark)
        if let path = mark.marker(on: marking.rect).strokePath(in: marking.rect.size) {
            PencilShape(path: path, color: color, unit: marking.radius)
                .offset(x: marking.rect.minX, y: marking.rect.minY)
        } else if mark.style != .arrow {
            MarkShape(rect: mark.rect, bounds: marking.rect, style: mark.style, color: color,
                      unit: marking.radius, corner: mark.cornerRadius ?? 4, faint: faint)
        } else if let path = mark.marker(on: marking.rect).arrowPath(in: marking.rect.size, unit: marking.radius) {
            ArrowShape(path: path, color: color)
                .offset(x: marking.rect.minX, y: marking.rect.minY)
        }
    }
}
