import SwiftUI

/// Snapario's own icons, for picking, marking and the editor. All are drawn on a square of 24 with
/// a line of 2, big round corners and at most one solid part, as in the logo. They are SVGs in
/// `Assets.xcassets/Icons`. Menus keep Apple's symbols, as every other menu on a Mac has.
enum Icon: String, CaseIterable {
    case camera, video, record, stop, window, screen, page, several, mark, vanish, cancel
    case box, arrow, pencil, crop, background, undo, check, trash, back
    case slider, changes, row, column, grid

    func view(size: CGFloat) -> some View {
        Image("Icons/\(rawValue)").resizable().frame(width: size, height: size)
    }
}
