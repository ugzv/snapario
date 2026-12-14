import CoreGraphics

public extension CGRect {
    /// True when this profile picture belongs to the name in `name`: the name is level
    /// with it and starts just to its right, as in a feed or a chat, or ends some way to
    /// its left, as in an account menu with the picture at the far end of the row, or the
    /// name sits right under it, as on a profile page. Both rects are in pixels from the
    /// picture's top left.
    func isAvatar(of name: CGRect) -> Bool {
        let level = name.midY >= minY && name.midY <= maxY
        let after = name.minX >= maxX && name.minX - maxX <= width
        let before = name.maxX <= minX && minX - name.maxX <= width * Self.rowReach
        let under = name.minY >= maxY && name.minY - maxY <= height / 2 && name.minX <= maxX && name.maxX >= minX
        return level && (after || before) || under
    }

    /// How far to the right of a name its picture may sit on the same row, in picture widths.
    static let rowReach: CGFloat = 4
}
