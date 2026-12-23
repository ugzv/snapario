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
    /// Up to `restless` of it may change by itself while it stands still.
    func step(since earlier: ScrollFrame, expected: Int?, restless: Double = 0.12) -> ScrollStep {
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
        // Spread over the frame, and not in step with rows of the same height.
        let every = max(1, Double(found.count) / Double(Self.probes))
        let probes = stride(from: 0.0, to: Double(found.count), by: every).map { found[Int($0)] }

        let furthest = height - 48
        var values = [Int](repeating: .min, count: furthest * 2 + 1)
        var best = Int.min
        for shift in -furthest...furthest where shift != 0 {
            var matched = 0, missed = 0
            for (y, k) in probes {
                let from = y + shift
                // What came out from under a bar cannot be found, and is no argument against.
                guard from > first, from <= last else { continue }
                let at = from * blocks + k
                // The step to the row above has to be there too: a plain page has the right
                // tone almost everywhere.
                if abs(Int(new[y * blocks + k]) - Int(old[at])) < differs / 2,
                   abs(Int(new[(y - 1) * blocks + k]) - Int(old[at - blocks])) < differs / 2 { matched += 1 } else { missed += 1 }
            }
            // The further it went, the less there is to go by, and one table looks much like the next.
            let least = max(expected == nil ? 0.9 : 0, 0.55 + 0.45 * Double(abs(shift)) / Double(height))
            // A handful that fits far away is chance: half of what would still be in sight has to.
            let inSight = Double(probes.count) * max(0, 1 - Double(abs(shift)) / Double(last - first + 1))
            guard matched >= max(expected == nil ? 150 : 16, probes.count / 12, Int(inSight / 2)), Double(matched) >= Double(matched + missed) * least else { continue }
            // A miss weighs more than a match: a long move has fewer rows left to match, and lines
            // that are nearly alike miss only here and there.
            let value = matched * 2 - missed * 3
            values[shift + furthest] = value
            best = max(best, value)
        }
        guard best > .min else { return unexplained }
        let close = values.indices.filter { values[$0] != .min && Double(best - values[$0]) <= Double(abs(best)) * 0.03 }.map { $0 - furthest }
        guard let expected else { return close.count == 1 ? .moved(close[0]) : .lost }
        return close.min { (abs($0 - expected), abs($0)) < (abs($1 - expected), abs($1)) }.map { .moved($0) } ?? unexplained
    }
}
