import SnaparioCore
import SwiftUI

nonisolated struct ShapeKey: LayoutValueKey {
    static let defaultValue = CellShape(aspect: 1)
}

/// Lays pictures out in a set number of rows that fill the width edge to edge, like a photo
/// grid. `Framing.row` sizes the cells of each row.
struct JustifiedLayout: Layout {
    var rows: Int
    /// Rows never grow past this, so one or two narrow pictures do not balloon.
    var maxHeight: CGFloat
    var spacing: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? 0
        return CGSize(width: width, height: frames(in: width, subviews).map(\.maxY).max() ?? 0)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        for (subview, frame) in zip(subviews, frames(in: bounds.width, subviews)) {
            subview.place(
                at: CGPoint(x: bounds.minX + frame.minX, y: bounds.minY + frame.minY),
                proposal: ProposedViewSize(frame.size))
        }
    }

    private func frames(in width: CGFloat, _ subviews: Subviews) -> [CGRect] {
        guard width > 0 else { return [] }
        var frames: [CGRect] = []
        var y: CGFloat = 0
        let shapes = subviews.map { $0[ShapeKey.self] }
        var first = 0
        for count in Framing.rowCounts(shapes, rows: rows) {
            let row = Framing.row(Array(shapes[first..<first + count]), width: width, maxHeight: maxHeight, spacing: spacing)
            frames += row.map { $0.offsetBy(dx: 0, dy: y) }
            y += (row.first?.height ?? 0) + spacing
            first += count
        }
        return frames
    }
}
