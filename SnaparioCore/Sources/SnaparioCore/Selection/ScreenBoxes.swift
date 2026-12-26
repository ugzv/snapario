import CoreGraphics
import Foundation

/// One thing seen on a picture of a screen.
public struct ScreenBox: Hashable, Sendable {
    public enum Kind: Sendable {
        /// A flat part with edges of its own: a window, a panel, a card, a button, a field.
        case surface
        /// A cluster of detail: a line of text, a paragraph, an icon.
        case content
        /// Writing set apart from its neighbours by a change of ink or a divider.
        case label
        /// A photo or another picture, which is one thing however much is in it.
        case picture
        /// Things that belong together by the space around them, such as a photo with its caption.
        case group
    }

    var isDetail: Bool { kind == .content || kind == .label }

    public var rect: CGRect
    public var kind: Kind
    /// The measured corner in screen points. Nil means the outline was uncertain.
    public var cornerRadius: CGFloat?
    /// The blank round a whole paragraph or line that was read. Nil for anything else.
    public var room: CGFloat?
    /// Whether detail is writing, once the picture was read: words are, an icon or a drawing is
    /// not. Nil while only its shape is known.
    public var isWriting: Bool?
    /// Whether its sides were measured to the pixel, and are not only near the thing.
    public var isExact = false

    public func offsetBy(dx: CGFloat, dy: CGFloat) -> Self {
        var moved = self
        moved.rect = rect.offsetBy(dx: dx, dy: dy)
        return moved
    }

    func contains(_ point: CGPoint) -> Bool {
        guard rect.contains(point) else { return false }
        guard let r = cornerRadius, r > 0 else { return true }
        let dx = max(0, abs(point.x - rect.midX) - (rect.width / 2 - r))
        let dy = max(0, abs(point.y - rect.midY) - (rect.height / 2 - r))
        return dx * dx + dy * dy <= r * r
    }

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
    /// A straight edge at least this long divides things; it is not part of a letter, even of
    /// a large headline.
    private static let rule = 120

    /// A part of a screen to be read by itself: a window, or the screen as a whole.
    public struct Part: Equatable, Sendable {
        public var rect: CGRect
        /// The windows lying over it. What is found under them is not this part's own.
        public var front: [CGRect]
    }

    /// Each window is read by itself, so nothing in one is run together with its neighbour;
    /// the screen as a whole holds the menu bar and the desktop. `windows` are front to back,
    /// and one wholly covered by another is not read.
    public static func parts(of screen: CGRect, windows: [CGRect]) -> [Part] {
        var front: [CGRect] = []
        var parts: [Part] = []
        for window in windows {
            let rect = window.intersection(screen).integral
            guard !rect.isEmpty else { continue }
            if !front.contains(where: { $0.contains(rect) }) { parts.append(Part(rect: rect, front: front)) }
            front.append(rect)
        }
        return parts + [Part(rect: screen, front: front)]
    }

    /// The things in one part of a picture of a screen that is `size` points large.
    public static func find(in image: CGImage, size: CGSize, part: Part) -> [ScreenBox] {
        let scale = CGFloat(image.width) / size.width
        let pixels = part.rect.applying(CGAffineTransform(scaleX: scale, y: scale))
        guard let cut = image.cropping(to: pixels) else { return [] }
        return geometry(in: cut, size: part.rect.size)
            .map { $0.offsetBy(dx: part.rect.minX, dy: part.rect.minY) }
            .filter { box in !part.front.contains { $0.contains(CGPoint(x: box.rect.midX, y: box.rect.midY)) } }
    }

    /// The things on a picture of a screen that is `size` points large, in those points,
    /// counted from its top left. By the pixels alone, which is quick: `read` then sets right
    /// what is writing.
    public static func find(in image: CGImage, size: CGSize) -> [ScreenBox] {
        geometry(in: image, size: size)
    }

    /// Lines, paragraphs and icons as a person reads them, in place of what the gaps between
    /// pixels suggested. `windows` keep a line in one from running on into the next.
    public static func read(_ boxes: [ScreenBox], in image: CGImage, size: CGSize, windows: [CGRect] = []) async -> [ScreenBox] {
        // The reader does part of its work in Swift tasks. Waiting for it in one of those can
        // leave it no thread to finish on.
        await withCheckedContinuation { done in
            reader.async { done.resume(returning: Reading.refine(boxes, in: image, size: size, windows: windows)) }
        }
    }

    /// Loads the reader ahead of the first capture. After an install that can take half a minute.
    public static func warmUp() {
        reader.async {
            guard let blank = CGContext.rgba(256, 64)?.makeImage() else { return }
            _ = Reading.refine([], in: blank, size: CGSize(width: 256, height: 64))
        }
    }

    private static let reader = DispatchQueue(label: "Reading", qos: .userInitiated)

    private static func geometry(in image: CGImage, size: CGSize) -> [ScreenBox] {
        // Read at two pixels to a point when the picture has them: halved first, a divider
        // one pixel wide fades into what is beside it.
        let scale = image.width >= Int(size.width) * 2 ? 2 : 1
        let width = Int(size.width) * scale, height = Int(size.height) * scale
        guard width > 2 * scale, height > 2 * scale else { return [] }
        guard let rgba = image.rgbaBytes(width: width, height: height, quality: .high, space: CGColorSpace(name: CGColorSpace.sRGB)) else { return [] }
        return find(rgba: rgba, width: width, height: height, scale: scale)
    }

    /// `rgba` is four bytes a pixel, rows from the top, `scale` pixels to a point. The boxes
    /// are in points, counted from the top left.
    private static func find(rgba: [UInt8], width pixelsWide: Int, height pixelsHigh: Int, scale: Int) -> [ScreenBox] {
        guard rgba.count >= pixelsWide * pixelsHigh * 4 else { return [] }
        let width = pixelsWide / scale, height = pixelsHigh / scale
        let count = width * height
        let (photos, grain) = Pictures.find(rgba: rgba, width: pixelsWide, height: pixelsHigh, scale: scale)
        // Whether each point differs from the one to its left, and from the one above it:
        // true when any of its pixels differs from the pixel before.
        var left = [Bool](repeating: false, count: count)
        var above = [Bool](repeating: false, count: count)
        rgba.withUnsafeBufferPointer { bytes in
            func differ(_ a: Int, _ b: Int, _ edge: Int) -> Bool {
                abs(Int(bytes[a * 4]) - Int(bytes[b * 4])) > edge
                    || abs(Int(bytes[a * 4 + 1]) - Int(bytes[b * 4 + 1])) > edge
                    || abs(Int(bytes[a * 4 + 2]) - Int(bytes[b * 4 + 2])) > edge
            }
            for y in 0..<height {
                let textured = grain.filter { $0.minY <= CGFloat(y) && $0.maxY > CGFloat(y) }
                for x in 0..<width {
                    let threshold = textured.contains { $0.minX <= CGFloat(x) && $0.maxX > CGFloat(x) } ? 12 : edge
                    let i = y * width + x
                    left[i] = x == 0
                    above[i] = y == 0
                    for row in y * scale..<(y + 1) * scale {
                        for column in x * scale..<(x + 1) * scale {
                            let at = row * pixelsWide + column
                            if !left[i], column > 0, differ(at, at - 1, threshold) { left[i] = true }
                            if !above[i], row > 0, differ(at, at - pixelsWide, threshold) { above[i] = true }
                        }
                    }
                }
            }
        }
        var pictures = photos
        let rings = outlines(left: left, above: above, width: width, height: height, pictures: &pictures) { x, y in
            let at = (min(max(y, 0), height - 1) * scale * pixelsWide + min(max(x, 0), width - 1) * scale) * 4
            return Int(rgba[at]) + Int(rgba[at + 1]) + Int(rgba[at + 2])
        }
        let (flats, firm) = surfaces(left: left, above: above, width: width, height: height)
        pictures = pictures.flatMap { inFront(of: $0, firm, left: left, above: above, width: width) }
        for surface in flats {
            if let art = artwork(on: surface.rect, left: left, above: above, width: width, height: height),
               !pictures.contains(where: { $0.intersects(art) }) { pictures.append(art) }
        }
        // Skip soft margins running partway into a picture and bands inside it.
        let surfaces = (flats + rings)
            .filter { surface in
                !pictures.contains { picture in
                    !firm.contains(surface.rect) && straddles(surface.rect, picture) || isBackdrop(surface.rect, in: picture)
                }
            }
        let (writing, rows) = detail(left: left, above: above, width: width, height: height, frames: surfaces.map(\.rect), pictures: pictures)
        let (content, icons) = TextBlocks.find(
            in: writing, width: width, height: height, rgba: rgba, scale: scale,
            roots: surfaces.map(\.rect))
        // Detail that straddles the edge of a pane or a card is two things run together.
        let holders = surfaces.filter { $0.rect.width >= 80 && $0.rect.height >= 40 }
        let whole = content.filter { piece in
            if !holders.contains(where: { straddles(piece.rect, $0.rect) }) { return true }
            // A foreground dialog may overlap a pane behind it. Keep the text
            // when its margins agree with the dialog on both sides.
            return holders.contains { $0.rect.contains(piece.rect) && piece.rect.width > $0.rect.width * 0.8
                && abs(piece.rect.midX - $0.rect.midX) < 20 && piece.rect.height >= 48 }
        }
        // A frame holding a picture and next to nothing else, such as a photo with a plain
        // backdrop, is seen as one picture.
        func color(_ x: Int, _ y: Int) -> SIMD3<Int> {
            let at = (y * scale * pixelsWide + x * scale) * 4
            return SIMD3(Int(rgba[at]), Int(rgba[at + 1]), Int(rgba[at + 2]))
        }
        let edges = zip(left, above).map { $0 || $1 }
        let frames = surfaces.map(\.rect).filter { card in
            // A surface as large as the picture is the page, not a frame.
            guard card.width * card.height < CGFloat(width * height) / 2 else { return false }
            let inside = card.insetBy(dx: 2, dy: 2)
            // Cells, or several photos, make it a table or a panel however full it is.
            if pictures.count(where: { inside.contains($0) }) > 1
                || surfaces.contains(where: { inside.contains($0.rect) && $0.rect.width >= 40 && $0.rect.height >= 16 }) { return false }
            if isFrame(card, of: pictures, writing: writing, width: width) { return true }
            let backdrop = color(Int(card.midX), Int(card.minY) + 3)
            return Groups.isOnePicture(card, edges: edges, width: width) { x, y in
                let off = color(x, y) &- backdrop
                return max(abs(off.x), abs(off.y), abs(off.z)) <= 8
            }
        }
        let seen = icons + frames + pictures.filter { picture in !frames.contains { $0.insetBy(dx: -3, dy: -3).contains(picture) } }
        let apart = whole.filter { piece in
            !frames.contains { $0.contains(piece.rect) } && !icons.contains { $0.intersects(piece.rect) }
        }
        let loose = surfaces.filter { surface in
            !frames.contains { isBackdrop(surface.rect, in: $0) } && !icons.contains { $0.contains(surface.rect) }
        }
        let posts = rows.filter { row in !seen.contains { $0.intersects(row) && !row.contains($0) } }
        let captions = seen.flatMap { Pictures.caption(in: $0, rgba: rgba, width: pixelsWide, scale: scale) }
        let inside = apart.filter { piece in
            !posts.contains { $0.minY == 0 && piece.rect.minY < $0.maxY && piece.rect.maxY > $0.maxY + 10 }
        }
        let groups = Groups.find(writing: writing, cards: loose.map(\.rect), pictures: seen, width: width, height: height)
        let boxes = distinct(captions + seen.map { ScreenBox($0, .picture) } + loose + inside
            + posts.map { ScreenBox($0, .surface) } + groups.map { ScreenBox($0, .group) })
        /// Whether letters go on right beside a box, so it is cut out of a word.
        func isMidWord(_ rect: CGRect) -> Bool {
            let rows = max(0, Int(rect.minY))..<min(height, Int(rect.maxY))
            return [Int(rect.minX) - 4..<Int(rect.minX) - 1, Int(rect.maxX) + 1..<Int(rect.maxX) + 4].allSatisfy { side in
                side.clamped(to: 0..<width).contains { x in rows.contains { writing[$0 * width + x] } }
            }
        }
        return boxes.compactMap { box in
            guard !box.isDetail, box.kind != .group else { return box }
            // Very short strips of solid ink are often the outline of an underlined word.
            if box.kind == .surface, box.rect.height <= 18, box.rect.width > box.rect.height * 2 {
                return isMidWord(box.rect) ? nil : ScreenBox(box.rect, .label)
            }
            var fitted = box
            fitted.cornerRadius = cornerRadius(of: box.rect, left: left, above: above, width: width)
            return fitted
        }
    }

    /// A logo or illustration can sit across the top of a card. Trace the break
    /// in the border in both directions before clearing that edge from the text.
    private static func artwork(on frame: CGRect, left: [Bool], above: [Bool], width: Int, height: Int) -> CGRect? {
        let y = Int(frame.minY), x = Int(frame.minX), end = Int(frame.maxX)
        guard y > 32, frame.width >= 120, frame.height >= 48 else { return nil }
        let edge = (x..<end).filter { above[y * width + $0] }
        guard let first = edge.first, let last = edge.last, first - x < 12, end - last < 12 else { return nil }
        // Detail inside the illustration can cross the same scan line.
        let gaps = zip(edge, edge.dropFirst()).filter { $1 - $0 > 2 }
        guard let start = gaps.first?.0, let stop = gaps.last?.1,
              stop - start >= 48, start > x + 8, stop < end - 8 else { return nil }
        let reach = stop - start
        let span = max(x + 2, start - reach / 5)..<min(end - 2, stop + reach / 5)
        func ink(_ row: Int) -> Bool {
            span.contains { left[row * width + $0] || above[row * width + $0] }
        }
        var top = y, bottom = y
        while top > 1, y - top < reach, ink(top - 1) { top -= 1 }
        while bottom + 1 < height, bottom - y < reach, ink(bottom + 1) { bottom += 1 }
        guard min(y - top, bottom - y) > reach / 4, max(y - top, bottom - y) < reach else { return nil }
        // The illustration can be wider than its intersection with the card.
        // Follow connected ink out to the first clear column, ignoring the border.
        func crosses(_ column: Int) -> Bool {
            (top...bottom).contains { row in
                abs(row - y) > 2 && (left[row * width + column] || above[row * width + column])
            }
        }
        var lo = start, hi = stop
        while lo > x + 1, crosses(lo - 1) { lo -= 1 }
        while hi + 1 < end, crosses(hi + 1) { hi += 1 }
        guard hi - lo <= reach * 2 else { return nil }
        return CGRect(x: lo, y: top, width: hi - lo, height: bottom - top)
    }

    /// Scan diagonally in from each corner until the first edge. On a circular
    /// arc, the smallest x + y is (2 - √2) times the radius. A stray shadow or
    /// overlapping badge can spoil one corner without changing the other three.
    private static func cornerRadius(of rect: CGRect, left: [Bool], above: [Bool], width: Int) -> CGFloat? {
        let half = min(rect.width, rect.height) / 2
        let diagonal = 2 - CGFloat(2).squareRoot()
        let reach = Int(ceil(min(half, 128) * diagonal)) + 2
        let height = left.count / width
        func first(_ x: Int, _ y: Int, _ dx: Int, _ dy: Int) -> CGFloat? {
            for distance in 0...reach {
                for step in 0...distance {
                    let u = x + step * dx, v = y + (distance - step) * dy
                    guard u > 0, u < width, v > 0, v < height else { continue }
                    let i = v * width + u
                    if left[i] || above[i] { return CGFloat(distance) / diagonal }
                }
            }
            return nil
        }
        let x = Int(rect.minX), y = Int(rect.minY), right = Int(rect.maxX), bottom = Int(rect.maxY)
        let samples = [first(x, y, 1, 1), first(right, y, -1, 1),
                       first(x, bottom, 1, -1), first(right, bottom, -1, -1)].compactMap { $0 }.sorted()
        guard samples.count >= 3 else { return nil }
        let middle = samples[samples.count / 2]
        let close = samples.filter { abs($0 - middle) <= max(3.5, middle * 0.15) }
        guard close.count >= 3, middle <= half + 4 else { return nil }
        let radius = (close.reduce(0, +) / CGFloat(close.count)).rounded()
        if radius <= 2 { return 0 }
        let fitted = radius >= half - 2 ? half : radius
        // A tilted frame can have similar diagonal insets but misses the arcs.
        guard fitted <= 5 || followsCorners(rect, radius: fitted, left: left, above: above, width: width) else { return nil }
        return fitted
    }

    /// Sample the four arcs of a rounded rectangle. A border needs a consistent
    /// edge with clear space just outside it, or it may be a ring inside a logo.
    private static func followsCorners(
        _ rect: CGRect, radius: CGFloat, left: [Bool], above: [Bool], width: Int
    ) -> Bool {
        let height = left.count / width
        func edge(_ x: Int, _ y: Int) -> Bool {
            x > 0 && x < width && y > 0 && y < height && (left[y * width + x] || above[y * width + x])
        }
        var matched = 0, outside = 0
        for dx in [-1.0, 1.0] {
            for dy in [-1.0, 1.0] {
                let centreX = rect.midX + dx * (rect.width / 2 - radius)
                let centreY = rect.midY + dy * (rect.height / 2 - radius)
                for step in 0..<6 {
                    let angle = (Double(step) + 0.5) * .pi / 12
                    let u = cos(angle) * dx, v = sin(angle) * dy
                    let x = Int((centreX + u * radius).rounded()), y = Int((centreY + v * radius).rounded())
                    if (y - 1...y + 1).contains(where: { row in (x - 1...x + 1).contains { edge($0, row) } }) {
                        matched += 1
                    }
                    if (3...6).contains(where: { distance in
                        let r = radius + CGFloat(distance)
                        return edge(Int((centreX + u * r).rounded()), Int((centreY + v * r).rounded()))
                    }) { outside += 1 }
                }
            }
        }
        return matched >= (radius < 12 ? 21 : 23) && outside <= 6
    }

    /// Smooth bands in a thumbnail can be smaller than a button. A control on a picture
    /// leaves room around it and covers only a small part of the picture.
    private static func isBackdrop(_ box: CGRect, in picture: CGRect) -> Bool {
        guard picture.insetBy(dx: -3, dy: -3).contains(box) else { return false }
        let button = (24...56).contains(box.height) && box.width <= picture.width * 0.45
            && picture.height >= box.height * 6 && box.width <= box.height * 7
        return (!button && box.width > 220) || box.height > 90
            || box.width >= picture.width * 0.85 || box.height >= picture.height * 0.85
            || box.width * box.height > picture.width * picture.height / 4
    }

    private static func isFrame(_ surface: CGRect, of pictures: [CGRect], writing: [Bool], width: Int) -> Bool {
        let room = surface.insetBy(dx: -3, dy: -3)
        let held = pictures.filter { room.contains($0) }.reduce(0) { $0 + $1.width * $1.height }
        let area = surface.width * surface.height
        guard held > 0, area <= held * 6 else { return false }
        var marks = 0
        for y in Int(surface.minY)..<Int(surface.maxY) {
            for x in Int(surface.minX)..<Int(surface.maxX) where writing[y * width + x] { marks += 1 }
        }
        return CGFloat(marks) < area * 0.007
    }

    private static func straddles(_ piece: CGRect, _ surface: CGRect) -> Bool {
        let shared = piece.intersection(surface)
        return !shared.isNull && shared.width > 8 && shared.height > 8
            && !surface.insetBy(dx: -3, dy: -3).contains(piece) && !piece.insetBy(dx: -3, dy: -3).contains(surface)
    }

    // MARK: Surfaces

    /// The flat parts whose outline is mostly their own, which makes them a rectangle and not
    /// the gap between other things.
    /// `firm` are those with nearly all of their outline, so they are whole and in front.
    private static func surfaces(left: [Bool], above: [Bool], width: Int, height: Int) -> (all: [ScreenBox], firm: [CGRect]) {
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

        var firm: [CGRect] = []
        let all = bounds.sorted { $0.key < $1.key }.compactMap { r, box -> ScreenBox? in
            let w = box.maxX - box.minX + 1, h = box.maxY - box.minY + 1
            // A small shape that fills little of its own box is a letter, not a button.
            guard w >= 22, h >= 14, box.size >= 120, max(w, h) >= 90 || box.size * 2 >= w * h else { return nil }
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
            // A small one with much writing on it needs a clear outline, or it is a letter.
            guard own * 2 >= seen, max(w, h) >= 90 || box.size * 4 >= w * h * 3 || own * 8 >= seen * 7 else { return nil }
            let rect = CGRect(x: box.minX, y: box.minY, width: w, height: h)
            if w >= 160, h >= 80, own * 10 >= seen * 9 { firm.append(rect) }
            return ScreenBox(rect, .surface)
        }
        return (all, firm)
    }

    /// The parts of a photo that show beside a dialog lying over it. With part of the gap
    /// between two photos covered, the two would be taken for one.
    private static func inFront(of picture: CGRect, _ firm: [CGRect], left: [Bool], above: [Bool], width: Int) -> [CGRect] {
        guard let front = firm.first(where: { straddles($0, picture) && !picture.contains($0) }) else { return [picture] }
        let over = picture.intersection(front)
        let beside = [
            CGRect(x: picture.minX, y: picture.minY, width: picture.width, height: over.minY - picture.minY),
            CGRect(x: picture.minX, y: over.maxY, width: picture.width, height: picture.maxY - over.maxY),
            CGRect(x: picture.minX, y: picture.minY, width: over.minX - picture.minX, height: picture.height),
            CGRect(x: over.maxX, y: picture.minY, width: picture.maxX - over.maxX, height: picture.height),
        ].filter { $0.width >= 24 && $0.height >= 24 }
        guard let clear = beside.max(by: { $0.width * $0.height < $1.width * $1.height }) else { return [] }
        // Columns with no edge at all for a few points part it, as between two photos.
        var parts: [Range<Int>] = [], start: Int?, blank = 0
        let rows = Int(clear.minY) + 2..<Int(clear.maxY) - 2
        for x in Int(clear.minX)..<Int(clear.maxX) {
            let plain = !rows.contains { left[$0 * width + x] || above[$0 * width + x] }
            blank = plain ? blank + 1 : 0
            if !plain, start == nil { start = x }
            if blank == 3, let from = start { parts.append(from..<x - 2); start = nil }
        }
        if let from = start { parts.append(from..<Int(clear.maxX)) }
        parts.removeAll { $0.count < 24 }
        guard parts.count > 1 else { return [clear] }
        return parts.map { x in
            // Each runs on as far as nothing covers it.
            let covered = over.minX < CGFloat(x.upperBound) && over.maxX > CGFloat(x.lowerBound)
            return CGRect(x: CGFloat(x.lowerBound), y: covered ? clear.minY : picture.minY, width: CGFloat(x.count), height: covered ? clear.height : picture.height)
        }
    }

    // MARK: Outlines

    /// Closed rings of edge, such as a faint capsule button whose soft corners let its fill
    /// run into the page.
    private static func outlines(
        left: [Bool], above: [Bool], width: Int, height: Int, pictures: inout [CGRect], light: (Int, Int) -> Int
    ) -> [ScreenBox] {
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
            guard w >= 20, h >= 16, pixels.count >= w + h else { continue }
            // A continuous edge around a photo can be tilted or round. Take its
            // outside bounds even when few pixels run along the sides of that box.
            let bounds = CGRect(x: minX, y: minY, width: w, height: h)
            if let i = pictures.firstIndex(where: { photo in
                bounds.insetBy(dx: 2, dy: 2).contains(photo)
                    && abs(bounds.midX - photo.midX) <= bounds.width / 10
                    && abs(bounds.midY - photo.midY) <= bounds.height / 10
                    && bounds.width <= photo.width * 1.6 && bounds.height <= photo.height * 1.6
            }) {
                pictures[i] = bounds
                continue
            }
            // Round buttons and short pills have too little straight border.
            if h >= 16, h <= 256, w >= h - 2, w <= (h < 30 ? 12 : 3) * h, pixels.count <= 8 * (w + h),
               followsCorners(bounds, radius: min(bounds.width, bounds.height) / 2, left: left, above: above, width: width) {
                found.append(ScreenBox(bounds, .surface))
                continue
            }
            guard w >= 28 else { continue }
            // A border is thin: a few points inside it is as light as outside. A letter is
            // solid ink, which is not.
            let (midX, midY) = ((minX + maxX) / 2, (minY + maxY) / 2)
            let thin = [
                (light(minX + 4, midY), light(minX - 3, midY)), (light(maxX - 4, midY), light(maxX + 3, midY)),
                (light(midX, minY + 4), light(midX, minY - 3)), (light(midX, maxY - 4), light(midX, maxY + 3)),
            ].filter { abs($0 - $1) <= 120 }.count
            // Upright strokes can leave two opposite gaps, as in a capital H.
            guard thin >= (w < h ? 3 : 2) else { continue }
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
            found.append(ScreenBox(bounds, .surface))
        }
        return found
    }

    // MARK: Detail

    /// The edges that belong to letters, icons and pictures: those of rules and of the
    /// frames of surfaces are left out, or they would join everything inside a frame.
    private static func detail(
        left: [Bool], above: [Bool], width: Int, height: Int, frames: [CGRect], pictures: [CGRect]
    ) -> (writing: [Bool], rows: [CGRect]) {
        var detail = [Bool](repeating: false, count: width * height)
        var rules: [Range<Int>: [Int]] = [:]
        func keepShortRuns(of edges: [Bool], horizontal: Bool, lines: Int, length: Int, index: (Int, Int) -> Int) {
            for line in 0..<lines {
                var start = 0
                for position in 0...length {
                    if position < length, edges[index(line, position)] { continue }
                    if position - start < rule {
                        for p in start..<position { detail[index(line, p)] = true }
                    } else if horizontal {
                        rules[start..<position, default: []].append(line + 1)
                    }
                    start = position + 1
                }
            }
        }
        // The picture's own border counts as an edge, so the first row and column are skipped.
        keepShortRuns(of: above, horizontal: true, lines: height - 1, length: width) { ($0 + 1) * width + $1 }
        keepShortRuns(of: left, horizontal: false, lines: width - 1, length: height) { $1 * width + $0 + 1 }

        func clear(_ x: Int, _ y: Int, _ w: Int, _ h: Int) {
            for row in max(y, 0)..<max(min(y + h, height), max(y, 0)) {
                for column in max(x, 0)..<max(min(x + w, width), max(x, 0)) { detail[row * width + column] = false }
            }
        }
        // What is in a picture is the picture's own, not writing to be read.
        for picture in pictures {
            clear(Int(picture.minX) - 1, Int(picture.minY) - 1, Int(picture.width) + 3, Int(picture.height) + 3)
        }
        for frame in frames {
            let (x, y, w, h) = (Int(frame.minX), Int(frame.minY), Int(frame.width), Int(frame.height))
            // The sides, and the corners, where a rounded frame is no straight line.
            clear(x - 1, y - 1, w + 3, 3)
            clear(x - 1, y + h - 1, w + 3, 3)
            clear(x - 1, y - 1, 3, h + 3)
            clear(x + w - 1, y - 1, 3, h + 3)
            let corner = min(11, w / 4, h / 4)
            for cornerX in [x, x + w - corner] {
                for cornerY in [y, y + h - corner] { clear(cornerX, cornerY, corner, corner) }
            }
        }
        let dividers = rules.map { Divider(span: $0, heights: $1) }
            .sorted { ($0.span.lowerBound, $0.span.upperBound) < ($1.span.lowerBound, $1.span.upperBound) }
        var panels = rows(between: dividers, width: width)
        panels += openPanels(dividers, left: left, width: width, height: height)
        if !panels.contains(where: { $0.minY == 0 }), let header = header(detail, width: width, height: height) {
            panels.append(header)
        }
        return (detail, panels)
    }

    /// Rules with the same two ends, and how far down each one is, from the top.
    private struct Divider {
        let span: Range<Int>
        let heights: [Int]
    }

    /// A borderless toolbar has an isolated first row of controls across the screen.
    /// Use the top padding again below the row, stopping before any page content.
    private static func header(_ detail: [Bool], width: Int, height: Int) -> CGRect? {
        guard width >= 480, height >= 120 else { return nil }
        func blank(_ y: Int) -> Bool { !detail[y * width..<(y + 1) * width].contains(true) }
        guard let start = (0..<26).first(where: { !blank($0) }), start >= 6,
              let bottom = (start + 12..<90).first(where: { y in (y..<y + 12).allSatisfy(blank) }),
              (36...96).contains(start + bottom) else { return nil }
        let fifth = width / 5
        let occupied = (0..<5).filter { section in
            (start..<bottom).contains { y in
                let x = y * width + section * fifth
                return detail[x..<x + fifth].contains(true)
            }
        }
        guard occupied.first == 0, occupied.last == 4, occupied.count >= 3 else { return nil }
        let end = (bottom..<bottom + start).first { !blank($0) } ?? bottom + start
        return CGRect(x: 0, y: 0, width: width, height: end)
    }

    /// A card can run into a toolbar above it, or be cut off by a footer.
    /// Follow both sides from the intact edge. Never extend under the footer.
    private static func openPanels(_ dividers: [Divider], left: [Bool], width: Int, height: Int) -> [CGRect] {
        let bars = dividers.filter { $0.span.count >= width * 4 / 5 }.flatMap(\.heights)
        let headers = dividers.compactMap { divider -> (x: Int, y: Int)? in
            guard divider.span.count >= width / 3, let y = divider.heights.first(where: { (28...96).contains($0) }) else { return nil }
            return (divider.span.lowerBound, y)
        }
        var result: [CGRect] = []
        func sides(_ x: Int, _ right: Int, from top: Int, to bottom: Int) -> Bool {
            guard bottom - top >= 48, bottom - top <= 360 else { return false }
            func edge(_ x: Int, _ y: Int) -> Bool {
                let i = y * width + x
                return left[i - 6...i + 6].contains(true)
            }
            return (top + 7..<bottom - 7).allSatisfy { edge(x, $0) && edge(right, $0) }
        }
        for divider in dividers {
            let span = divider.span, x = span.lowerBound
            guard span.count <= width / 2, x > 6, span.upperBound < width - 6 else { continue }
            for edge in divider.heights {
                if let bar = bars.filter({ $0 > edge }).min(), sides(x, span.upperBound, from: edge, to: bar) {
                    result.append(CGRect(x: x, y: edge, width: span.count, height: bar - edge))
                }
                // Follow the header's break even if an ornament continues the bottom edge.
                for corner in headers where abs(corner.x - span.upperBound) <= span.count / 4
                    && corner.x < width - 6 && sides(x, corner.x, from: corner.y, to: edge) {
                    result.append(CGRect(x: x, y: corner.y, width: corner.x - x, height: edge - corner.y))
                    result.append(CGRect(x: 0, y: 0, width: width, height: corner.y))
                }
            }
        }
        return result
    }

    /// A feed with no card backgrounds still has repeated dividers with the same ends.
    /// A page-wide header can close the first row. Skip the two sides of a single rule.
    private static func rows(between dividers: [Divider], width: Int) -> [CGRect] {
        let headers = dividers.filter { $0.span.count >= width * 4 / 5 }
        var rows: [CGRect] = []
        if let header = headers.flatMap(\.heights).filter({ (32...84).contains($0) }).min() {
            rows.append(CGRect(x: 0, y: 0, width: width, height: header))
        }
        for divider in dividers {
            let span = divider.span, edges = divider.heights
            guard let first = edges.first, zip(edges, edges.dropFirst()).contains(where: { $1 - $0 >= 80 }) else { continue }
            var top = headers.filter { $0.span.contains(span) }.compactMap { $0.heights.last { $0 < first } }.max()
            for bottom in edges {
                if let top, bottom - top >= 80 {
                    rows.append(CGRect(x: span.lowerBound, y: top, width: span.count, height: bottom - top))
                }
                top = bottom
            }
        }
        return rows
    }

    // MARK: Tidying

    /// One box for each spot: where two have every side within a few points, the surface
    /// stays, or else the larger.
    private static func distinct(_ boxes: [ScreenBox]) -> [ScreenBox] {
        func rank(_ kind: ScreenBox.Kind) -> Int { kind == .picture ? 0 : kind == .surface ? 1 : kind == .label ? 2 : kind == .content ? 3 : 4 }
        let ordered = boxes.sorted { a, b in
            if a.kind != b.kind { return rank(a.kind) < rank(b.kind) }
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
    public func isClose(to other: CGRect, within distance: CGFloat) -> Bool {
        abs(minX - other.minX) <= distance && abs(minY - other.minY) <= distance
            && abs(maxX - other.maxX) <= distance && abs(maxY - other.maxY) <= distance
    }
}
