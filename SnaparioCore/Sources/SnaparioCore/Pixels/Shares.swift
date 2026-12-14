import CoreGraphics

// Marks, covers and crops are saved in shares of the picture, 0 to 1 from its top left, so they
// fit it at any size.

public extension CGRect {
    /// Shares of a picture that is this large.
    func scaled(to size: CGSize) -> CGRect {
        CGRect(x: minX * size.width, y: minY * size.height, width: width * size.width, height: height * size.height)
    }

    /// The way back from `scaled(to:)`.
    func shares(of size: CGSize) -> CGRect {
        CGRect(x: minX / size.width, y: minY / size.height, width: width / size.width, height: height / size.height)
    }

    /// Vision counts its shares from the bottom left. This goes from its way to ours.
    var upsideDown: CGRect { CGRect(x: minX, y: 1 - maxY, width: width, height: height) }
}

public extension CGPoint {
    func scaled(to size: CGSize) -> CGPoint { CGPoint(x: x * size.width, y: y * size.height) }
    func shares(of size: CGSize) -> CGPoint { CGPoint(x: x / size.width, y: y / size.height) }
}
