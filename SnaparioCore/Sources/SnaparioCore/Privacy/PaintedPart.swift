import CoreGraphics
import Foundation
import ImageIO

/// The part of a picture that was painted where something vanished, kept with the picture.
public struct PaintedPart: Codable, Hashable, Sendable {
    /// In shares of the picture.
    private var x, y, width, height: Double
    private var picture: Data

    public var rect: CGRect { CGRect(x: x, y: y, width: width, height: height) }

    /// What of `image`, at `rect`, lies in `place`, both in pixels of the screen it was made on.
    public init?(_ image: CGImage, at rect: CGRect, in place: CGRect) {
        let here = rect.intersection(place)
        guard !here.isEmpty, let part = image.cropping(to: here.offsetBy(dx: -rect.minX, dy: -rect.minY)) else { return nil }
        // Flat colours are small and exact as a PNG. A photo would be large.
        guard let exact = part.encoded(as: .png), let data = exact.count <= 48_000 ? exact : part.encoded(as: .jpeg, quality: 0.92) else { return nil }
        picture = data
        let share = here.offsetBy(dx: -place.minX, dy: -place.minY).shares(of: place.size)
        (x, y, width, height) = (share.minX, share.minY, share.width, share.height)
    }

    public var image: CGImage? {
        CGImageSourceCreateWithData(picture as CFData, nil).flatMap { CGImageSourceCreateImageAtIndex($0, 0, nil) }
    }
}
