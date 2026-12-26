import CoreGraphics
import Foundation
import ImageIO

/// A picture the way it is shown. Phones often store a photo on its side with a note to
/// turn it, and text recognition, notes and hidden boxes all count from the picture as
/// shown: drawing on the stored pixels would cover the wrong place.
public enum Upright {
    /// The picture's size the way it is shown: a photo stored on its side counts upright.
    public static func pixelSize(at url: URL) -> (width: Int, height: Int)? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let width = props[kCGImagePropertyPixelWidth] as? Int,
              let height = props[kCGImagePropertyPixelHeight] as? Int
        else { return nil }
        // Orientations 5 to 8 are the quarter turns.
        let onItsSide = (props[kCGImagePropertyOrientation] as? Int).map { $0 >= 5 } ?? false
        return onItsSide ? (height, width) : (width, height)
    }

    /// How many of the picture's pixels go in an inch, if its file says so: 144 for a Retina
    /// capture. What is made from it has to say the same, or it opens at twice its size and blurred.
    public static func dpi(at url: URL) -> CGFloat? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        return (CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any])?[kCGImagePropertyDPIWidth] as? CGFloat
    }

    /// The whole picture, or with a `limit` a copy no longer than that on either side, read
    /// without loading it at full size.
    public static func image(at url: URL, limit: Int? = nil) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        var longest = limit
        if limit == nil {
            guard let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any] else { return nil }
            guard (properties[kCGImagePropertyOrientation] as? Int ?? 1) != 1 else {
                return CGImageSourceCreateImageAtIndex(source, 0, nil)
            }
            // A "thumbnail" as large as the picture is the whole picture, turned.
            longest = max(properties[kCGImagePropertyPixelWidth] as? Int ?? 0, properties[kCGImagePropertyPixelHeight] as? Int ?? 0)
        }
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: longest ?? 0,
            kCGImageSourceShouldCacheImmediately: true,
        ] as CFDictionary)
    }
}
