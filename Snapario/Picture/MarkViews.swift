import SnaparioCore
import SwiftUI

// What marks look like on screen, both while capturing and in the editor. `Annotator` draws the
// same on the picture that is sent.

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

/// The box of a mark, with its arrow when it has one.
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
                ArrowShape(path: path, color: color)
            }
        }
    }
}

struct ArrowShape: View {
    let path: CGPath
    let color: Color

    var body: some View {
        Path(path).fill(color).overlay { Path(path).stroke(.white, lineWidth: 1.5) }
            .allowsHitTesting(false)
    }
}

/// A mark's number, `radius` from its middle to its edge.
struct NumberBadge: View {
    let number: Int
    let color: Color
    let radius: CGFloat

    var body: some View {
        Text("\(number)")
            .font(.system(size: radius * 1.1, weight: .bold))
            .foregroundStyle(.white)
            .frame(width: radius * 2, height: radius * 2)
            .background(color, in: .circle)
            .overlay { Circle().strokeBorder(.white, lineWidth: radius * 0.16) }
            .shadow(color: .black.opacity(0.4), radius: 3, y: 1)
    }
}

extension View {
    /// The red label a note is shown in, on the picture, while marking and in the editor.
    func noteBubble(_ color: Color) -> some View {
        font(.callout.weight(.semibold))
            .foregroundStyle(.white)
            .tint(.white)
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(color, in: .rect(cornerRadius: 10))
            .overlay { RoundedRectangle(cornerRadius: 10).strokeBorder(.white, lineWidth: 1.5) }
            .shadow(color: .black.opacity(0.3), radius: 4, y: 1)
    }
}
