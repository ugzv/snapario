import CoreGraphics
import Foundation
import Vision

/// Reads the writing on a picture the way a person does: words set close are a line, lines that
/// ran out of room are a paragraph, and lines that had room to spare are a list. The text reader
/// of macOS says where the words are, also on photos and colour fades. The pixels say exactly
/// where each one ends.
enum Reading {
    /// One word, and the line the reader saw it on. Only its place is kept, never what it says.
    struct Word: Equatable {
        var rect: CGRect
        var line: Int
        /// How many letters it has.
        var letters: Int
        var shape = Shape()
    }

    /// How a word is written, which tells a new item from a sentence going on.
    struct Shape: Equatable {
        /// Starts with a capital. Nil in a script without them.
        var capital: Bool?
        /// Ends a sentence or a part of one.
        var ends = false
        /// Cut short with dots for want of room.
        var cut = false
        /// One sign that is no letter or number, which is how an icon is read.
        var symbol = false
        /// Starts with a digit.
        var digit = false
        /// Such as "5.2." or "3)".
        var number = false

        init() {}
        init(_ word: Substring) {
            if let first = word.first(where: \.isLetter), first.isUppercase || first.isLowercase { capital = first.isUppercase }
            cut = word.hasSuffix("…") || word.hasSuffix("...")
            ends = !cut && word.last.map { !$0.isLetter && !$0.isNumber } ?? false
            symbol = word.count == 1 && word.allSatisfy { !$0.isLetter && !$0.isNumber && !"\"'“”‘’«»([{$€£#@&-–—/|".contains($0) }
            // A price starts with a figure too, behind the sign of its currency.
            digit = word.first?.isNumber == true || word.first?.isCurrencySymbol == true && word.dropFirst().first?.isNumber == true
            number = digit && (word.last == "." || word.last == ")")
        }
    }

    struct Line: Equatable {
        var rect: CGRect
        var words: [CGRect]
        var shapes: [Shape] = []
        /// The colours of its writing, or none where what is behind it is not plain.
        var inks: [SIMD3<Int>] = []
        /// How large the letters are, whichever of them reach up or down.
        var size: CGFloat = 0
        var letters = 0
        /// The widest blank there can be between two of its words.
        var gap: CGFloat = .infinity
        /// Whether a bullet, a number or an icon stands before it.
        var marked = false

        /// How wide its letters are on average, which goes by their size.
        var letterWidth: CGFloat { words.reduce(0) { $0 + $1.width } / CGFloat(max(letters, 1)) }

        /// Whether at least this share of its words has one colour.
        func isMostly(_ share: Double) -> Bool {
            guard inks.count > 1, let ink else { return false }
            return Double(inks.count { Page.apart($0, ink) <= 12 }) >= Double(inks.count) * share
        }

        /// The colour most of its words have.
        var ink: SIMD3<Int>? {
            inks.max { a, b in inks.count { Page.apart($0, a) <= 30 } < inks.count { Page.apart($0, b) <= 30 } }
        }
    }

    // MARK: From the picture

    /// Puts what is read in place of what the blank gaps alone suggested. `windows` are walls no line runs through.
    /// Waits for the text reader, so never call it from a Swift task: `ScreenBoxes.read` does it
    /// on a queue of its own.
    static func refine(_ boxes: [ScreenBox], in image: CGImage, size: CGSize, windows: [CGRect] = []) -> [ScreenBox] {
        let words = words(in: image, size: size)
        guard !words.isEmpty, let page = Page(image, size: size) else { return boxes }
        let boxes = boxes.filter { $0.kind != .surface || !cutsWords($0.rect, words) }
        let walls = boxes.filter { $0.kind == .surface }.map(\.rect) + windows
        let pictures = boxes.filter { $0.kind == .picture }.map(\.rect)
        let lines = lines(from: words, walls: walls, page: page).filter { line in
            // What is written on something in a photo belongs to the photo.
            !pictures.contains { $0.insetBy(dx: -2, dy: -2).contains(line.rect) } || page.isSetOnTop(line.rect)
        }
        let icons = page.icons(size: size, besides: lines.map(\.rect), frames: walls, pictures: pictures) + pictures.flatMap(page.badges)
        let found = withoutPatches(whole(merge(paragraphs(of: lines, walls: walls), lines: lines, icons: icons, into: boxes)),
                                   of: pictures, words: words.map(\.rect))
        let buttons = pictures.flatMap(page.buttons).filter { button in !found.contains { $0.kind == .surface && $0.rect.isClose(to: button, within: 5) } }
        return found + buttons.map { ScreenBox($0, .surface) } + page.cards(below: found)
    }

    /// An edge that runs through the middle of words is none. A dialog in front hides the rest
    /// of a word, so what is left of it ends there.
    private static func cutsWords(_ box: CGRect, _ words: [Word]) -> Bool {
        return words.map(\.rect).count { word in
            let inner = word.insetBy(dx: max(5, word.width * 0.15), dy: word.height * 0.35)
            guard !inner.isNull, inner.width > 0 else { return false }
            let upright = [box.minX, box.maxX].contains { inner.minX < $0 && $0 < inner.maxX } && box.minY < inner.minY && inner.maxY < box.maxY
            let level = [box.minY, box.maxY].contains { inner.minY < $0 && $0 < inner.maxY } && box.minX < inner.minX && inner.maxX < box.maxX
            return upright || level
        } >= 1
    }

    private static func words(in image: CGImage, size: CGSize) -> [Word] {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        request.usesLanguageCorrection = false
        request.minimumTextHeight = 0.006
        do { try VNImageRequestHandler(cgImage: image).perform([request]) } catch { return [] }
        return (request.results ?? []).enumerated().flatMap { line, observation -> [Word] in
            guard let text = observation.topCandidates(1).first else { return [] }
            return text.string.split(separator: " ").compactMap { word in
                guard let box = try? text.boundingBox(for: word.startIndex..<word.endIndex)?.boundingBox else { return nil }
                return Word(rect: box.upsideDown.scaled(to: size), line: line, letters: word.count, shape: Shape(word))
            }
        }
    }

    /// The pixels, to see where ink begins and ends.
    struct Page {
        let width, height: Int
        let scale: CGFloat
        private let rgba: [UInt8]

        init?(_ image: CGImage, size: CGSize) {
            (width, height) = (image.width, image.height)
            scale = CGFloat(image.width) / size.width
            guard let rgba = image.rgbaBytes(width: width, height: height, space: CGColorSpace(name: CGColorSpace.sRGB)) else { return nil }
            self.rgba = rgba
        }

        private func color(_ x: Int, _ y: Int) -> SIMD3<Int> {
            let at = (y * width + x) * 4
            return SIMD3(Int(rgba[at]), Int(rgba[at + 1]), Int(rgba[at + 2]))
        }

        static func apart(_ a: SIMD3<Int>, _ b: SIMD3<Int>) -> Int {
            let off = a &- b
            return max(abs(off.x), abs(off.y), abs(off.z))
        }

        /// The colour most of `rect` has, and the share that has it.
        private func commonest(_ xs: Range<Int>, _ ys: Range<Int>, where counts: (SIMD3<Int>) -> Bool = { _ in true }) -> (SIMD3<Int>, Double)? {
            var tally: [SIMD3<Int>: (count: Int, sum: SIMD3<Int>)] = [:]
            var all = 0
            for y in ys {
                for x in xs {
                    let c = color(x, y)
                    all += 1
                    guard counts(c) else { continue }
                    let old = tally[c &>> 3] ?? (0, .zero)
                    tally[c &>> 3] = (old.count + 1, old.sum &+ c)
                }
            }
            guard let top = tally.max(by: { ($0.value.count, $0.key.x, $0.key.y, $0.key.z) < ($1.value.count, $1.key.x, $1.key.y, $1.key.z) }), all > 0 else { return nil }
            return (top.value.sum / SIMD3(repeating: top.value.count), Double(top.value.count) / Double(all))
        }

        private func pixels(_ rect: CGRect) -> (Range<Int>, Range<Int>) {
            ((Int(rect.minX * scale)..<max(Int(rect.maxX * scale), Int(rect.minX * scale))).clamped(to: 0..<width),
             (Int(rect.minY * scale)..<max(Int(rect.maxY * scale), Int(rect.minY * scale))).clamped(to: 0..<height))
        }

        /// How to tell writing from what is behind it: by the one colour behind it, or over a
        /// photo or a fade, where there is none, by its own.
        enum Paper {
            case plain(SIMD3<Int>), busy(ink: SIMD3<Int>)
        }

        func paper(_ rect: CGRect) -> Paper? {
            let (xs, ys) = pixels(rect)
            guard xs.count > 2, ys.count > 2, let (color, share) = commonest(xs, ys) else { return nil }
            if share > 0.35 { return .plain(color) }
            // All round the writing is what lies behind it, so its own colour is far from that.
            let round = stride(from: xs.lowerBound, to: xs.upperBound, by: max(xs.count / 48, 1)).flatMap { [self.color($0, ys.lowerBound), self.color($0, ys.upperBound - 1)] }
            guard let (ink, part) = commonest(xs, ys, where: { c in round.count { Self.apart($0, c) > 70 } * 20 >= round.count * 19 }), part > 0.03 else { return nil }
            return .busy(ink: ink)
        }

        /// The colour of the writing itself.
        func ink(_ rect: CGRect, on paper: Paper) -> SIMD3<Int>? {
            let (xs, ys) = pixels(rect)
            switch paper {
            case .plain(let behind): return commonest(xs, ys) { Self.apart($0, behind) > 70 }?.0
            case .busy(let ink): return ink
            }
        }

        private func isInk(_ c: SIMD3<Int>, _ paper: Paper) -> Bool {
            switch paper {
            case .plain(let behind): Self.apart(c, behind) > 34
            case .busy(let ink): Self.apart(c, ink) <= 56
            }
        }

        func hasInk(x: Int, _ ys: Range<Int>, on paper: Paper) -> Bool {
            ys.contains { isInk(color(x, $0), paper) }
        }

        func hasInk(y: Int, _ xs: Range<Int>, on paper: Paper) -> Bool {
            xs.contains { isInk(color($0, y), paper) }
        }

        /// Writing laid over a photo is one even colour. A sign or a label in the photo is lit
        /// and shaded like the rest of it.
        func isSetOnTop(_ rect: CGRect) -> Bool {
            let (xs, ys) = pixels(rect)
            var even = 0, all = 0
            guard xs.count > 4, ys.count > 4, let (ink, _) = commonest(xs, ys, where: { c in
                min(c.x, c.y, c.z) >= 232 || max(c.x, c.y, c.z) <= 24 }) else { return false }
            for y in ys.dropFirst() { for x in xs.dropFirst() where Self.apart(color(x, y), ink) <= 3 {
                all += 1
                if Self.apart(color(x - 1, y), ink) <= 3 || Self.apart(color(x, y - 1), ink) <= 3 { even += 1 }
            } }
            return all * 100 >= xs.count * ys.count * 5 && even * 10 >= all * 8
        }

        /// Words as high as their own ink goes.
        func snug(_ words: [CGRect], on paper: Paper) -> [CGRect] {
            let (xs, ys) = pixels(words.dropFirst().reduce(words[0]) { $0.union($1) })
            guard let top = ys.first(where: { hasInk(y: $0, xs, on: paper) }), let bottom = ys.last(where: { hasInk(y: $0, xs, on: paper) }) else { return words }
            return words.map { CGRect(x: $0.minX, y: CGFloat(top) / scale, width: $0.width, height: CGFloat(bottom + 1 - top) / scale) }
        }

        /// Whether something small stands alone just before a line, as a bullet does.
        func isMarked(_ line: CGRect) -> Bool {
            guard let paper = paper(line) else { return false }
            let (_, ys) = pixels(line), tall = ys.count, end = Int(line.minX * scale)
            let reach = max(end - tall * 5 / 2, 0)
            guard end - reach > tall / 2 else { return false }
            let inked = (reach..<end).filter { hasInk(x: $0, ys, on: paper) }
            guard let first = inked.first, let last = inked.last else { return false }
            // A divider goes on above and below the line.
            for y in [ys.lowerBound - tall / 2, ys.upperBound + tall / 2] where y >= 0 && y < height && hasInk(y: y, first..<last + 1, on: paper) { return false }
            return first > reach + tall / 4 && end - last > max(tall / 4, 3) && last - first <= tall * 7 / 4
        }

        /// The small drawings left once writing, frames and photos are taken away.
        func icons(size: CGSize, besides lines: [CGRect], frames: [CGRect], pictures: [CGRect]) -> [CGRect] {
            let w = Int(size.width), h = Int(size.height), step = max(Int(scale), 1)
            guard w > 8, h > 8 else { return [] }
            var marks = [Bool](repeating: false, count: w * h)
            for y in 1..<h - 1 {
                for x in 1..<w - 1 {
                    let px = x * step, py = y * step
                    guard px + step < width, py + step < height else { continue }
                    let here = color(px, py)
                    marks[y * w + x] = Self.apart(here, color(px + step, py)) > 22 || Self.apart(here, color(px, py + step)) > 22
                        || Self.apart(here, color(px + step / 2, py + step / 2)) > 22
                }
            }
            func clear(_ rect: CGRect) {
                let xs = (Int(rect.minX)..<max(Int(rect.maxX.rounded(.up)), Int(rect.minX))).clamped(to: 0..<w)
                for y in (Int(rect.minY)..<max(Int(rect.maxY.rounded(.up)), Int(rect.minY))).clamped(to: 0..<h) { for x in xs { marks[y * w + x] = false } }
            }
            // A straight line this long is an edge of something larger.
            for y in 0..<h {
                var start = 0
                for x in 0...w where x == w || !marks[y * w + x] { if x - start >= 64 { clear(CGRect(x: start, y: y, width: x - start, height: 1)) }; start = x + 1 }
            }
            for x in 0..<w {
                var start = 0
                for y in 0...h where y == h || !marks[y * w + x] { if y - start >= 64 { clear(CGRect(x: x, y: start, width: 1, height: y - start)) }; start = y + 1 }
            }
            for frame in frames {
                let corner = min(11, frame.width / 4, frame.height / 4), f = frame.insetBy(dx: -2, dy: -2)
                for side in [CGRect(x: f.minX, y: f.minY, width: f.width, height: 4), CGRect(x: f.minX, y: f.maxY - 4, width: f.width, height: 4),
                             CGRect(x: f.minX, y: f.minY, width: 4, height: f.height), CGRect(x: f.maxX - 4, y: f.minY, width: 4, height: f.height)] { clear(side) }
                for x in [frame.minX, frame.maxX - corner] { for y in [frame.minY, frame.maxY - corner] { clear(CGRect(x: x, y: y, width: corner, height: corner)) } }
            }
            for line in lines { clear(line.insetBy(dx: -1.5, dy: -2)) }
            for picture in pictures { clear(picture.insetBy(dx: -2, dy: -2)) }

            var found: [CGRect] = [], queue: [Int] = []
            for first in marks.indices where marks[first] {
                marks[first] = false
                queue = [first]
                var (x0, y0, x1, y1) = (first % w, first / w, first % w, first / w), next = 0
                while next < queue.count {
                    let x = queue[next] % w, y = queue[next] / w
                    next += 1
                    (x0, y0, x1, y1) = (min(x0, x), min(y0, y), max(x1, x), max(y1, y))
                    for v in max(y - 3, 0)...min(y + 3, h - 1) { for u in max(x - 3, 0)...min(x + 3, w - 1) where marks[v * w + u] {
                        marks[v * w + u] = false
                        queue.append(v * w + u)
                    } }
                }
                let box = CGRect(x: x0, y: y0, width: x1 - x0 + 1, height: y1 - y0 + 1)
                if max(box.width, box.height) >= 7, min(box.width, box.height) >= 4, box.width <= 64, box.height <= 64,
                   queue.count * 14 >= Int(box.width * box.height) { found.append(box) }
            }
            return found
        }

        /// White marks laid over the corners of a photo, such as a heart to save it: one even
        /// colour, and as far from the one side as from the other.
        func badges(on picture: CGRect) -> [CGRect] {
            guard picture.width >= 90, picture.height >= 90 else { return [] }
            return [picture.minX, picture.maxX - 60].flatMap { x in [picture.minY, picture.maxY - 60].compactMap { y in
                let (xs, ys) = pixels(CGRect(x: x, y: y, width: 60, height: 60)), w = xs.count, h = ys.count
                guard w > 40, h > 40 else { return nil }
                var white = [Bool](repeating: false, count: w * h)
                for v in 0..<h { for u in 0..<w { let c = color(xs.lowerBound + u, ys.lowerBound + v); white[v * w + u] = c.min() >= 250 } }
                var queue: [Int] = []
                for first in white.indices where white[first] {
                    white[first] = false
                    queue = [first]
                    var (x0, y0, x1, y1) = (w, h, 0, 0), next = 0
                    while next < queue.count {
                        let u = queue[next] % w, v = queue[next] / w
                        next += 1
                        (x0, y0, x1, y1) = (min(x0, u), min(y0, v), max(x1, u), max(y1, v))
                        for b in max(v - 1, 0)...min(v + 1, h - 1) { for a in max(u - 1, 0)...min(u + 1, w - 1) where white[b * w + a] {
                            white[b * w + a] = false
                            queue.append(b * w + a)
                        } }
                    }
                    let box = points(xs.lowerBound + x0..<xs.lowerBound + x1 + 1, ys.lowerBound + y0..<ys.lowerBound + y1 + 1)
                    let side = min(box.minX - picture.minX, picture.maxX - box.maxX), edge = min(box.minY - picture.minY, picture.maxY - box.maxY)
                    if min(box.width, box.height) >= 11, max(box.width, box.height) <= 34, isAlike(box.width, box.height, 0.7),
                       (3...24).contains(side), abs(side - edge) <= 5, queue.count * 12 >= (x1 - x0) * (y1 - y0) { return box }
                }
                return nil
            } }
        }

        /// Round buttons laid over the corners of a photo: a disc of one pale or dark colour.
        func buttons(on picture: CGRect) -> [CGRect] {
            guard picture.width >= 120, picture.height >= 80 else { return [] }
            return [picture.minX, picture.maxX - 72].flatMap { x in [picture.minY, picture.maxY - 72].compactMap { y in
                let (xs, ys) = pixels(CGRect(x: x, y: y, width: 72, height: 72)), w = xs.count, h = ys.count
                guard w > 60, h > 60, let (fill, share) = commonest(xs, ys, where: { $0.min() >= 205 || $0.max() <= 95 }), share > 0.04 else { return nil }
                var even = [Bool](repeating: false, count: w * h)
                for v in 0..<h { for u in 0..<w { even[v * w + u] = Self.apart(color(xs.lowerBound + u, ys.lowerBound + v), fill) <= 24 } }
                var queue: [Int] = []
                for first in even.indices where even[first] {
                    even[first] = false
                    queue = [first]
                    var (x0, y0, x1, y1) = (w, h, 0, 0), next = 0
                    while next < queue.count {
                        let at = queue[next], u = at % w, v = at / w
                        next += 1
                        (x0, y0, x1, y1) = (min(x0, u), min(y0, v), max(x1, u), max(y1, v))
                        for to in [u > 0 ? at - 1 : -1, u < w - 1 ? at + 1 : -1, at - w, at + w] where to >= 0 && to < w * h && even[to] {
                            even[to] = false
                            queue.append(to)
                        }
                    }
                    let box = points(xs.lowerBound + x0..<xs.lowerBound + x1 + 1, ys.lowerBound + y0..<ys.lowerBound + y1 + 1)
                    guard (22...56).contains(box.width), isAlike(box.width, box.height, 0.9) else { continue }
                    // All of it lies in the circle, and it fills most of that, but for the icon.
                    let r = CGFloat(x1 - x0 + 1) / 2, cx = CGFloat(x0) + r, cy = CGFloat(y0) + CGFloat(y1 - y0 + 1) / 2
                    let inside = queue.count { hypot(CGFloat($0 % w) + 0.5 - cx, CGFloat($0 / w) + 0.5 - cy) <= r + 1.5 }
                    if inside * 100 >= queue.count * 97, CGFloat(queue.count) >= .pi * r * r * 0.6 { return box }
                }
                return nil
            } }
        }

        /// Whole cards of which only the top is known, such as the photo in it: its two sides
        /// go on below that, down to where the card closes.
        func cards(below boxes: [ScreenBox]) -> [ScreenBox] {
            let tops = boxes.filter { ($0.kind == .picture || $0.kind == .surface) && $0.rect.width >= 120 && $0.rect.height >= 40
                && $0.rect.width <= CGFloat(width) / scale * 0.6 }.map(\.rect)
            let step = max(Int(scale), 1), near = 2 * step
            func isEdge(_ x: Int, _ y: Int) -> Bool {
                (max(x - near, 1)...min(x + near, width - 1)).contains { Self.apart(color($0, y), color($0 - 1, y)) >= 5 }
            }
            var found: [ScreenBox] = []
            for top in tops {
                let x0 = Int(top.minX * scale), x1 = Int(top.maxX * scale)
                var y = Int(top.maxY * scale) + 3 * step, blank = 0
                let start = y
                // The blank above a card has no sides of its own.
                let own = Array(stride(from: Int((top.minY + min(top.height / 4, 24)) * scale), to: Int(top.maxY * scale) - near, by: step))
                guard [x0, x1].allSatisfy({ x in own.count { isEdge(x, $0) } * 10 >= own.count * 7 }) else { continue }
                while y < height, blank <= 3 {
                    if isEdge(x0, y), isEdge(x1, y) { blank = 0 } else { blank += 1 }
                    y += step
                }
                y -= blank * step
                // Round corners leave the sides before the bottom is reached.
                guard CGFloat(y - start) >= 20 * scale, y < height - 2 * step else { continue }
                let middle = stride(from: x0 + (x1 - x0) / 4, to: x1 - (x1 - x0) / 4, by: step)
                let count = middle.reduce(0) { n, _ in n + 1 }
                guard let bottom = (y - near..<min(y + Int(36 * scale), height - 1)).first(where: { v in
                    middle.count { Self.apart(color($0, v), color($0, v + 1)) >= 3 } * 10 >= count * 8
                }) else { continue }
                let card = CGRect(x: top.minX, y: top.minY, width: top.width, height: CGFloat(bottom + 1) / scale - top.minY)
                guard card.height <= CGFloat(height) / scale * 0.95,
                      !(boxes + found).contains(where: { $0.kind == .surface && $0.rect.isClose(to: card, within: 5) }) else { continue }
                found.append(ScreenBox(card, .surface))
            }
            return found
        }

        /// Whether there is something between two words all the way, such as the stars of a
        /// rating, which the reader skips.
        func isFilled(between a: CGRect, and b: CGRect, widest: CGFloat) -> Bool {
            guard let paper = paper(a), case .plain = paper else { return false }
            let (_, ys) = pixels(a.intersection(CGRect(x: a.minX, y: b.minY, width: a.width, height: b.height)))
            guard !ys.isEmpty, let blank = gap(from: Int(a.maxX * scale), to: Int(b.minX * scale), ys, on: paper) else { return false }
            return CGFloat(blank.count) / scale <= widest
        }

        /// The widest blank between two places on a line, in pixels.
        func gap(from a: Int, to b: Int, _ ys: Range<Int>, on paper: Paper) -> Range<Int>? {
            var best: Range<Int>?, start: Int?
            for x in a...max(a, b) where x < width {
                if x < b, !hasInk(x: x, ys, on: paper) { start = start ?? x; continue }
                if let from = start, x - from > best?.count ?? 0 { best = from..<x }
                start = nil
            }
            return best
        }

        func points(_ x: Range<Int>, _ y: Range<Int>) -> CGRect {
            CGRect(x: CGFloat(x.lowerBound) / scale, y: CGFloat(y.lowerBound) / scale, width: CGFloat(x.count) / scale, height: CGFloat(y.count) / scale)
        }

        /// The words of one line moved to exactly where their ink is.
        func fitted(_ words: [CGRect]) -> (words: [CGRect], paper: Paper)? {
            guard let first = words.first else { return nil }
            let whole = words.dropFirst().reduce(first) { $0.union($1) }
            guard let paper = paper(whole) else { return nil }
            let (_, band) = pixels(whole)
            guard band.count > 6 else { return nil }
            // The middle of the band, so a line above or an underline does not count as a letter.
            let core = band.lowerBound + band.count / 9..<band.upperBound - band.count / 8
            let slack = max(Int(scale * 1.5), band.count / 7)
            func start(_ rect: CGRect) -> Int { min(max(Int(rect.minX * scale), 0), width - 1) }
            func end(_ rect: CGRect) -> Int { min(max(Int(rect.maxX * scale), 0), width - 1) }
            var edges: [Range<Int>] = []
            var from = start(first)
            // Out to the last ink, or in to the first.
            func settle(_ at: Int, by step: Int, reach: Int) -> Int {
                var last = at, x = at, blank = 0
                if hasInk(x: at, core, on: paper) || hasInk(x: min(max(at - step * slack, 0), width - 1), core, on: paper) {
                    while blank <= slack, abs(x - at) <= reach, x >= 0, x < width {
                        if hasInk(x: x, core, on: paper) { last = x; blank = 0 } else { blank += 1 }
                        x += step
                    }
                    // In a logo there is no blank to end at, and the reader's own guess has to do.
                    return abs(x - at) > reach ? at : last
                }
                while x > 0, x < width - 1, abs(x - at) < band.count * 3, !hasInk(x: x, core, on: paper) { x -= step }
                return x
            }
            from = settle(from, by: -1, reach: band.count)
            for (word, next) in zip(words, words.dropFirst()) {
                // With no blank between them the reader's own guess has to do.
                let gap = gap(from: Int(word.midX * scale), to: min(Int(next.midX * scale), width - 1), core, on: paper)
                    ?? end(word)..<max(end(word), start(next))
                edges.append(from..<max(gap.lowerBound, from + 1))
                from = max(gap.upperBound, from + 1)
            }
            let to = settle(end(words[words.count - 1]), by: 1, reach: band.count)
            edges.append(from..<max(to, from) + 1)
            let span = edges[0].lowerBound..<edges[edges.count - 1].upperBound
            // Up and down from the middle while there is ink, over the gap of an i or an accent.
            func reach(by step: Int) -> Int {
                let middle = (band.lowerBound + band.upperBound) / 2
                var last = middle, y = middle, blank = 0
                let most = band.count * 13 / 20, gap = max(2, band.count / 12)
                while blank <= gap, abs(y - middle) <= most, y >= 0, y < height {
                    if hasInk(y: y, span, on: paper) { last = y; blank = 0 } else { blank += 1 }
                    y += step
                }
                return last
            }
            var top = reach(by: -1), bottom = reach(by: 1) + 1
            // Over a photo a bright patch can look like more of the letters.
            if case .busy = paper {
                top = max(top, Int(words.map(\.minY).sorted()[words.count / 2] * scale))
                bottom = min(bottom, Int(words.map(\.maxY).sorted()[words.count / 2] * scale))
            }
            guard bottom - top >= band.count / 4 else { return nil }
            // The bar of a T reaches further out than its stem.
            var start = span.lowerBound, finish = span.upperBound
            let bar = band.count / 2
            while start > 0, span.lowerBound - start < bar, hasInk(x: start - 1, top..<bottom, on: paper) { start -= 1 }
            while finish < width, finish - span.upperBound < bar, hasInk(x: finish, top..<bottom, on: paper) { finish += 1 }
            if span.lowerBound - start == bar { start = span.lowerBound }
            if finish - span.upperBound == bar { finish = span.upperBound }
            edges[0] = start..<edges[0].upperBound
            edges[edges.count - 1] = edges[edges.count - 1].lowerBound..<finish
            return (edges.map { points($0, top..<bottom) }, paper)
        }
    }

    // MARK: Lines

    private static func lines(from words: [Word], walls: [CGRect], page: Page) -> [Line] {
        var lines: [Line] = []
        var rows: [(part: [Word], rects: [CGRect], paper: Page.Paper?, size: CGFloat)] = []
        for group in Dictionary(grouping: words, by: \.line).sorted(by: { $0.key < $1.key }).map(\.value) {
            let sorted = group.sorted { $0.rect.minX < $1.rect.minX }
            // A chip or a button holds its own words and no others.
            var parts: [[Word]] = []
            for word in sorted {
                if let last = parts.last?.last, !(parts.last?.count == 1 && last.shape.number && word.rect.minX - last.rect.maxX > 3),
                   home(of: last.rect, beside: word.rect, in: walls) == home(of: word.rect, beside: last.rect, in: walls) {
                    parts[parts.count - 1].append(word)
                } else {
                    parts.append([word])
                }
            }
            for part in parts {
                let size = part.map(\.rect.height).sorted()[part.count / 2]
                // A long line can lie a little aslant in the reader's eyes.
                let tops = part.map(\.rect.minY).sorted(), ends = part.map(\.rect.maxY).sorted()
                let top = tops[part.count / 2], tall = ends[part.count / 2] - top
                let seen = part.map { CGRect(x: $0.rect.minX, y: top, width: $0.rect.width, height: tall) }
                let fit = page.fitted(seen)
                rows.append((part, fit?.words ?? seen, fit?.paper, size))
            }
        }
        let cells = rows.compactMap { row in evenStep(zip(row.rects, row.part).map { ($0, $1.letters) }) }.sorted()
        let cell = cells.count >= 3 ? cells[cells.count / 2] : nil
        for (part, rects, paper, size) in rows {
            var at = 0
            let widest = widestGap(zip(rects, part).map { ($0, $1.letters) }, size: size, cell: cell)
            for piece in split(rects, widest: widest) {
                let shapes = part[at..<at + piece.count].map(\.shape), letters = part[at..<at + piece.count].reduce(0) { $0 + $1.letters }
                at += piece.count
                let inks = paper.map { paper in piece.compactMap { page.ink($0, on: paper) } } ?? []
                // The height of these words alone: a logo on the same line is taller.
                let piece = paper.map { page.snug(piece, on: $0) } ?? piece, height = union(piece).height
                let size = paper == nil ? size : min(size, height * 1.65)
                lines.append(Line(rect: union(piece), words: piece, shapes: shapes, inks: inks, size: size, letters: letters, gap: widest))
            }
        }
        lines = joined(lines, walls: walls, page: page)
        // A bullet or a number is a line of its own to the reader, and marks the one after it.
        for i in lines.indices {
            let line = lines[i].rect
            lines[i].marked = lines.contains { mark in
                mark.words.count == 1 && mark.rect.width <= line.height * 2 && abs(mark.rect.midY - line.midY) <= line.height * 0.4
                    && (line.height * 0.3...line.height * 2.5).contains(line.minX - mark.rect.maxX)
            } || lines[i].letters == 1 && lines.contains { next in
                // An icon read as a letter, before the line it belongs to.
                next.letters > 2 && abs(next.rect.midY - line.midY) <= line.height * 0.4 && (0...line.height * 1.5).contains(next.rect.minX - line.maxX)
            } || lines[i].shapes.first?.number == true || lines[i].words.count > 1 && lines[i].shapes.first?.symbol == true || page.isMarked(line)
        }
        return lines
    }

    /// The reader can break one line where the writing changes. Set no further apart than words,
    /// and on the same card, the pieces are one.
    private static func joined(_ lines: [Line], walls: [CGRect], page: Page) -> [Line] {
        let homes = lines.map { home(of: $0.rect, in: walls) }
        var rest = lines.indices.sorted { (lines[$0].rect.minX, $0) < (lines[$1].rect.minX, $1) }
        var whole: [Line] = []
        while let first = rest.first {
            rest.removeFirst()
            var line = lines[first]
            while let at = rest.firstIndex(where: { i in
                let next = lines[i], gap = next.rect.minX - line.rect.maxX, size = max(line.size, next.size)
                let widest = min(size * 0.45, max(line.gap, next.gap))
                return homes[i] == homes[first] && abs(next.rect.midY - line.rect.midY) <= size * 0.25 && gap > -size * 1.5
                    && (isAlike(line.size, next.size, 0.75) || next.rect.width < size)
                    && (gap <= widest || gap <= size * 8 && page.isFilled(between: line.rect, and: next.rect, widest: widest))
            }) {
                let next = lines[rest.remove(at: at)]
                line.rect = line.rect.union(next.rect)
                line.words += next.words
                line.shapes += next.shapes
                line.inks += next.inks
                line.letters += next.letters
            }
            whole.append(line)
        }
        return whole
    }

    /// The smallest card, chip or button a word is on.
    /// The tint behind a word of code in a sentence is not one: the next word follows right on.
    private static func home(of word: CGRect, beside next: CGRect? = nil, in walls: [CGRect]) -> CGRect? {
        let core = word.insetBy(dx: min(word.width * 0.2, 6), dy: word.height * 0.2)
        return walls.filter { wall in
            guard wall.height >= word.height * 0.8, wall.contains(core) else { return false }
            guard let next, wall.height <= word.height * 1.45, !wall.contains(next.insetBy(dx: next.width * 0.3, dy: next.height * 0.3)) else { return true }
            return max(next.minX - wall.maxX, wall.minX - next.maxX) > 5
        }.min { $0.width * $0.height < $1.width * $1.height }
    }

    /// From the start of each word to the start of the next, by how many letters and spaces that is.
    private static func steps(_ words: [(rect: CGRect, letters: Int)]) -> [CGFloat] {
        zip(words, words.dropFirst()).map { ($1.rect.minX - $0.rect.minX) / CGFloat($0.letters + 1) }
    }

    /// The room each letter and each space has in a line of a terminal or of code, where it is
    /// the same for all. A few words can come out even by chance.
    static func evenStep(_ words: [(rect: CGRect, letters: Int)]) -> CGFloat? {
        let steps = steps(words).sorted()
        guard steps.count >= 4 else { return nil }
        let middle = steps[steps.count / 2]
        return middle > 3 && steps.count { abs($0 - middle) <= middle * 0.05 } * 10 >= steps.count * 7 ? middle : nil
    }

    /// The widest blank there can be between two words of one line, by how wide the letters are
    /// and how close the closest two words stand. Fitted to 7000 blanks on 29 web pages: the
    /// links of a menu can stand only a little further apart than words do.
    /// `cell` is the room of one letter in the lines round it, where those are of a terminal.
    static func widestGap(_ words: [(rect: CGRect, letters: Int)], size: CGFloat, cell: CGFloat? = nil) -> CGFloat {
        let loose = size * 0.75, letters = words.reduce(0) { $0 + $1.letters }
        let long = words.filter { $0.letters >= 3 }.map { $0.rect.width / CGFloat($0.letters) }
        // One space of them leaves a blank of up to one and a half letters, two leave over two.
        let steps = steps(words)
        if let cell = evenStep(words) ?? cell.flatMap({ cell in steps.count { abs($0 - cell) <= cell * 0.07 } * 2 > steps.count ? cell : nil }) {
            return cell * 1.85
        }
        if long.count >= 2, let least = long.min(), let most = long.max(), most <= least * (long.count > 2 ? 1.1 : 1.06) {
            return max(min(size * 0.8, least * 1.9), 5.5)
        }
        guard letters >= 8 else { return max(loose, 5.5) }
        let letter = words.reduce(0) { $0 + $1.rect.width } / CGFloat(letters)
        let closest = zip(words, words.dropFirst()).map { $1.rect.minX - $0.rect.maxX }.filter { $0 > 2 }.min() ?? 0
        return max(min(loose, letter * 1.3, max(closest * 1.5, letter * 1.2)), 5.5)
    }

    /// A line is parted where the blank is wider than between words.
    static func split(_ words: [CGRect], widest: CGFloat) -> [[CGRect]] {
        guard let first = words.first else { return [] }
        return words.dropFirst().reduce(into: [[first]]) { parts, word in
            if word.minX - parts[parts.count - 1].last!.maxX > widest { parts.append([word]) } else { parts[parts.count - 1].append(word) }
        }
    }

    // MARK: Paragraphs

    /// Lines that go on into one another. A line of a paragraph ends where the next word no
    /// longer fits, so when it would have fitted the two are separate things.
    static func paragraphs(of lines: [Line], walls: [CGRect]) -> [[Line]] {
        let sorted = lines.sorted { ($0.rect.minY, $0.rect.minX) < ($1.rect.minY, $1.rect.minX) }
        var taken = Set<Int>()
        var found: [[Line]] = []
        for i in sorted.indices where !taken.contains(i) {
            var block = [sorted[i]]
            let home = home(of: sorted[i].rect, in: walls)
            var pitch: CGFloat?
            while true {
                let last = block[block.count - 1]
                let next = sorted.indices.first { j in
                    guard !taken.contains(j), j != i else { return false }
                    let line = sorted[j], step = line.rect.midY - last.rect.midY
                    return step > min(last.rect.height, line.rect.height) * 0.6 && follows(line, last, step: step, pitch: pitch, block: block)
                        && Reading.home(of: line.rect, in: walls) == home
                }
                guard let next else { break }
                pitch = pitch ?? sorted[next].rect.midY - last.rect.midY
                block.append(sorted[next])
                taken.insert(next)
            }
            taken.insert(i)
            // Judged again with all of it known: the widest line shows how much room there was.
            found += wrapped(block)
        }
        return found
    }

    private static func follows(_ line: Line, _ last: Line, step: CGFloat, pitch: CGFloat?, block: [Line]) -> Bool {
        let a = last.rect, b = line.rect, height = max(a.height, b.height)
        // Letters that reach up or down make a line of the same size up to a third taller.
        guard min(a.height, b.height) >= height * 0.6, isAlike(last.size, line.size, 0.74),
              isAlike(last.size, line.size, 0.87) || isAlike(last.letterWidth, line.letterWidth, 0.9) || pitch.map({ abs($0 - step) <= 1.5 }) == true,
              !line.marked, last.shapes.last?.cut != true, step <= max(last.size, line.size) * 1.75 else { return false }
        if let pitch, abs(step - pitch) > max(3.5, height * 0.22) { return false }
        let edge = block.count == 1 ? a.minX : block[1].rect.minX
        let centred = abs(a.midX - b.midX) <= 3 && block.allSatisfy { abs($0.rect.midX - b.midX) <= 3 }
        guard abs(b.minX - edge) <= 4 || centred || abs(a.maxX - b.maxX) <= 2 && block.count > 1 && abs(b.minX - a.minX) > 8 else { return false }
        // A sentence goes on in the colour it broke off in, or in the one most of it has.
        guard let end = last.inks.last, let start = line.inks.first, let most = last.ink, let next = line.ink else { return true }
        // Two lines of one colour each, and not the same one, are a title and what is below it.
        // A line that is all one link can still go on from the one before.
        let greys = [most, next].allSatisfy { $0.max() - $0.min() <= 24 }
        if last.isMostly(greys ? 0.8 : 1), line.isMostly(greys ? 0.8 : 1), Page.apart(most, next) > 26 { return false }
        return Page.apart(end, start) <= 60 || Page.apart(most, next) <= 60
    }

    private static func isAlike(_ a: CGFloat, _ b: CGFloat, _ share: CGFloat) -> Bool { min(a, b) >= max(a, b) * share }

    /// Whether a line starts something of its own: with a capital, after a line that neither
    /// ended a sentence nor is a title with capitals all through.
    private static func startsAnew(_ line: Line, after last: Line) -> Bool {
        let step = line.rect.midY - last.rect.midY, size = max(line.size, last.size)
        // A short line that starts with a figure, set well apart from another, is a fact of its own.
        if line.shapes.first?.digit == true, step > size * 1.42, max(line.words.count, last.words.count) <= 5 { return true }
        // Lines of a title are set close, the items of a list are not.
        guard line.shapes.first?.capital == true, last.shapes.last?.ends == false, step > size * 1.12 else { return false }
        let inner = (last.shapes.dropFirst() + line.shapes.dropFirst()).compactMap(\.capital)
        return inner.count { !$0 } * 2 > inner.count || last.words.count <= 2 || step > size * 1.42
    }

    private static func wrapped(_ block: [Line]) -> [[Line]] {
        guard block.count > 1 else { return [block] }
        let pairs = zip(block, block.dropFirst())
        if pairs.count(where: { startsAnew($1, after: $0) }) * 2 >= block.count - 1 + (block.count > 2 ? 1 : 0) { return block.map { [$0] } }
        // Prose has more than a word or two to a line. What has not is a list, unless it is set
        // as close as a title.
        let step = (block[block.count - 1].rect.midY - block[0].rect.midY) / CGFloat(block.count - 1)
        if block.count > 2, block.reduce(0, { $0 + $1.words.count }) * 10 <= block.count * 22, step > block.map(\.size).max()! * 1.12 { return block.map { [$0] } }
        let room = block.map(\.rect.width).max()!
        var parts: [[Line]] = [[block[0]]]
        for (last, line) in pairs {
            let first = line.words.first?.width ?? 0
            let space = last.rect.height * 0.3
            if last.rect.width + space + first <= room - 2 { parts.append([line]) } else { parts[parts.count - 1].append(line) }
        }
        // With most of them short it is a list, and the few that seem to run on do so by chance.
        if parts.count * 2 > block.count + 1 { return block.map { [$0] } }
        return parts
    }

    // MARK: Into the boxes

    private static func union(_ rects: [CGRect]) -> CGRect { rects.dropFirst().reduce(rects[0]) { $0.union($1) } }

    private static func merge(_ paragraphs: [[Line]], lines: [Line], icons: [CGRect], into boxes: [ScreenBox]) -> [ScreenBox] {
        let blocks = paragraphs.map { union($0.map(\.rect)) }
        let words = lines.flatMap(\.words)
        // What the gaps alone took for writing gives way, unless it holds no words, like an icon,
        // or one whole line with the icon before it.
        var kept = boxes.filter { box in
            guard box.isDetail else { return true }
            // Half in and half out of a button is no thing.
            if boxes.contains(where: { $0.kind == .surface && $0.rect.height <= 60 && $0.rect.intersects(box.rect) && !$0.rect.insetBy(dx: -2, dy: -2).contains(box.rect) && !box.rect.insetBy(dx: -2, dy: -2).contains($0.rect) }) { return false }
            let held = words.filter { $0.intersects(box.rect) }
            if held.isEmpty { return true }
            let inside = lines.filter { $0.rect.intersects(box.rect) }
            guard inside.count == 1, let line = inside.first, paragraphs.contains([line]) else { return false }
            let more = box.rect.width - line.rect.width
            return box.rect.insetBy(dx: -2, dy: -3).contains(line.rect) && more > line.rect.height * 0.7
                && more <= line.rect.height * 4 && box.rect.height <= line.rect.height * 2.2
        }
        // What holds no words is drawn: an icon, a logo, the picture of a product.
        kept = kept.map { box in
            guard box.isDetail, !words.contains(where: { $0.intersects(box.rect) }) else { return box }
            var drawn = box
            drawn.isWriting = false
            return drawn
        }
        // Several whole things it held, such as a title and the line below it, are a step out.
        kept += boxes.filter { $0.isDetail && $0.kind != .picture }.compactMap { box in
            let held = blocks.filter { $0.intersects(box.rect.insetBy(dx: 2, dy: 2)) }
            guard held.count > 1, held.allSatisfy(box.rect.insetBy(dx: -4, dy: -4).contains) else { return nil }
            return ScreenBox(box.rect, .group)
        }
        // The blanks alone can part a paragraph, or take half a list for a thing.
        kept.removeAll { box in
            box.kind == .group && blocks.contains { block in
                let shared = block.intersection(box.rect)
                return !shared.isNull && shared.width * shared.height > 60 && !box.rect.insetBy(dx: -4, dy: -4).contains(block)
            }
        }
        // The flat inside of a letter, or a strip that ends in the middle of a word, is no control.
        kept.removeAll { box in
            box.kind == .surface && box.rect.height <= 90 && words.contains { word in
                word.insetBy(dx: -1, dy: -1).contains(box.rect) && box.rect.width < word.width * 0.9
            }
        }
        let all = blocks + icons + kept.filter { $0.isDetail && $0.rect.height < 60 }.map(\.rect)
        for icon in icons where !kept.contains(where: { $0.kind == .surface && $0.rect.isClose(to: icon, within: 4) }) {
            kept.removeAll { $0.isDetail && $0.rect.isClose(to: icon, within: 5) }
            var unit = ScreenBox(icon, .content)
            unit.room = room(around: icon, among: all)
            unit.isWriting = false
            kept.append(unit)
        }
        func written(_ rect: CGRect) -> ScreenBox {
            var box = ScreenBox(rect, .content)
            box.isWriting = true
            return box
        }
        for (block, part) in zip(blocks, paragraphs) {
            if part.count > 1 { kept += part.map { written($0.rect) } }
            if part.count > 1 || part[0].words.count > 1 { kept += part.flatMap(\.words).map(written) }
            var unit = written(block)
            unit.room = room(around: block, among: all)
            // One sign alone is how an icon is read, and a letter or two can be one misread:
            // those go by their shape.
            if part.count == 1, part[0].words.count == 1 {
                unit.isWriting = part[0].shapes.first?.symbol == true ? false : part[0].letters > 2 ? true : nil
            }
            kept.append(unit)
        }
        return kept
    }

    /// A flat patch of a photo, such as a wall or a window, has straight edges and is still no
    /// button. A button has round corners or a word on it.
    static func withoutPatches(_ boxes: [ScreenBox], of pictures: [CGRect], words: [CGRect]) -> [ScreenBox] {
        boxes.filter { box in
            guard box.kind == .surface, (box.cornerRadius ?? 0) <= 2,
                  let photo = pictures.first(where: { $0.insetBy(dx: -3, dy: -3).contains(box.rect) }),
                  box.rect.width * box.rect.height * 4 < photo.width * photo.height else { return true }
            return words.contains { box.rect.contains(CGPoint(x: $0.midX, y: $0.midY)) }
        }
    }

    /// A picture with what is drawn right against it: the screen of a computer has the grain of
    /// a photo and its stand has none, and they are one thing. Only what adds to one side counts,
    /// and nothing that holds words.
    static func whole(_ boxes: [ScreenBox]) -> [ScreenBox] {
        var boxes = boxes
        for index in boxes.indices where boxes[index].kind == .picture {
            var picture = boxes[index].rect
            var parts: Set<Int> = []
            // The neck of a stand first, and then its foot.
            for _ in 0..<2 {
                for (other, box) in boxes.enumerated() where box.isDetail && box.isWriting == false && !parts.contains(other) {
                    let part = box.rect, joined = picture.union(part)
                    guard part.insetBy(dx: -3, dy: -3).intersects(picture), !picture.insetBy(dx: -2, dy: -2).contains(part),
                          part.width * part.height <= picture.width * picture.height * 0.6,
                          joined.width <= picture.width + 8 || joined.height <= picture.height + 8,
                          !boxes.contains(where: { $0.isWriting == true && $0.rect.intersects(joined) && !$0.rect.intersects(picture) }) else { continue }
                    picture = joined
                    parts.insert(other)
                }
            }
            guard !parts.isEmpty else { continue }
            boxes[index].rect = picture
            boxes[index].cornerRadius = nil
            boxes = boxes.enumerated().filter { !parts.contains($0.offset) }.map(\.element)
            return whole(boxes)
        }
        return boxes
    }

    /// Blank there is on every side of some writing, up to what it would get with nothing near.
    static func room(around block: CGRect, among all: [CGRect]) -> CGFloat {
        all.reduce(SmartSelect.air) { room, other in
            guard !block.insetBy(dx: -2, dy: -2).contains(other), !other.insetBy(dx: -2, dy: -2).contains(block) else { return room }
            let x = max(other.minX - block.maxX, block.minX - other.maxX), y = max(other.minY - block.maxY, block.minY - other.maxY)
            return min(room, max(x, y, 1) - 1 < room ? max(1, max(x, y) - 1) : room)
        }
    }
}
