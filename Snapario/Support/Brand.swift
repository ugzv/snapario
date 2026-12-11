import SwiftUI

/// What makes Snapario look like Snapario. The interface itself stays in plain system
/// colours; the brand colour lives in the app icon and in the logo on shared captures only.
enum Brand {
    /// The mark, a card dropping into a box, in one colour. Drawn by `Tools/RenderIcon.swift`.
    static let glyph = Image("Glyph")
}
