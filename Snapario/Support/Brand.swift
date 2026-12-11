import SwiftUI

/// What makes Snapario look like Snapario.
enum Brand {
    /// The same persimmon as the app icon and the dot in the logo.
    static let orange = Color(.sRGB, red: 1, green: 0.33, blue: 0.14)

    /// The mark, a capture leaning as it flies, in one colour. Drawn by `Tools/RenderIcon.swift`.
    static let glyph = Image("Glyph")
}
