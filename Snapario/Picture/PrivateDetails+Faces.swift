import CoreGraphics
import SnaparioCore
import Vision

/// The profile pictures in a screenshot: whose name each goes with, and where one shows again.
nonisolated extension PrivateDetails {
    /// Avatars come in two rough sizes on screen, small in lists and large on profile pages.
    /// Each size gets squares to match, since a face is only noticed when it is not too
    /// small a part of what is looked at.
    private static let photoSearchSquares: [CGFloat] = [360, 900]

    /// The names written beside the profile photos in a picture: for each photo, what its
    /// person goes by.
    static func namesBesidePhotos(_ lines: [VNRecognizedText], in pixels: Pixels) -> [[String]] {
        guard let image = pixels.image else { return [] }
        let width = CGFloat(image.width), height = CGFloat(image.height)
        var photos: [CGRect] = []
        for side in photoSearchSquares {
            // Overlapping by a third, so no photo is cut in two by every square.
            for top in stride(from: 0, to: height, by: side * 2 / 3) {
                for left in stride(from: 0, to: width, by: side * 2 / 3) {
                    for photo in pictures(withFacesIn: CGRect(x: left, y: top, width: side, height: side), of: image)
                    where !photos.contains(where: photo.intersects) {
                        photos.append(photo)
                    }
                }
            }
        }
        // Each line with its box in the picture's pixels, from the top left.
        let placed = lines.compactMap { line -> (text: String, box: CGRect)? in
            guard let box = try? line.boundingBox(for: line.string.startIndex..<line.string.endIndex)?.boundingBox else { return nil }
            return (line.string, CGRect(x: box.minX * width, y: (1 - box.maxY) * height, width: box.width * width, height: box.height * height))
        }
        return photos.map { photo -> [String] in
            let belonging = placed.filter { photo.isAvatar(of: $0.box) }
            // To the right of the photo, the top line is the name and the next may hold a
            // handle. Failing that, the line under the photo.
            let beside = belonging.filter { $0.box.minX >= photo.maxX }.sorted { $0.box.minY < $1.box.minY }.prefix(2)
            let under = belonging.filter { $0.box.minY >= photo.maxY }.prefix(1)
            return (beside.isEmpty ? under : beside).flatMap { PrivateText.leadingNames(in: $0.text) }
        }
    }

    /// The profile pictures that belong to these names. A face is looked for only when
    /// there is a name to go with, and counts only when it is a small picture of its own
    /// right beside or above one: a face elsewhere may be what the capture is about.
    ///
    /// The user's own picture (`person` nil) often shows a second time with no name beside
    /// it, as in a page's top corner. Once it is known from beside the name, the same
    /// picture is hidden wherever else it shows.
    static func avatars(beside names: [HiddenArea], in pixels: Pixels, person: Bool? = nil) -> [HiddenArea] {
        guard !names.isEmpty, let image = pixels.image else { return [] }
        let width = CGFloat(image.width), height = CGFloat(image.height)
        var found: [CGRect] = []
        for name in names {
            let box = CGRect(x: name.x * width, y: name.y * height, width: name.width * width, height: name.height * height)
            // Where its picture would be: to its left and above it, or further along its row.
            let line = box.height
            let places = [
                CGRect(x: box.minX - line * 5, y: box.minY - line * 5, width: line * 5 + box.width, height: line * 7),
                CGRect(x: box.maxX, y: box.minY - line * 2, width: line * 10, height: line * 5),
            ]
            for picture in places.flatMap({ pictures(withFacesIn: $0, of: image) })
            where picture.isAvatar(of: box) && !found.contains(where: picture.intersects) {
                found.append(picture)
            }
        }
        if person == nil, let size = found.map(\.width).max() {
            let known = found
            // Overlapping squares over the whole picture, each small enough for a face that
            // size to be noticed, and overlapping enough that none is cut in two by every one.
            for top in stride(from: 0, to: height, by: size * 4) {
                for left in stride(from: 0, to: width, by: size * 4) {
                    for picture in pictures(withFacesIn: CGRect(x: left, y: top, width: size * 6, height: size * 6), of: image)
                    where !found.contains(where: picture.intersects) && known.contains(where: { samePhoto($0, picture, in: image) }) {
                        found.append(picture)
                    }
                }
            }
        }
        return found.map {
            HiddenArea(x: $0.minX / width, y: $0.minY / height, width: $0.width / width, height: $0.height / height, person: person, face: true)
        }
    }

    /// Two pictures that match this well are one photo shown at two sizes. Measured on
    /// three captures: copies of a photo scored 0.998 and up, different people 0.29 and
    /// down, and two different photos of the same person 0.47.
    private static let samePhotoMatch = 0.9

    /// A ring or border round one copy makes its box a little larger, so each picture is
    /// also tried with this much trimmed off every side.
    private static let trims: [CGFloat] = [0, 0.06, 0.12]

    private static let signatureSide = 16

    /// True when two small pictures in the image are the same photo.
    private static func samePhoto(_ first: CGRect, _ second: CGRect, in image: CGImage) -> Bool {
        let firsts = trims.compactMap { signature(of: first, trimmedBy: $0, in: image) }
        let seconds = trims.compactMap { signature(of: second, trimmedBy: $0, in: image) }
        return firsts.contains { one in seconds.contains { zip(one, $0).reduce(0) { $0 + $1.0 * $1.1 } > samePhotoMatch } }
    }

    /// A picture's colours as a list of numbers: shrunk to a few pixels a side, only the
    /// round middle kept, the average taken off and the length made one. Two such lists
    /// multiplied together give 1 for the same picture and near 0 for unrelated ones.
    private static func signature(of picture: CGRect, trimmedBy trim: CGFloat, in image: CGImage) -> [Double]? {
        let side = signatureSide
        guard let crop = image.cropping(to: picture.insetBy(dx: picture.width * trim, dy: picture.height * trim)) else { return nil }
        guard let pixels = crop.rgbaBytes(width: side, height: side, quality: .high) else { return nil }
        var values: [Double] = []
        let middle = Double(side) / 2
        for row in 0..<side {
            for column in 0..<side {
                let (dx, dy) = (Double(column) + 0.5 - middle, Double(row) + 0.5 - middle)
                // The corners of a round photo's box show the page, not the photo.
                guard dx * dx + dy * dy <= middle * middle * 0.85 else { continue }
                for channel in 0..<3 { values.append(Double(pixels[(row * side + column) * 4 + channel])) }
            }
        }
        let average = values.reduce(0, +) / Double(values.count)
        values = values.map { $0 - average }
        let length = values.reduce(0) { $0 + $1 * $1 }.squareRoot()
        return length > 0 ? values.map { $0 / length } : nil
    }

    /// The small pictures with a face in them inside one part of the image, in the image's
    /// pixels from its top left. A profile picture is a speck in a whole screen, too small
    /// for face detection to notice, so it is shown one part at a time.
    private static func pictures(withFacesIn part: CGRect, of image: CGImage) -> [CGRect] {
        let part = part.intersection(CGRect(x: 0, y: 0, width: image.width, height: image.height)).integral
        guard !part.isEmpty, let close = image.cropping(to: part) else { return [] }
        let request = VNDetectFaceRectanglesRequest()
        try? VNImageRequestHandler(cgImage: close).perform([request])
        return (request.results ?? []).compactMap { face in
            // Vision measures from the bottom left, in shares of what it was shown.
            let box = face.boundingBox
            return PictureMeasure.pictureBounds(around: CGRect(
                x: part.minX + box.minX * part.width, y: part.minY + (1 - box.maxY) * part.height,
                width: box.width * part.width, height: box.height * part.height), in: image)
        }
    }
}
