import CoreGraphics

/// What something on the screen is, in a word, judged by how it was seen and its size.
public enum Thing: String, CaseIterable, Sendable {
    case text = "Text", icon = "Icon", image = "Image", button = "Button", bar = "Bar", card = "Card", group = "Group"

    public init(_ box: ScreenBox) {
        let size = box.rect.size
        let small = max(size.width, size.height) <= 48
        switch box.kind {
        case .picture: self = small ? .icon : .image
        case .surface: self = size.height > 60 ? .card : size.width <= 480 ? .button : .bar
        case .group: self = .group
        case .content, .label:
            switch box.isWriting {
            case true?: self = .text
            // A long low strip that could not be read is still more likely a line of writing.
            case false?: self = small ? .icon : size.height <= 28 && size.width >= size.height * 3 ? .text : .image
            // Not read yet. Writing is wider than it is high, even a single short word.
            case nil:
                let square = max(size.width, size.height) <= 1.35 * min(size.width, size.height)
                self = small && square && size.height >= 12 ? .icon : .text
            }
        }
    }
}
