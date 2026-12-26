import CoreImage.CIFilterBuiltins
import os
import SnaparioCore
import SwiftUI
import Vision

/// What a click with Vanish on would hide: a word, a button, an icon, or a thing in a photo. Used
/// while capturing and in the editor.
final class HideAim {
    struct Thing: Equatable {
        /// In shares of the picture.
        var spot: HideSpot.Spot
        /// The outline of a thing in a photo: clear where it is not. It fills the spot.
        var mask: CGImage?
        /// Drawn by hand, and not found.
        var drawn = false

        static func == (a: Self, b: Self) -> Bool { a.spot == b.spot && a.mask === b.mask && a.drawn == b.drawn }
    }

    /// Gets what Vanish needs ready while the hand is on its way.
    static func warmUp() {
        ErasePainter.warmUp()
        if #available(macOS 27, *) { PointedAt.warmUp() }
    }

    /// Told when a photo was looked at, so what is pointed at can be asked again.
    var onFound: (() -> Void)?
    /// The picture to look in.
    var image: CGImage? { didSet { forget() } }
    private var spots: [[CGRect]: HideSpot.Spot?] = [:]
    /// The things made out so far, and where there was none, in steps across the picture.
    private var things: [Thing] = []
    private var bare: Set<SIMD2<Int>> = []
    private var looking: (cell: SIMD2<Int>, task: Task<Void, Never>)?

    /// Also when the boxes changed.
    func forget() {
        looking?.task.cancel()
        (spots, things, bare, looking) = ([:], [], [], nil)
    }

    /// The thing at `point`, which is measured in `size` as the boxes are. While a photo is still
    /// being looked at there is none, and `onFound` tells when to ask again. A click asks for it
    /// `now`: what it hides may be sent the moment after.
    func thing(at point: CGPoint, in boxes: [ScreenBox], size: CGSize, now: Bool = false) -> Thing? {
        guard let image else { return nil }
        let under = SmartSelect.levels(at: point, in: boxes, window: nil).map(\.rect), share = point.shares(of: size)
        if spots.count > 400 { spots = [:] }
        let spot = spots[under] ?? HideSpot.spot(at: point, in: boxes, size: size, image: image)
        spots[under] = spot
        if let spot, spot.photo == nil { return Thing(spot: spot) }
        if let known = things.last(where: { $0.contains(share) }) { return known }
        let cell = SIMD2(Int(share.x * 60), Int(share.y * 60)), photo = spot?.photo ?? CGRect(x: 0, y: 0, width: 1, height: 1)
        if bare.contains(cell) { return spot.map { Thing(spot: $0) } }
        if now {
            looking?.task.cancel()
            looking = nil
            let found = Self.objectNow(at: share, in: photo, of: image)
            learn(found, at: cell)
            return found ?? spot.map { Thing(spot: $0) }
        }
        if looking?.cell != cell {
            looking?.task.cancel()
            looking = (cell, Task {
                // A hand that is only passing over asks for nothing.
                try? await Task.sleep(for: .milliseconds(40))
                guard !Task.isCancelled else { return }
                let found = await Task.detached(priority: .userInitiated) { await Self.object(at: share, in: photo, of: image) }.value
                guard !Task.isCancelled else { return }
                looking = nil
                learn(found, at: cell)
                onFound?()
            })
        }
        return nil
    }

    private func learn(_ thing: Thing?, at cell: SIMD2<Int>) {
        if let thing { things.append(thing) } else { bare.insert(cell) }
    }

    /// The object at a point of a photo.
    nonisolated private static func object(at share: CGPoint, in photo: CGRect, of image: CGImage) async -> Thing? {
        guard !isEmpty(at: share, of: image) else { return nil }
        if #available(macOS 27, *), let found = await PointedAt.object(at: share, in: photo, of: image) { return found }
        return standingOut(at: share, in: photo, of: image)
    }

    /// The same for a click, which cannot wait long.
    private static func objectNow(at share: CGPoint, in photo: CGRect, of image: CGImage) -> Thing? {
        guard !isEmpty(at: share, of: image) else { return nil }
        if #available(macOS 27, *) {
            let answer = OSAllocatedUnfairLock<(done: Bool, thing: Thing?)>(uncheckedState: (false, nil)), until = Date.now + 0.5
            Task.detached(priority: .userInitiated) {
                let found = await PointedAt.object(at: share, in: photo, of: image)
                answer.withLockUnchecked { $0 = (true, found) }
            }
            // Vision finishes on the main queue, so that has to go on meanwhile. Clicks and keys wait.
            while !answer.withLockUnchecked({ $0.done }), .now < until { CFRunLoopRunInMode(.defaultMode, 0.005, true) }
            if let found = answer.withLockUnchecked({ $0.thing }) { return found }
        }
        return standingOut(at: share, in: photo, of: image)
    }

    /// On an empty page there is nothing to look for.
    nonisolated private static func isEmpty(at share: CGPoint, of image: CGImage) -> Bool {
        let pixels = CGSize(width: image.width, height: image.height), point = share.scaled(to: pixels)
        let near = max(pixels.width, pixels.height) / 40, here = CGRect(x: point.x, y: point.y, width: 0, height: 0).insetBy(dx: -near, dy: -near)
        guard let patch = image.cropping(to: here.integral)?.rgbaBytes(width: 16, height: 16) else { return true }
        return !(0..<3).contains { channel in let of = stride(from: channel, to: patch.count, by: 4).map { patch[$0] }; return of.max()! - of.min()! > 4 }
    }

    /// Of the things that stand out in a photo, the one at a point: the only way before macOS 27, and
    /// where `PointedAt` is not sure. Seen whole, a photo has one or two of them. Seen closer, round
    /// the point, there are the lamp and the cup too.
    nonisolated private static func standingOut(at share: CGPoint, in photo: CGRect, of image: CGImage) -> Thing? {
        let pixels = CGSize(width: image.width, height: image.height), point = share.scaled(to: pixels)
        let photo = photo.scaled(to: pixels).integral.intersection(CGRect(origin: .zero, size: pixels)), long = max(photo.width, photo.height)
        for part in [1, 0.75, 0.5, 0.35, 0.27, 0.2, 0.15] where long * part >= 90 {
            let side = long * part
            guard let found = whole(at: point, in: part == 1 ? photo : CGRect(x: point.x - side / 2, y: point.y - side / 2, width: side, height: side), of: photo, image) else { continue }
            // From close by it can be a guess, or miss some of the thing. Looked at squarely it has to
            // be there again: no outline is better than half of one.
            var best = found
            if part != 1 {
                let more = max(found.rect.width, found.rect.height) * 0.25, both = { (a: CGRect, b: CGRect) in a.intersection(b).width * a.intersection(b).height }
                guard let again = whole(at: point, in: found.rect.insetBy(dx: -more, dy: -more), of: photo, image),
                      both(again.rect, found.rect) > both(found.rect, found.rect) * 0.85, both(again.rect, again.rect) < both(found.rect, found.rect) * 2.5 else { continue }
                best = again
            }
            return Thing(spot: HideSpot.Spot(best.rect.shares(of: pixels)), mask: best.mask)
        }
        return nil
    }

    /// The whole object at a point, seen in `area` and as far beyond it as it goes.
    nonisolated private static func whole(at point: CGPoint, in area: CGRect, of photo: CGRect, _ image: CGImage) -> (rect: CGRect, mask: CGImage)? {
        let step = max(area.width, area.height) / 2
        var area = area
        for _ in 0..<3 {
            area = area.intersection(photo).integral
            guard let crop = image.cropping(to: area) else { return nil }
            let request = VNGenerateForegroundInstanceMaskRequest()
            guard (try? VNImageRequestHandler(cgImage: crop).perform([request])) != nil, let seen = request.results?.first?.instanceMask,
                  let (box, mask) = piece(of: seen, at: CGPoint(x: (point.x - area.minX) / area.width, y: (point.y - area.minY) / area.height)) else { return nil }
            let rect = box.scaled(to: area.size).offsetBy(dx: area.minX, dy: area.minY)
            // Where it goes on past what was looked at, there is more of it to see. The edge of the
            // photo is its end.
            var wider = area
            if rect.minX - area.minX < 2, area.minX - photo.minX > 2 { wider = wider.union(area.offsetBy(dx: -step, dy: 0)) }
            if area.maxX - rect.maxX < 2, photo.maxX - area.maxX > 2 { wider = wider.union(area.offsetBy(dx: step, dy: 0)) }
            if rect.minY - area.minY < 2, area.minY - photo.minY > 2 { wider = wider.union(area.offsetBy(dx: 0, dy: -step)) }
            if area.maxY - rect.maxY < 2, photo.maxY - area.maxY > 2 { wider = wider.union(area.offsetBy(dx: 0, dy: step)) }
            if wider == area { return min(rect.width, rect.height) >= 8 && rect.width * rect.height < photo.width * photo.height * 0.7 ? (rect, mask) : nil }
            area = wider
        }
        return nil
    }

    /// The instance at a point, in shares: its box and its shape. Every instance is a number above zero.
    nonisolated private static func piece(of mask: CVPixelBuffer, at share: CGPoint) -> (CGRect, CGImage)? {
        CVPixelBufferLockBaseAddress(mask, .readOnly)
        defer { CVPixelBufferUnlockBaseAddress(mask, .readOnly) }
        guard let base = CVPixelBufferGetBaseAddress(mask)?.assumingMemoryBound(to: UInt8.self) else { return nil }
        let width = CVPixelBufferGetWidth(mask), height = CVPixelBufferGetHeight(mask), row = CVPixelBufferGetBytesPerRow(mask)
        let number = base[min(height - 1, max(0, Int(share.y * CGFloat(height)))) * row + min(width - 1, max(0, Int(share.x * CGFloat(width))))]
        guard number != 0 else { return nil }
        var (left, top, right, bottom) = (width, height, 0, 0)
        for y in 0..<height {
            for x in 0..<width where base[y * row + x] == number { (left, top, right, bottom) = (min(left, x), min(top, y), max(right, x + 1), max(bottom, y + 1)) }
        }
        // Its soft edge and a little of its shadow go with it.
        let more = max(2, max(right - left, bottom - top) / 40)
        (left, top, right, bottom) = (max(0, left - more), max(0, top - more), min(width, right + more), min(height, bottom + more))
        guard let canvas = CGContext.rgba(right - left, bottom - top), let out = canvas.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        for y in top..<bottom {
            for x in left..<right where base[y * row + x] == number {
                let at = (y - top) * canvas.bytesPerRow + (x - left) * 4
                for channel in 0..<4 { out[at + channel] = 255 }
            }
        }
        let box = CGRect(x: left, y: top, width: right - left, height: bottom - top).shares(of: CGSize(width: width, height: height))
        return canvas.makeImage().map { (box, $0) }
    }
}

/// Asks Apple's network for the thing at one point of a photo. macOS keeps it apart from the system:
/// it is fetched from Apple the first time Vanish is used, about 55 MB, and runs on this Mac.
@available(macOS 27, *)
nonisolated private enum PointedAt {
    /// Below this it often has half a thing, or a stretch of wall.
    private static let sure: Float = 0.7
    private static let state = OSAllocatedUnfairLock(initialState: (ready: false, asked: false))

    static func warmUp() {
        guard state.withLock({ now in defer { now.asked = true }; return !now.asked }) else { return }
        Task.detached(priority: .utility) {
            let request = GenerateIterativeSegmentationRequest(seedPoint: NormalizedPoint(x: 0.5, y: 0.5))
            do {
                if await request.assetStatus != .ready { try await request.downloadAssets() }
                // The first one takes seconds, and should not be the user's.
                request.qualityLevel = .balanced
                if let blank = CGContext.rgba(64, 64)?.makeImage() { _ = try? await request.perform(on: blank) }
                state.withLock { $0.ready = true }
            } catch {
                // Such as without a connection: the next time Vanish is on.
                state.withLock { $0.asked = false }
            }
        }
    }

    static func object(at share: CGPoint, in photo: CGRect, of image: CGImage) async -> HideAim.Thing? {
        let pixels = CGSize(width: image.width, height: image.height), point = share.scaled(to: pixels)
        let photo = photo.scaled(to: pixels).integral.intersection(CGRect(origin: .zero, size: pixels))
        guard state.withLock({ $0.ready }), photo.contains(point), var seen = await look(at: point, in: photo, of: image) else { return nil }
        if seen.sure < sure {
            // Something small. From closer by it may be plain.
            let more = max(seen.rect.width, seen.rect.height) * 0.75
            guard let again = await look(at: point, in: seen.rect.insetBy(dx: -more, dy: -more).integral.intersection(photo), of: image), again.sure >= sure else { return nil }
            seen = again
        }
        guard min(seen.rect.width, seen.rect.height) >= 8, seen.rect.width * seen.rect.height < photo.width * photo.height * 0.7 else { return nil }
        return HideAim.Thing(spot: HideSpot.Spot(seen.rect.shares(of: pixels)), mask: seen.mask)
    }

    private static func look(at point: CGPoint, in area: CGRect, of image: CGImage) async -> (rect: CGRect, mask: CGImage, sure: Float)? {
        guard let crop = image.cropping(to: area) else { return nil }
        let request = GenerateIterativeSegmentationRequest(seedPoint: NormalizedPoint(x: (point.x - area.minX) / area.width, y: 1 - (point.y - area.minY) / area.height))
        request.qualityLevel = .balanced
        guard let seen = try? await request.perform(on: crop), let (box, mask) = (try? seen.cgImage).flatMap({ shape($0, of: crop) }) else { return nil }
        return (box.scaled(to: area.size).offsetBy(dx: area.minX, dy: area.minY), mask, seen.confidence)
    }

    /// Where the white of a picture is, in shares of it, and the same as an outline that is clear elsewhere.
    private static func shape(_ white: CGImage, of photo: CGImage) -> (CGRect, CGImage)? {
        let width = white.width, height = white.height, whole = CGRect(x: 0, y: 0, width: width, height: height)
        guard let bytes = white.rgbaBytes(width: width, height: height) else { return nil }
        let thing = pieces(of: (0..<width * height).map { bytes[$0 * 4] > 127 }, width)
        guard let left = thing.indices.lazy.filter({ thing[$0] }).map({ $0 % width }).min(), let right = thing.indices.lazy.filter({ thing[$0] }).map({ $0 % width }).max(),
              let top = thing.firstIndex(of: true), let bottom = thing.lastIndex(of: true) else { return nil }
        // Its soft edge goes with it, and the edge has room to move.
        let long = max(right - left, bottom / width - top / width) + 1, more = CGFloat(max(3, long / 40))
        let box = CGRect(x: left, y: top / width, width: right - left + 1, height: bottom / width - top / width + 1).insetBy(dx: -more, dy: -more).intersection(whole)
        guard let coarse = CGContext.rgba(width, height), let out = coarse.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        for at in thing.indices { for c in 0..<4 { out[at / width * coarse.bytesPerRow + at % width * 4 + c] = c == 3 || thing[at] ? 255 : 0 } }
        guard let clean = coarse.makeImage()?.cropping(to: box), let under = photo.cropping(to: box.shares(of: whole.size).scaled(to: CGSize(width: photo.width, height: photo.height)).integral),
              let mask = fitted(clean, to: under, cell: min(CGFloat(max(width, height)) / 256, CGFloat(long) / 16)) else { return nil }
        return (box.shares(of: whole.size), mask)
    }

    /// The network sees the photo small, in some 256 cells across, so its edges waver by one. They
    /// are drawn to those in the photo and smoothed.
    private static func fitted(_ mask: CGImage, to photo: CGImage, cell: CGFloat) -> CGImage? {
        let scale = min(1, 800 / CGFloat(max(photo.width, photo.height)))
        let guide = CIImage(cgImage: photo).transformed(by: CGAffineTransform(scaleX: scale, y: scale)), size = guide.extent.integral
        let fit = CGAffineTransform(scaleX: size.width / CGFloat(mask.width), y: size.height / CGFloat(mask.height)), cell = max(1.5, cell * fit.a)
        let drawn = CIImage(cgImage: mask).transformed(by: fit).clampedToExtent().cropped(to: size)
            .applyingFilter("CIGuidedFilter", parameters: ["inputGuideImage": guide, "inputRadius": cell * 1.2, "inputEpsilon": 0.0004])
        let smooth = drawn.clampedToExtent().applyingGaussianBlur(sigma: cell * 0.7).cropped(to: size)
        // Sharp again after the blur, and as clear as it is dark.
        let sharp = CIFilter.colorMatrix(), steep: CGFloat = 5
        sharp.inputImage = smooth
        (sharp.rVector, sharp.gVector, sharp.bVector) = (CIVector(x: 0), CIVector(x: 0), CIVector(x: 0))
        (sharp.aVector, sharp.biasVector) = (CIVector(x: steep, y: 0, z: 0, w: 0), CIVector(x: 1, y: 1, z: 1, w: -steep * 0.42))
        guard let made = sharp.outputImage?.applyingFilter("CIColorClamp") else { return nil }
        return context.createCGImage(made, from: size, format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB))
    }

    private static let context = CIContext(options: [.workingColorSpace: NSNull(), .cacheIntermediates: false])

    /// Without the specks beside it and the pinholes in it.
    private static func pieces(of mask: [Bool], _ width: Int) -> [Bool] {
        var mask = mask
        for white in [true, false] {
            var seen = mask.map { $0 != white }, parts: [[Int]] = []
            for start in mask.indices where !seen[start] {
                var part = [start], next = 0
                seen[start] = true
                while next < part.count {
                    let at = part[next], x = at % width
                    next += 1
                    for near in [x > 0 ? at - 1 : -1, x < width - 1 ? at + 1 : -1, at - width, at + width] where near >= 0 && near < mask.count && !seen[near] {
                        seen[near] = true
                        part.append(near)
                    }
                }
                parts.append(part)
            }
            let least = (white ? parts.map(\.count).max() ?? 0 : mask.count { $0 }) / (white ? 25 : 300)
            for part in parts where part.count < least { for at in part { mask[at] = !white } }
        }
        return mask
    }
}

private extension HideAim.Thing {
    /// Whether a point of the picture is on it, or in the holes and narrow gaps of its outline.
    func contains(_ share: CGPoint) -> Bool {
        guard spot.rect.contains(share), let mask else { return false }
        let x = Int((share.x - spot.rect.minX) / spot.rect.width * CGFloat(mask.width)), y = Int((share.y - spot.rect.minY) / spot.rect.height * CGFloat(mask.height))
        guard let near = mask.cropping(to: CGRect(x: x - 2, y: y - 2, width: 5, height: 5)), let bytes = near.rgbaBytes(width: 1, height: 1) else { return false }
        return bytes[3] > 60
    }
}

/// Shows what would be hidden, in its own shape, over a picture that is `size` on screen.
struct HideOutline: View {
    let thing: HideAim.Thing
    let size: CGSize
    @Environment(\.accessibilityReduceMotion) private var calm

    var body: some View {
        // Writing gets a little air, so the line does not touch its letters.
        let drawn = thing.drawn, air: CGFloat = drawn || thing.mask != nil ? 0 : thing.spot.corner == nil ? 2 : 1
        let rect = thing.spot.rect.scaled(to: size).insetBy(dx: -air, dy: -air)
        Group {
            if let mask = thing.mask {
                Image(decorative: mask, scale: 1).resizable().renderingMode(.template).foregroundStyle(Brand.orange.opacity(0.26))
                    .background { rim(mask) }
                    .transition(.opacity)
            } else {
                RoundedRectangle(cornerRadius: drawn ? 4 : thing.spot.corner.map { $0 * size.width + air } ?? 4)
                    .fill(Brand.orange.opacity(drawn ? 0.22 : 0.14))
                    .strokeBorder(Brand.orange, lineWidth: 1.5)
                    .shadow(color: Brand.orange.opacity(drawn ? 0 : 0.45), radius: 4)
            }
        }
        .frame(width: rect.width, height: rect.height)
        .offset(x: rect.minX, y: rect.minY)
        .animation(calm || drawn ? nil : .snappy(duration: 0.16), value: thing)
        .allowsHitTesting(false)
    }

    private func rim(_ mask: CGImage) -> some View {
        Canvas { context, room in
            context.addFilter(.shadow(color: Brand.orange.opacity(0.6), radius: 4))
            Self.rim(mask, wide: 1.75, with: .color(Brand.orange), in: context, CGRect(origin: .zero, size: room).insetBy(dx: 6, dy: 6))
        }
        .padding(-6)
    }

    /// A line round a shape that fills `rect`: the shape moved a little every way, without the
    /// shape itself.
    static func rim(_ mask: CGImage, wide: CGFloat, with color: GraphicsContext.Shading, in context: GraphicsContext, _ rect: CGRect) {
        let image = Image(decorative: mask, scale: 1), room = Path(rect.insetBy(dx: -wide - 2, dy: -wide - 2))
        context.drawLayer { line in
            for step in 0..<12 {
                let angle = Double(step) * .pi / 6
                line.draw(image, in: rect.offsetBy(dx: cos(angle) * wide, dy: sin(angle) * wide))
            }
            line.blendMode = .sourceIn
            line.fill(room, with: color)
            line.blendMode = .destinationOut
            line.draw(image, in: rect)
        }
    }
}
