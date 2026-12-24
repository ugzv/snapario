import CoreGraphics
import CoreVideo
import Foundation

/// One picture of a place on screen while what is in it scrolls, with what is needed to tell how
/// far it moved: the brightness of each short piece of each row.
public final class ScrollFrame: @unchecked Sendable {
    /// Pixels in one piece of a row.
    static let block = 16

    public let width: Int
    public let height: Int
    /// Blue, green, red and alpha for each pixel, row after row from the top. Not there in a `trace`.
    let pixels: UnsafeMutablePointer<UInt32>
    /// Pieces in a row.
    let blocks: Int
    /// The brightness of each piece, `blocks` to a row. White is `white`.
    let tones: UnsafeMutablePointer<UInt16>
    static let white = 8160

    private init(width: Int, height: Int, hasPixels: Bool = true) {
        self.width = width
        self.height = height
        blocks = (width + Self.block - 1) / Self.block
        pixels = .allocate(capacity: hasPixels ? width * height : 0)
        tones = .allocate(capacity: blocks * height)
    }

    deinit {
        pixels.deallocate()
        tones.deallocate()
    }

    /// A copy without its pixels, light enough to keep many of, to find a place again by.
    var trace: ScrollFrame {
        let copy = ScrollFrame(width: width, height: height, hasPixels: false)
        copy.tones.update(from: tones, count: blocks * height)
        return copy
    }

    /// A frame from the screen, copied out so the system gets its buffer back. Nil when it is not
    /// in 32-bit colour.
    public convenience init?(_ buffer: CVPixelBuffer) {
        guard CVPixelBufferGetPixelFormatType(buffer) == kCVPixelFormatType_32BGRA else { return nil }
        CVPixelBufferLockBaseAddress(buffer, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(buffer, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddress(buffer) else { return nil }
        self.init(width: CVPixelBufferGetWidth(buffer), height: CVPixelBufferGetHeight(buffer))
        let stride = CVPixelBufferGetBytesPerRow(buffer)
        for y in 0..<height { memcpy(pixels + y * width, base + y * stride, width * 4) }
        measure()
    }

    public convenience init?(_ image: CGImage, space: CGColorSpace) {
        self.init(width: image.width, height: image.height)
        memset(pixels, 0, width * height * 4)
        guard let canvas = CGContext(data: pixels, width: width, height: height, bitsPerComponent: 8, bytesPerRow: width * 4,
                                     space: space, bitmapInfo: Self.layout.rawValue) else { return nil }
        canvas.draw(image, in: CGRect(x: 0, y: 0, width: width, height: height))
        measure()
    }

    /// How the pixels are kept, which is how the screen hands them over.
    static let layout = CGBitmapInfo(rawValue: CGImageAlphaInfo.premultipliedFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)

    /// Every second pixel is enough to know a piece by, and takes half the time.
    private func measure() {
        for y in 0..<height {
            let row = pixels + y * width, out = tones + y * blocks
            for k in 0..<blocks {
                let start = k * Self.block, end = min(start + Self.block, width)
                var sum: UInt32 = 0, x = start
                while x < end {
                    let pixel = row[x]
                    sum &+= (pixel & 0xFF) &+ ((pixel >> 7) & 0x1FE) &+ ((pixel >> 16) & 0xFF)
                    x += 2
                }
                let count = UInt32((end - start + 1) / 2)
                out[k] = UInt16(count == 8 ? sum : sum * 8 / count)
            }
        }
    }
}

/// How one frame follows from another.
enum ScrollStep: Equatable {
    /// Nothing scrolled, though something may have changed.
    case still
    /// What is in it moved up by so many pixels, or down when below zero.
    case moved(Int)
    /// It changed in a way that no scrolling explains, or went further than the frame is high.
    case lost
}

extension ScrollFrame {
    /// A piece that differs by more than this is a different one.
    static let differs = 160
    /// Pieces looked for in the other frame. More would not make it surer.
    private static let probes = 700

    /// How far the content moved since `earlier`. Only what changed is looked for, so bars and
    /// side panels that stay put have no say. Content that repeats fits in several places, and
    /// then the one nearest to `expected` is taken. With nothing to expect, for a place that may
    /// be anywhere, only a sure and single fit counts.
    /// Up to `restless` of it may change by itself while it stands still. After `isLost`, a few words
    /// that fit may be others that look the same.
    func step(since earlier: ScrollFrame, expected: Int?, restless: Double = 0.12, isLost: Bool = false) -> ScrollStep {
        let step = step(since: earlier, expected: expected, restless: restless, isLost: isLost, isLoose: false)
        guard step == .lost, expected != nil, !isLost else { return step }
        return self.step(since: earlier, expected: expected, restless: restless, isLost: isLost, isLoose: true)
    }

    /// With `isLoose`, a piece may be a row off. While a page goes fast, browsers put each photo on the
    /// row nearest to it, so some go a row further than others.
    private func step(since earlier: ScrollFrame, expected: Int?, restless: Double, isLost: Bool, isLoose: Bool) -> ScrollStep {
        guard width == earlier.width, height == earlier.height, height > 64 else { return .lost }
        let old = earlier.tones, new = tones, blocks = blocks, differs = Self.differs
        // Only a piece that differs from the one above it says where it is.
        var changed = 0, first = height, last = 0
        var found: [(y: Int, k: Int)] = []
        for y in 1..<height {
            let row = y * blocks
            for k in 0..<blocks where abs(Int(new[row + k]) - Int(old[row + k])) > differs {
                changed += 1
                (first, last) = (min(first, y), y)
                if abs(Int(new[row + k]) - Int(new[row + k - blocks])) > differs { found.append((y, k)) }
            }
        }
        let share = Double(changed) / Double(height * blocks)
        let unexplained: ScrollStep = share > restless ? .lost : .still
        guard found.count >= 24 else { return unexplained }
        let probes = Self.spread(found)

        let furthest = height - 48
        var values = [Int](repeating: .min, count: furthest * 2 + 1), matches = [Int](repeating: 0, count: furthest * 2 + 1)
        var best = Int.min
        for shift in -furthest...furthest where shift != 0 {
            var matched = 0, missed = 0, bands = 0, band = -1, exact = 0
            for (y, k) in probes {
                let from = y + shift
                // What came out from under a bar cannot be found, and is no argument against.
                guard from > first, from <= last else { continue }
                let at = from * blocks + k
                // The step to the row above has to be there too: a plain page has the right
                // tone almost everywhere.
                let isExact = abs(Int(new[y * blocks + k]) - Int(old[at])) < differs / 2
                    && abs(Int(new[(y - 1) * blocks + k]) - Int(old[at - blocks])) < differs / 2
                if isExact { exact += 1 }
                if isExact || isLoose && (fits(earlier, y, k, shift - 1) || fits(earlier, y, k, shift + 1)) {
                    matched += 1
                    if y / Self.block != band { (bands, band) = (bands + 1, y / Self.block) }
                } else { missed += 1 }
            }
            matches[shift + furthest] = exact
            // The further it went, the less there is to go by, and one table looks much like the next.
            let least = max(expected == nil ? 0.9 : 0, 0.55 + 0.45 * Double(abs(shift)) / Double(height))
            // A handful that fits far away is chance: half of what would still be in sight has to, or
            // nearly all there is, in enough places, for what just came in may have the most in it.
            let inSight = max(0, 1 - Double(abs(shift)) / Double(last - first + 1))
            let isSpread = expected != nil && !isLost && matched > missed * 9 && bands >= max(4, Int(inSight * Double(height / Self.block / 8)))
            guard matched >= max(expected == nil ? 150 : 16, probes.count / 12, isSpread ? 0 : Int(inSight * Double(probes.count) / 2)), Double(matched) >= Double(matched + missed) * least else { continue }
            // A miss weighs more than a match: a long move has fewer rows left to match, and lines
            // that are nearly alike miss only here and there.
            let value = matched * 2 - missed * 3
            values[shift + furthest] = value
            best = max(best, value)
        }
        func parted(from near: Int?) -> Int? {
            pastWhatStuck(earlier, probes, first..<last, near.map { [$0] } ?? matches.indices.sorted { matches[$0] > matches[$1] }.prefix(6).map { $0 - furthest }, matches)
        }
        guard best > .min else {
            guard expected != nil, !isLoose, unexplained == .lost, let shift = parted(from: nil) else { return unexplained }
            return .moved(shift)
        }
        let close = values.indices.filter { values[$0] != .min && Double(best - values[$0]) <= Double(abs(best)) * 0.03 }.map { $0 - furthest }
        guard let expected else { return close.count == 1 ? .moved(close[0]) : .lost }
        if isLoose {
            // Most of it is on the right row.
            guard let shift = close.max(by: { matches[$0 + furthest] < matches[$1 + furthest] }),
                  !isWithin(earlier, probes.filter { p in (-1...1).contains { fits(earlier, p.y, p.k, shift + $0) } }) else { return .lost }
            return .moved(shift)
        }
        guard let shift = close.min(by: { (abs($0 - expected), abs($0)) < (abs($1 - expected), abs($1)) }) else { return unexplained }
        if isWithin(earlier, probes.filter { fits(earlier, $0.y, $0.k, shift) }) { return unexplained }
        return .moved(parted(from: shift) ?? shift)
    }

    /// How far the page went in a frame in which a header or a list at its side came to stick, or to
    /// go along again. Those went one of the `near` ways, less far than the page, and the two together
    /// explain nearly all there is.
    private func pastWhatStuck(_ earlier: ScrollFrame, _ probes: [(y: Int, k: Int)], _ changed: Range<Int>, _ near: [Int], _ matches: [Int]) -> Int? {
        let furthest = matches.count / 2
        for stuck in near where stuck != 0 {
            let rest = probes.filter { !fits(earlier, $0.y, $0.k, stuck) }
            // What sticks has a good part of it. The page may have only a few lines.
            let least = max(20, probes.count / 14)
            guard rest.count >= least, rest.count * 6 < probes.count * 5 else { continue }
            let further = (abs(stuck) + 3..<max(abs(stuck) + 3, furthest)).map { stuck > 0 ? $0 : -$0 }.filter { matches[$0 + furthest] >= least }
            var best = (matched: 0, shift: 0)
            for shift in further {
                let seen = rest.filter { $0.y + shift > changed.lowerBound && $0.y + shift <= changed.upperBound }
                let matched = seen.count { fits(earlier, $0.y, $0.k, shift) }
                // A line may have come out from under the header.
                if matched * 4 >= seen.count * 3, matched >= least, matched > best.matched { best = (matched, shift) }
            }
            if best.matched > 0 { return best.shift }
        }
        return nil
    }

    /// Some of these pieces, as evenly down the frame as they can be: a photo has so many that the
    /// words beside it would have no say.
    private static func spread(_ found: [(y: Int, k: Int)]) -> [(y: Int, k: Int)] {
        guard found.count > probes else { return found }
        var bands: [ArraySlice<(y: Int, k: Int)>] = [], start = 0
        for i in 1...found.count where i == found.count || found[i].y / block != found[start].y / block {
            bands.append(found[start..<i])
            start = i
        }
        // What a band with little in it does not use goes to the others.
        var room = probes, most = 0
        for (i, count) in bands.map(\.count).sorted().enumerated() {
            most = max(1, room / (bands.count - i))
            if count > most { break }
            room -= count
        }
        // Not in step with rows of the same height, or every line would be known by the same words.
        var next = 0.0
        return bands.flatMap { band in
            let every = max(1, Double(band.count) / (Double(most) - 0.38)), count = Double(band.count)
            let taken = stride(from: next, to: count, by: every).map { band[band.startIndex + Int($0)] }
            next = max(0, next + Double(taken.count) * every - count)
            return taken
        }
    }

    /// Whether a piece was `shift` rows further down in the other frame, with the step to the row above.
    func fits(_ earlier: ScrollFrame, _ y: Int, _ k: Int, _ shift: Int) -> Bool {
        let at = (y + shift) * blocks + k, here = y * blocks + k
        guard y > 0, y + shift > 0, y + shift < height else { return false }
        return abs(Int(tones[here]) - Int(earlier.tones[at])) < Self.differs / 2
            && abs(Int(tones[here - blocks]) - Int(earlier.tones[at - blocks])) < Self.differs / 2
    }

    /// Whether what moved is only something on the page, such as a line of news that changes by
    /// itself: a low thing, with the page above or below it standing still.
    private func isWithin(_ earlier: ScrollFrame, _ moved: [(y: Int, k: Int)]) -> Bool {
        guard let top = moved.first?.y, let bottom = moved.last?.y, (bottom - top) * 3 < height,
              let left = moved.map(\.k).min(), let right = moved.map(\.k).max() else { return false }
        let bands = height / Self.block
        // More of it than a bar at the top or the bottom.
        let still = (0..<bands).count { band in
            (max(1, band * Self.block)..<(band + 1) * Self.block).contains { y in
                !(top...bottom).contains(y) && (left...right).contains { k in
                    abs(Int(tones[y * blocks + k]) - Int(tones[(y - 1) * blocks + k])) > Self.differs && fits(earlier, y, k, 0)
                }
            }
        }
        return still * 4 > bands
    }
}
