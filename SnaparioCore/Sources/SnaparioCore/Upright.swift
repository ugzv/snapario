import CoreGraphics
import Foundation
import ImageIO

/// A picture the way it is shown. Phones often store a photo on its side with a note to
/// turn it, and text recognition, notes and hidden boxes all count from the picture as
/// shown: drawing on the stored pixels would cover the wrong place.
public enum Upright {
    public static func image(at url: URL) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any]
        else { return nil }
        guard (properties[kCGImagePropertyOrientation] as? Int ?? 1) != 1 else {
            return CGImageSourceCreateImageAtIndex(source, 0, nil)
        }
        // A "thumbnail" as large as the picture is the whole picture, turned.
        let longest = max(properties[kCGImagePropertyPixelWidth] as? Int ?? 0, properties[kCGImagePropertyPixelHeight] as? Int ?? 0)
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: longest,
        ] as CFDictionary)
    }
}
