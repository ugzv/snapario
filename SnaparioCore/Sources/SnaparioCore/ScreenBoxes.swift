import CoreGraphics

/// One thing seen on a picture of a screen.
public struct ScreenBox: Hashable, Sendable {
    public enum Kind: Sendable {
        /// A flat part with edges of its own: a window, a panel, a card, a button, a field.
        case surface
        /// A cluster of detail: a line of text, a paragraph, an icon, a photo.
        case content
    }

    public var rect: CGRect
    public var kind: Kind

    public init(_ rect: CGRect, _ kind: Kind) {
        self.rect = rect
        self.kind = kind
    }
}

/// Finds the things on a picture of a screen from its pixels alone, so it works in any app
/// and sees the screen as it was frozen.
public enum ScreenBoxes {
    /// Two neighbouring pixels belong to one flat part unless a channel differs by more.
    private static let edge = 4
    /// A straight edge at least this long divides things; it is not part of a letter or an icon.
    private static let rule = 40
    /// The grid detail is gathered on, and how many cells apart two pieces may be and still be
    /// one: a line of text first, then a block of it.
    private static let cell = 4
    private static let reaches = [(x: 2, y: 1), (x: 4, y: 3)]

    /// The things on a picture of a screen that is `size` points large, in those points,
    /// counted from its top left.
    public static func find(in image: CGImage, size: CGSize) -> [ScreenBox] {
        let width = Int(size.width), height = Int(size.height)
        guard width > 2, height > 2, let space = CGColorSpace(name: CGColorSpace.sRGB) else { return [] }
        var rgba = [UInt8](repeating: 0, count: width * height * 4)
        let drawn = rgba.withUnsafeMutableBytes { bytes in
            guard let context = CGContext(
                data: bytes.baseAddress, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                space: space, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
            else { return false }
            context.interpolationQuality = .high
            context.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
            return true
        }
        return drawn ? find(rgba: rgba, width: width, height: height) : []
    }

    /// `rgba` is four bytes a pixel, rows from the top. Best given one pixel to a point.
    /// The boxes are in its pixels, counted from its top left.
    public static func find(rgba: [UInt8], width: Int, height: Int) -> [ScreenBox] {
        guard width > 2, height > 2, rgba.count >= width * height * 4 else { return [] }
        let count = width * height
        // Whether each pixel differs from the one to its left, and from the one above it.
        var left = [Bool](repeating: false, count: count)
        var above = [Bool](repeating: false, count: count)
        rgba.withUnsafeBufferPointer { bytes in
            func differ(_ a: Int, _ b: Int) -> Bool {
                abs(Int(bytes[a * 4]) - Int(bytes[b * 4])) > edge
                    || abs(Int(bytes[a * 4 + 1]) - Int(bytes[b * 4 + 1])) > edge
                    || abs(Int(bytes[a * 4 + 2]) - Int(bytes[b * 4 + 2])) > edge
            }
            for y in 0..<height {
                for x in 0..<width {
                    let i = y * width + x
                    left[i] = x == 0 || differ(i, i - 1)
                    above[i] = y == 0 || differ(i, i - width)
                }
            }
        }
        let surfaces = surfaces(left: left, above: above, width: width, height: height)
            + outlines(left: left, above: above, width: width, height: height)
        let content = content(left: left, above: above, width: width, height: height)
        // Detail that straddles the edge of a flat part is two things run together.
        let whole = content.filter { piece in !surfaces.contains { straddles(piece.rect, $0.rect) } }
        return distinct(surfaces + whole)
    }

    private static func straddles(_ piece: CGRect, _ surface: CGRect) -> Bool {
        let shared = piece.intersection(surface)
        guard !shared.isNull else { return false }
        let part = shared.width * shared.height / (piece.width * piece.height)
        return part > 0.15 && part < 0.85 && !piece.insetBy(dx: -3, dy: -3).contains(surface)
    }

    // MARK: Surfaces

    /// The flat parts whose outline is mostly their own, which makes them a rectangle and not
    /// the gap between other things.
    private static func surfaces(left: [Bool], above: [Bool], width: Int, height: Int) -> [ScreenBox] {
        let count = width * height
        var parent = [Int32](repeating: 0, count: count)
        func root(_ i: Int) -> Int {
            var i = i
            while parent[i] != i {
                parent[i] = parent[Int(parent[i])]
                i = Int(parent[i])
            }
            return i
        }
        for i in 0..<count {
            let x = i % width
            parent[i] = Int32(i)
            if x > 0, !left[i] { parent[i] = Int32(root(i - 1)) }
            if i >= width, !above[i] {
                let up = root(i - width), here = root(i)
                if up != here { parent[max(up, here)] = Int32(min(up, here)) }
            }
        }

        var bounds: [Int: (minX: Int, minY: Int, maxX: Int, maxY: Int, size: Int)] = [:]
        // Runs of one root are common, so the last one looked up is kept at hand.
        var last = (root: -1, box: (minX: 0, minY: 0, maxX: 0, maxY: 0, size: 0))
        for i in 0..<count {
            let r = root(i), x = i % width, y = i / width
            if r != last.root {
                if last.root >= 0 { bounds[last.root] = last.box }
                last = (r, bounds[r] ?? (x, y, x, y, 0))
            }
            last.box = (min(last.box.minX, x), min(last.box.minY, y), max(last.box.maxX, x), max(last.box.maxY, y), last.box.size + 1)
        }
        bounds[last.root] = last.box

        return bounds.compactMap { r, box in
            let w = box.maxX - box.minX + 1, h = box.maxY - box.minY + 1
            // A small shape that fills little of its own box is a letter, not a button.
            guard w >= 22, h >= 14, box.size >= 120, max(w, h) >= 90 || box.size * 4 >= w * h * 3 else { return nil }
            // The outline one pixel in, so a corner's soft edge does not count against it.
            var own = 0, seen = 0
            for x in stride(from: box.minX, through: box.maxX, by: 2) {
                seen += 2
                if root((box.minY + 1) * width + x) == r { own += 1 }
                if root((box.maxY - 1) * width + x) == r { own += 1 }
            }
            for y in stride(from: box.minY, through: box.maxY, by: 2) {
                seen += 2
                if root(y * width + box.minX + 1) == r { own += 1 }
                if root(y * width + box.maxX - 1) == r { own += 1 }
            }
            guard own * 2 >= seen else { return nil }
            return ScreenBox(CGRect(x: box.minX, y: box.minY, width: w, height: h), .surface)
        }
    }

    // MARK: Outlines

    /// Closed rings of edge, such as a faint capsule button whose soft corners let its fill
    /// run into the page.
    private static func outlines(left: [Bool], above: [Bool], width: Int, height: Int) -> [ScreenBox] {
        var seen = [Bool](repeating: false, count: width * height)
        var found: [ScreenBox] = []
        var pixels: [Int] = []
        // The picture's own border counts as an edge, so the first row and column are skipped.
        func isEdge(_ x: Int, _ y: Int) -> Bool { x > 0 && y > 0 && (left[y * width + x] || above[y * width + x]) }
        for first in 0..<width * height where !seen[first] && isEdge(first % width, first / width) {
            seen[first] = true
            pixels = [first]
            var (minX, minY, maxX, maxY) = (first % width, first / width, first % width, first / width)
            var next = 0
            while next < pixels.count {
                let x = pixels[next] % width, y = pixels[next] / width
                next += 1
                (minX, minY, maxX, maxY) = (min(minX, x), min(minY, y), max(maxX, x), max(maxY, y))
                for ny in max(y - 1, 0)...min(y + 1, height - 1) {
                    for nx in max(x - 1, 0)...min(x + 1, width - 1) where !seen[ny * width + nx] && isEdge(nx, ny) {
                        seen[ny * width + nx] = true
                        pixels.append(ny * width + nx)
                    }
                }
            }
            // An edge lies between two pixels and is marked on the later one.
            let w = maxX - minX, h = maxY - minY
            guard w >= 28, h >= 16, pixels.count >= w + h else { continue }
            // How much of its own box it runs along.
            var top = Set<Int>(), bottom = Set<Int>(), leading = Set<Int>(), trailing = Set<Int>()
            for pixel in pixels {
                let x = pixel % width, y = pixel / width
                if y <= minY + 1 { top.insert(x) }
                if y >= maxY - 1 { bottom.insert(x) }
                if x <= minX + 1 { leading.insert(y) }
                if x >= maxX - 1 { trailing.insert(y) }
            }
            guard (top.count + bottom.count + leading.count + trailing.count) * 20 >= (w + h) * 2 * 11 else { continue }
            found.append(ScreenBox(CGRect(x: minX, y: minY, width: w, height: h), .surface))
        }
        return found
    }

    // MARK: Content

    private static func content(left: [Bool], above: [Bool], width: Int, height: Int) -> [ScreenBox] {
        var detail = [Bool](repeating: false, count: width * height)
        // Long straight edges are left out: they would join everything inside a frame into one.
        func keepShortRuns(of edges: [Bool], lines: Int, length: Int, index: (Int, Int) -> Int) {
            for line in 0..<lines {
                var start = 0
                for position in 0...length {
                    if position < length, edges[index(line, position)] { continue }
                    if position - start < rule {
                        for p in start..<position { detail[index(line, p)] = true }
                    }
                    start = position + 1
                }
            }
        }
        // The picture's own border counts as an edge, so the first row and column are skipped.
        keepShortRuns(of: above, lines: height - 1, length: width) { ($0 + 1) * width + $1 }
        keepShortRuns(of: left, lines: width - 1, length: height) { $1 * width + $0 + 1 }

        let columns = (width + cell - 1) / cell, rows = (height + cell - 1) / cell
        /// The detail in each grid cell: the smallest box round it, and how much there is.
        var cells = [(minX: Int, minY: Int, maxX: Int, maxY: Int, size: Int)?](repeating: nil, count: columns * rows)
        for i in 0..<detail.count where detail[i] {
            let x = i % width, y = i / width
            let c = (y / cell) * columns + x / cell
            let old = cells[c] ?? (x, y, x, y, 0)
            cells[c] = (min(old.minX, x), min(old.minY, y), max(old.maxX, x), max(old.maxY, y), old.size + 1)
        }

        var found: [ScreenBox] = []
        for reach in reaches {
            var visited = [Bool](repeating: false, count: cells.count)
            for first in cells.indices where cells[first] != nil && !visited[first] {
                var box = cells[first]!
                var queue = [first]
                visited[first] = true
                while let at = queue.popLast() {
                    let column = at % columns, row = at / columns
                    for y in max(row - reach.y, 0)...min(row + reach.y, rows - 1) {
                        for x in max(column - reach.x, 0)...min(column + reach.x, columns - 1) {
                            let next = y * columns + x
                            guard !visited[next], let more = cells[next] else { continue }
                            visited[next] = true
                            queue.append(next)
                            box = (
                                min(box.minX, more.minX), min(box.minY, more.minY),
                                max(box.maxX, more.maxX), max(box.maxY, more.maxY), box.size + more.size)
                        }
                    }
                }
                // An edge lies between two pixels and is marked on the later one.
                let w = box.maxX - box.minX, h = box.maxY - box.minY
                // Next to nothing in a large box is the corners of a frame, not a thing.
                guard min(w, h) >= 8, max(w, h) >= 14, box.size * 10 >= w * h else { continue }
                found.append(ScreenBox(CGRect(x: box.minX, y: box.minY, width: w, height: h), .content))
            }
        }
        return found
    }

    // MARK: Tidying

    /// One box for each spot: where two have every side within a few points, the surface
    /// stays, or else the larger.
    private static func distinct(_ boxes: [ScreenBox]) -> [ScreenBox] {
        let ordered = boxes.sorted { a, b in
            if (a.kind == .surface) != (b.kind == .surface) { return a.kind == .surface }
            return a.rect.width * a.rect.height > b.rect.width * b.rect.height
        }
        var kept: [ScreenBox] = []
        var byTop: [Int: [CGRect]] = [:]
        for box in ordered {
            let top = Int(box.rect.minY) / 8
            let twin = (top - 1...top + 1).contains { key in
                byTop[key]?.contains { $0.isClose(to: box.rect, within: 4) } == true
            }
            if twin { continue }
            kept.append(box)
            byTop[top, default: []].append(box.rect)
        }
        return kept
    }
}

extension CGRect {
    /// True when every side of one is near the same side of the other.
    func isClose(to other: CGRect, within distance: CGFloat) -> Bool {
        abs(minX - other.minX) <= distance && abs(minY - other.minY) <= distance
            && abs(maxX - other.maxX) <= distance && abs(maxY - other.maxY) <= distance
    }
}
