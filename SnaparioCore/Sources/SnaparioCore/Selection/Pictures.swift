import CoreGraphics

/// Finds photos and other pictures. Neighbouring pixels in them differ a little, across and
/// down: more than the one step at a time of an interface's gradient, and far less than the
/// edges of writing.
enum Pictures {
    /// White lettering over a darkened photo footer. Require two aligned lines
    /// with a clear gutter to avoid turning bright patches into targets.
    static func caption(in photo: CGRect, rgba: [UInt8], width: Int, scale: Int) -> [ScreenBox] {
        guard photo.width >= 180, photo.height >= 160 else { return [] }
        let x = Int(photo.minX) + 6..<Int(photo.maxX) - 6
        let end = Int(photo.maxY)
        var lines: [CGRect] = []
        var line = CGRect.null
        for y in (end - min(Int(photo.height * 0.45), 150))..<end {
            var start: Int?, last = 0, count = 0
            for column in x {
                let at = (y * width + column) * scale * 4
                guard min(rgba[at], rgba[at + 1], rgba[at + 2]) >= 239 else { continue }
                if start == nil { start = column }
                last = column
                count += 1
            }
            if let start, count >= 5, count < x.count / 2 {
                line = line.union(CGRect(x: start, y: y, width: last - start + 1, height: 1))
            } else if !line.isNull {
                if line.height >= 10 { lines.append(line) }
                line = .null
            }
        }
        guard lines.count >= 2 else { return [] }
        let first = lines[lines.count - 2], second = lines[lines.count - 1]
        let words = first.union(second)
        let margin = words.minX - photo.minX
        guard (8...44).contains(margin), abs(first.minX - second.minX) <= 6,
              first.width > 48, second.width > 32, words.width < photo.width * 0.93,
              second.minY - first.maxY <= 16, abs(first.height - second.height) <= 8,
              photo.maxY - second.maxY <= 40, words.height <= 82 else { return [] }
        let top = words.minY - margin / 2
        let footer = CGRect(x: photo.minX, y: top, width: photo.width, height: photo.maxY - top)
        return [ScreenBox(words, .label), ScreenBox(footer, .surface)]
    }

    /// The picture is judged in squares of this many points.
    private static let block = 8
    /// The differences between neighbours that a picture's grain and shading make.
    private static let soft = 3...24
    /// The share of a square's pixels that differ softly, each way, when it is of a picture.
    private static let share = 0.15

    /// `rgba` is four bytes a pixel, rows from the top, `scale` pixels to a point. The
    /// pictures are in points.
    static func find(rgba: [UInt8], width: Int, height: Int, scale: Int) -> (pictures: [CGRect], grain: [CGRect]) {
        let side = block * scale
        let columns = width / side, rows = height / side
        guard columns > 0, rows > 0 else { return ([], []) }
        return rgba.withUnsafeBufferPointer { bytes in
            func difference(_ a: Int, _ b: Int) -> Int {
                max(abs(Int(bytes[a * 4]) - Int(bytes[b * 4])),
                    abs(Int(bytes[a * 4 + 1]) - Int(bytes[b * 4 + 1])),
                    abs(Int(bytes[a * 4 + 2]) - Int(bytes[b * 4 + 2])))
            }
            var textured = [Bool](repeating: false, count: columns * rows)
            let enough = Int(Double(side * side) * share)
            for row in 0..<rows {
                for column in 0..<columns {
                    var across = 0, down = 0
                    for y in max(row * side, 1)..<(row + 1) * side {
                        for x in max(column * side, 1)..<(column + 1) * side {
                            let at = y * width + x
                            if soft ~= difference(at, at - 1) { across += 1 }
                            if soft ~= difference(at, at - width) { down += 1 }
                        }
                    }
                    textured[row * columns + column] = across > enough && down > enough
                }
            }
            // A paper texture changes pixel by pixel but stays nearly the same colour
            // a block away. Keep the text and controls drawn over such backgrounds.
            func isPaper(_ rect: CGRect) -> Bool {
                var similar = 0, total = 0
                for y in stride(from: Int(rect.minY), to: Int(rect.maxY) - side, by: side) {
                    for x in stride(from: Int(rect.minX), to: Int(rect.maxX) - side, by: side) {
                        let at = y * width + x
                        total += 1
                        if difference(at, at + side) < 12 && difference(at, at + side * width) < 12 { similar += 1 }
                    }
                }
                return total >= 100 && similar * 5 >= total * 4
            }
            var grain: [CGRect] = []
            let points = CGAffineTransform(scaleX: 1 / CGFloat(scale), y: 1 / CGFloat(scale))
            let pictures = regions(textured, columns: columns, rows: rows).flatMap { cells -> [CGRect] in
                let rough = CGRect(x: cells.minX * side, y: cells.minY * side, width: cells.width * side, height: cells.height * side)
                if isPaper(rough) {
                    grain.append(rough.applying(points))
                    return []
                }
                let exact = sharpened(rough, reach: side * 3 / 2, width: width, height: height) { difference($0, $1) > 4 }
                let whole = fitted(exact, near: 2 * scale, width: width, height: height) { difference($0, $1) > 4 }
                // A gap of two points or more with nothing in it parts two pictures.
                return parted(whole, gap: 2 * scale, width: width, height: height) { difference($0, $1) <= 2 }
            }
            .filter { $0.width >= CGFloat(32 * scale) && $0.height >= CGFloat(32 * scale) }
            .map { $0.applying(points).integral }
            return (pictures, grain)
        }
    }

    /// Textured squares near one another, as boxes in squares, when they fill enough of one
    /// to be a picture and not scattered detail.
    private static func regions(_ textured: [Bool], columns: Int, rows: Int) -> [(minX: Int, minY: Int, width: Int, height: Int)] {
        var seen = [Bool](repeating: false, count: textured.count)
        var found: [(minX: Int, minY: Int, width: Int, height: Int)] = []
        for first in textured.indices where textured[first] && !seen[first] {
            seen[first] = true
            var queue = [first]
            var (minX, minY, maxX, maxY) = (columns, rows, 0, 0)
            var next = 0
            while next < queue.count {
                let column = queue[next] % columns, row = queue[next] / columns
                next += 1
                (minX, minY, maxX, maxY) = (min(minX, column), min(minY, row), max(maxX, column), max(maxY, row))
                // A smooth patch one square wide does not part a picture.
                for y in max(row - 2, 0)...min(row + 2, rows - 1) {
                    for x in max(column - 2, 0)...min(column + 2, columns - 1) where textured[y * columns + x] && !seen[y * columns + x] {
                        seen[y * columns + x] = true
                        queue.append(y * columns + x)
                    }
                }
            }
            let width = maxX - minX + 1, height = maxY - minY + 1
            if min(width, height) >= 5, queue.count * 100 >= width * height * 35 {
                found.append((minX, minY, width, height))
            }
        }
        return found
    }

    /// A box of pixels split along every line of the page's own colour that crosses it, as the
    /// gaps in a row or a grid of pictures do. A plain stretch of one picture, such as a black
    /// backdrop, is not the page's colour and parts nothing.
    private static func parted(
        _ box: CGRect, gap: Int, width: Int, height: Int, same: (Int, Int) -> Bool
    ) -> [CGRect] {
        let xs = Int(box.minX)..<Int(box.maxX), ys = Int(box.minY)..<Int(box.maxY)
        guard xs.count > 2, ys.count > 2 else { return [box] }
        // The page, as seen just outside each side.
        let page = [
            (xs.lowerBound - 3, ys.lowerBound + ys.count / 2), (xs.upperBound + 2, ys.lowerBound + ys.count / 2),
            (xs.lowerBound + xs.count / 2, ys.lowerBound - 3), (xs.lowerBound + xs.count / 2, ys.upperBound + 2),
        ].filter { x, y in x >= 0 && x < width && y >= 0 && y < height }.map { x, y in y * width + x }
        /// The stretches of `along` between runs of plain lines.
        func pieces(_ along: Range<Int>, across: Range<Int>, at: (Int, Int) -> Int) -> [Range<Int>] {
            var pieces: [Range<Int>] = []
            var start = along.lowerBound
            var plain = 0
            for line in along {
                let first = at(line, across.lowerBound)
                if page.contains(where: { same(first, $0) }), across.allSatisfy({ same(first, at(line, $0)) }) {
                    plain += 1
                    continue
                }
                if plain >= gap {
                    if line - plain > start { pieces.append(start..<line - plain) }
                    start = line
                }
                plain = 0
            }
            let end = plain >= gap ? along.upperBound - plain : along.upperBound
            if end > start { pieces.append(start..<end) }
            return pieces
        }
        let across = pieces(xs, across: ys) { x, y in y * width + x }
        let down = pieces(ys, across: xs) { y, x in y * width + x }
        let parts = across.flatMap { x in
            down.map { y in CGRect(x: x.lowerBound, y: y.lowerBound, width: x.count, height: y.count) }
        }
        // Each part may be crossed by gaps that did not reach across the whole.
        return parts == [box] ? parts : parts.flatMap { parted($0, gap: gap, width: width, height: height, same: same) }
    }

    /// Each side of a box moved to the line near it where the most changes, which is where the
    /// picture really ends. In pixels.
    private static func sharpened(
        _ box: CGRect, reach: Int, width: Int, height: Int, changes: (Int, Int) -> Bool
    ) -> CGRect {
        let (left, top, right, bottom) = (Int(box.minX), Int(box.minY), Int(box.maxX), Int(box.maxY))
        /// The best line within reach of `rough`, along the middle of the other side.
        func best(_ rough: Int, limit: Int, span: Range<Int>, pair: (Int, Int) -> (Int, Int)) -> Int {
            let middle = span.lowerBound + span.count / 8..<span.upperBound - span.count / 8
            var found = (line: min(max(rough, 0), limit), count: middle.count * 2 / 5)
            for line in max(rough - reach, 1)..<max(min(rough + reach, limit), max(rough - reach, 1)) {
                let count = middle.count { position in
                    let (a, b) = pair(line, position)
                    return changes(a, b)
                }
                if count > found.count { found = (line, count) }
            }
            return found.line
        }
        let across = { (x: Int, y: Int) in (y * width + x, y * width + x - 1) }
        let down = { (y: Int, x: Int) in (y * width + x, (y - 1) * width + x) }
        let x0 = best(left, limit: width, span: top..<min(bottom, height), pair: across)
        let x1 = best(right, limit: width, span: top..<min(bottom, height), pair: across)
        let y0 = best(top, limit: height, span: left..<min(right, width), pair: down)
        let y1 = best(bottom, limit: height, span: left..<min(right, width), pair: down)
        return CGRect(x: x0, y: y0, width: x1 - x0, height: y1 - y0)
    }

    /// Grain is only where a photo has detail, so a side found by it can lie in the middle of a
    /// photo with a smooth half. Such a side has more of the photo right outside it, and is
    /// moved out to the photo's own edge: a straight one with nothing beyond it. In pixels.
    private static func fitted(
        _ box: CGRect, near: Int, width: Int, height: Int, changes: (Int, Int) -> Bool
    ) -> CGRect {
        var (x0, y0, x1, y1) = (max(Int(box.minX), 0), max(Int(box.minY), 0), min(Int(box.maxX), width), min(Int(box.maxY), height))
        guard x1 - x0 > 2 * near, y1 - y0 > 2 * near else { return box }
        // Two flat colours side by side, as where a card ends, are still nothing.
        func isBlank(column x: Int) -> Bool { (max(y0, 1)..<y1).count { changes($0 * width + x, ($0 - 1) * width + x) } <= 1 }
        func isBlank(row y: Int) -> Bool { (max(x0, 1)..<x1).count { changes(y * width + $0, y * width + $0 - 1) } <= 1 }
        /// How much of a side is an edge: the line `at` differs from the one before it.
        func edge(column x: Int) -> Int { (y0..<y1).count { changes($0 * width + x, $0 * width + x - 1) } }
        func edge(row y: Int) -> Int { (x0..<x1).count { changes(y * width + $0, (y - 1) * width + $0) } }
        /// `out` is -1 for the left and the top. `side` is the first line of the picture there,
        /// or the first one past it for the right and the bottom.
        func moved(_ side: Int, out: Int, limit: Int, span: Int, most: Int, isBlank: (Int) -> Bool, edge: (Int) -> Int) -> Int {
            func outside(_ line: Int) -> Int { out < 0 ? line - 1 : line }
            func inPicture(_ line: Int) -> Bool { line > 0 && line < limit }
            if (0..<near).contains(where: { !inPicture(outside(side + out * $0)) || isBlank(outside(side + out * $0)) }) { return side }
            var line = side + out
            while abs(line - side) <= most, inPicture(outside(line)) {
                // What ends without an edge of its own is something else beside the photo.
                if isBlank(outside(line)) { return edge(line) * 5 >= span * 3 ? line : side }
                line += out
            }
            return side
        }
        let (wide, tall) = (x1 - x0, y1 - y0)
        x0 = moved(x0, out: -1, limit: width, span: tall, most: wide, isBlank: isBlank(column:), edge: edge(column:))
        x1 = moved(x1, out: 1, limit: width, span: tall, most: wide, isBlank: isBlank(column:), edge: edge(column:))
        y0 = moved(y0, out: -1, limit: height, span: x1 - x0, most: tall, isBlank: isBlank(row:), edge: edge(row:))
        y1 = moved(y1, out: 1, limit: height, span: x1 - x0, most: tall, isBlank: isBlank(row:), edge: edge(row:))
        return CGRect(x: x0, y: y0, width: x1 - x0, height: y1 - y0)
    }
}
