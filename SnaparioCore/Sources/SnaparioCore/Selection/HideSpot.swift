import CoreGraphics
import Foundation

/// What Hide covers. Half a word or half a face is worse than nothing hidden, so it is always
/// something whole.
public enum HideSpot {
    /// What a click at `point` hides, in shares of the picture: a word or a line of writing, or
    /// else the whole button, icon or photo. The point and the boxes are measured in `size`.
    public static func area(at point: CGPoint, in boxes: [ScreenBox], size: CGSize, image: CGImage) -> CGRect? {
        var levels = SmartSelect.levels(at: point, in: boxes, window: nil)
        let picture = CGRect(origin: .zero, size: size)
        // The inside of a lens or a ring is part of that icon, not a button in it.
        while levels.count > 1, levels[0].kind == .surface, levels[1].isDetail, levels[1].isWriting != true,
              max(levels[1].rect.width, levels[1].rect.height) <= max(levels[0].rect.width, levels[0].rect.height) * 1.7 { levels.removeFirst() }
        guard let first = levels.first else { return nil }
        let pixels = CGSize(width: image.width, height: image.height)
        func part(_ index: Int) -> CGRect? {
            var target = levels[index]
            target.rect = SmartSelect.cut(index, of: levels).intersection(picture)
            return Marker.isPart(target, of: picture) ? target.rect.shares(of: size).scaled(to: pixels) : nil
        }
        func shape(_ index: Int) -> CGRect? {
            part(index).flatMap { ThingShape.find(near: $0, in: image) }?.rect.shares(of: pixels)
        }
        // What is not writing in a photo is the photo. A name or a tag on it is hidden alone.
        if first.isWriting != true, let photo = levels.lastIndex(where: { $0.kind == .picture }), let whole = part(photo) { return shape(photo) ?? whole.shares(of: pixels) }
        let meant = SmartSelect.likely(levels)
        guard first.isDetail else { return shape(meant) ?? part(meant)?.shares(of: pixels) }
        // The words on a button are hidden together, and it stays a button. In a paragraph a word
        // is alone.
        for (index, above) in levels.enumerated().dropFirst() where above.kind == .surface {
            let small = above.rect.height <= first.rect.height * 4.5 && above.rect.width <= above.rect.height * 8
            if small || index == meant, let button = shape(index) { return button }
        }
        var index = 0
        if first.isWriting != true {
            index = levels[meant].isDetail ? meant : 0
            // An icon can be in pieces.
            while index + 1 < levels.count, case let next = levels[index + 1], next.isDetail, next.isWriting != true,
                  max(next.rect.width, next.rect.height) <= 80, (0.6...1.7).contains(next.rect.width / next.rect.height) { index += 1 }
        }
        guard part(index) != nil else { return nil }
        // Without the air round it, which can reach past the edge of a small button.
        let tight = levels[index].rect.insetBy(dx: -1, dy: -1).intersection(picture).shares(of: size).scaled(to: pixels)
        if let tag = tag(round: tight, in: image) { return tag.shares(of: pixels) }
        // An icon can be read as a letter, such as a lens as a "Q", and large letters as a drawing.
        if levels[index].isWriting == true { return strokes(of: whole(tight, in: image), apart: false, in: image).shares(of: pixels) }
        let icon = strokes(of: tight, apart: true, in: image)
        let isInLine = levels.dropFirst(index + 1).contains { $0.isDetail && $0.rect.width > $0.rect.height * 4 && $0.rect.height < levels[index].rect.height * 2 }
        return (isInLine ? whole(icon, in: image) : icon).shares(of: pixels)
    }

    /// The small tag or chip some writing is on, found by going out from it over its own colour.
    private static func tag(round writing: CGRect, in image: CGImage) -> CGRect? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height), high = max(writing.height, 24)
        let area = writing.insetBy(dx: -high * 2, dy: -high * 1.6).integral.intersection(bounds)
        guard area.width <= 900, let crop = image.cropping(to: area), let rgba = crop.rgbaBytes(width: crop.width, height: crop.height) else { return nil }
        let width = crop.width, height = crop.height, inner = writing.offsetBy(dx: -area.minX, dy: -area.minY).integral
            .intersection(CGRect(x: 0, y: 0, width: width, height: height))
        var counts: [Int: Int] = [:], start: [Int: Int] = [:]
        for y in Int(inner.minY)..<Int(inner.maxY) {
            for x in Int(inner.minX)..<Int(inner.maxX) {
                let at = (y * width + x) * 4, key = Int(rgba[at] >> 3) << 10 | Int(rgba[at + 1] >> 3) << 5 | Int(rgba[at + 2] >> 3)
                counts[key, default: 0] += 1
                if start[key] == nil { start[key] = y * width + x }
            }
        }
        guard let common = counts.max(by: { ($0.value, $0.key) < ($1.value, $1.key) })?.key, let first = start[common] else { return nil }
        var seen = [Bool](repeating: false, count: width * height), todo = [first]
        var (left, right, top, bottom) = (width, 0, height, 0)
        seen[first] = true
        while let here = todo.popLast() {
            let x = here % width, y = here / width
            // It runs on past what was looked at: this is the page.
            guard x > 0, y > 0, x < width - 1, y < height - 1 else { return nil }
            (left, right, top, bottom) = (min(left, x), max(right, x), min(top, y), max(bottom, y))
            for next in [here - 1, here + 1, here - width, here + width] where !seen[next] {
                guard (0..<3).allSatisfy({ abs(Int(rgba[next * 4 + $0]) - Int(rgba[first * 4 + $0])) <= 6 }) else { continue }
                seen[next] = true
                todo.append(next)
            }
        }
        let found = CGRect(x: left, y: top, width: right - left + 1, height: bottom - top + 1).offsetBy(dx: area.minX, dy: area.minY)
        guard found.width >= found.height, found.contains(CGPoint(x: writing.midX, y: writing.midY)) else { return nil }
        return ThingShape.find(near: found, within: 5, in: image)?.rect
    }

    /// What a box drawn by hand hides, in shares of the picture. It reaches at least as far as it
    /// was drawn, unless there is only page between it and the button or card inside it.
    public static func area(drawn box: CGRect, in image: CGImage) -> CGRect {
        let pixels = CGSize(width: image.width, height: image.height), box = box.scaled(to: pixels)
        if let shape = ThingShape.find(near: box, in: image)?.rect, isPage(box, outside: shape, in: image) { return shape.shares(of: pixels) }
        return whole(box, in: image).shares(of: pixels)
    }

    /// Whether the part of `box` that is outside `shape` holds nothing, not even faint writing.
    private static func isPage(_ box: CGRect, outside shape: CGRect, in image: CGImage) -> Bool {
        let area = box.integral.intersection(CGRect(x: 0, y: 0, width: image.width, height: image.height))
        guard let crop = image.cropping(to: area), let rgba = crop.rgbaBytes(width: crop.width, height: crop.height) else { return false }
        let inside = shape.insetBy(dx: -1, dy: -1).offsetBy(dx: -area.minX, dy: -area.minY)
        func isOut(_ x: Int, _ y: Int) -> Bool { !inside.contains(CGPoint(x: CGFloat(x) + 0.5, y: CGFloat(y) + 0.5)) }
        func isStep(_ a: Int, _ b: Int) -> Bool { (0..<3).contains { abs(Int(rgba[a * 4 + $0]) - Int(rgba[b * 4 + $0])) > 4 } }
        for y in 0..<crop.height {
            for x in 0..<crop.width where isOut(x, y) {
                let at = y * crop.width + x
                if x > 0, isOut(x - 1, y), isStep(at, at - 1) { return false }
                if y > 0, isOut(x, y - 1), isStep(at, at - crop.width) { return false }
            }
        }
        return true
    }

    /// `rect` with the rest of every stroke it cuts through, and with `apart` also the pieces of an
    /// icon that lie beside each other.
    static func strokes(of rect: CGRect, apart: Bool, in image: CGImage) -> CGRect {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height), side = max(apart ? rect.width : 0, rect.height, 24)
        let area = rect.insetBy(dx: -side, dy: -side).integral.intersection(bounds)
        guard side <= 400, let crop = image.cropping(to: area), let rgba = crop.rgbaBytes(width: crop.width, height: crop.height) else { return rect }
        let width = crop.width, height = crop.height, start = rect.integral.intersection(bounds).offsetBy(dx: -area.minX, dy: -area.minY)
        // The page is what is round it. In a photo that is no one colour.
        let ring = start.insetBy(dx: -max(3, side / 4), dy: -max(3, side / 4)).integral.intersection(CGRect(x: 0, y: 0, width: width, height: height))
        var counts: [Int: (count: Int, at: Int)] = [:], total = 0
        for y in Int(ring.minY)..<Int(ring.maxY) {
            for x in Int(ring.minX)..<Int(ring.maxX) where !start.contains(CGPoint(x: x, y: y)) {
                let at = (y * width + x) * 4, key = Int(rgba[at] >> 3) << 10 | Int(rgba[at + 1] >> 3) << 5 | Int(rgba[at + 2] >> 3)
                counts[key] = ((counts[key]?.count ?? 0) + 1, at)
                total += 1
            }
        }
        guard let page = counts.max(by: { ($0.value.count, $0.key) < ($1.value.count, $1.key) })?.value, page.count * 2 > total else { return rect }
        var seen = [Bool](repeating: false, count: width * height), pieces: [CGRect] = []
        for from in 0..<width * height where !seen[from] {
            var todo = [from], (left, right, top, bottom) = (width, -1, height, -1)
            seen[from] = true
            while let here = todo.popLast() {
                guard (0..<3).contains(where: { abs(Int(rgba[here * 4 + $0]) - Int(rgba[page.at + $0])) > 24 }) else { continue }
                let x = here % width, y = here / width
                (left, right, top, bottom) = (min(left, x), max(right, x), min(top, y), max(bottom, y))
                for (u, v) in [(x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)] where u >= 0 && v >= 0 && u < width && v < height && !seen[v * width + u] {
                    seen[v * width + u] = true
                    todo.append(v * width + u)
                }
            }
            // What goes on past what was looked at is a line or a photo, not a piece of an icon.
            guard right >= left, left > 0, top > 0, right < width - 1, bottom < height - 1 else { continue }
            pieces.append(CGRect(x: left - 1, y: top - 1, width: right - left + 3, height: bottom - top + 3))
        }
        // Its label is further off than its pieces are from each other.
        let gap = apart ? max(2, start.width * 0.12, start.height * 0.12) : -1
        var found = start
        while let next = pieces.firstIndex(where: { $0.insetBy(dx: -gap, dy: -gap).intersects(found) }) { found = found.union(pieces.remove(at: next)) }
        return found.width <= start.width + side && found.height <= start.height + side ? found.offsetBy(dx: area.minX, dy: area.minY).union(rect) : rect
    }

    /// `rect` with the rest of every letter it cuts through. It never gets smaller. In
    /// pixels from the top left.
    static func whole(_ rect: CGRect, in image: CGImage) -> CGRect {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let start = rect.integral.intersection(bounds)
        guard start.width >= 4, start.height >= 4 else { return rect }
        let wide = min(max(start.height * 6, 60), 600), tall = min(max(start.height, 40), 200)
        let area = start.insetBy(dx: -wide, dy: -tall).intersection(bounds)
        guard let crop = image.cropping(to: area), let rgba = crop.rgbaBytes(width: crop.width, height: crop.height) else { return rect }
        let width = crop.width, height = crop.height
        var box = (left: Int(start.minX - area.minX), top: Int(start.minY - area.minY), right: Int(start.maxX - area.minX), bottom: Int(start.maxY - area.minY))
        // Behind letters there is one colour. In a photo there is nothing to go by.
        func key(_ at: Int) -> Int { Int(rgba[at] >> 3) << 10 | Int(rgba[at + 1] >> 3) << 5 | Int(rgba[at + 2] >> 3) }
        var counts: [Int: Int] = [:], sample: [Int: Int] = [:]
        // Half way up bold letters there is more ink than page, so it looks a little above and below.
        let look = max(0, box.top - min(12, (box.bottom - box.top) / 2))..<min(height, box.bottom + min(12, (box.bottom - box.top) / 2))
        for y in look { for x in box.left..<box.right { let at = (y * width + x) * 4, k = key(at); counts[k, default: 0] += 1; sample[k] = at } }
        guard let common = counts.max(by: { ($0.value, $0.key) < ($1.value, $1.key) }), common.value * 100 >= (box.right - box.left) * look.count * 45,
              let page = sample[common.key] else { return rect }
        func ink(_ x: Int, _ y: Int) -> Bool {
            let at = (y * width + x) * 4
            return (0..<3).contains { abs(Int(rgba[at + $0]) - Int(rgba[page + $0])) > 40 }
        }
        /// How many pixels of a column or row are not page.
        func count(_ at: Int, column: Bool) -> Int {
            column ? (box.top..<box.bottom).count { ink(at, $0) } : (box.left..<box.right).count { ink($0, at) }
        }
        for _ in 0..<3 {
            let before = box
            let inked = (box.top..<box.bottom).count { count($0, column: false) > 0 }
            // Letters of a word are this near each other. Words are further apart.
            let gap = max(1, inked * 26 / 100)
            for side in 0..<4 {
                let column = side < 2, forward = side % 2 == 1
                let edge = [box.left, box.right, box.top, box.bottom][side]
                let length = column ? box.bottom - box.top : box.right - box.left, end = column ? width : height
                let near = column ? gap : 1, step = forward ? 1 : -1
                /// The first line with ink on it from here on. A line full of it is the edge of
                /// something else.
                func next(from: Int, by step: Int) -> Int? {
                    for i in 0..<near {
                        let at = from + i * step
                        guard at >= 0, at < end else { return nil }
                        let found = count(at, column: column)
                        // A letter such as "I" is as tall as its word, and no taller.
                        let isLetter = column && [box.top - 3, box.bottom + 2].allSatisfy { $0 < 0 || $0 >= height || !ink(at, $0) }
                        if found * 10 > length * 9, !isLetter { return nil }
                        if found > 0 { return at }
                    }
                    return nil
                }
                let inside = forward ? edge - 1 : edge, outside = forward ? edge : edge - 1
                guard next(from: inside, by: -step) != nil, var last = next(from: outside, by: step) else { continue }
                while let more = next(from: last + step, by: step) { last = more }
                // What goes on to the end of what was looked at is a line, not a letter.
                guard last > 0, last < end - 1 else { continue }
                switch side {
                case 0: box.left = max(0, last - 1)
                case 1: box.right = min(width, last + 2)
                case 2: box.top = max(0, last - 1)
                default: box.bottom = min(height, last + 2)
                }
            }
            if box == before { break }
        }
        return CGRect(x: box.left, y: box.top, width: box.right - box.left, height: box.bottom - box.top)
            .offsetBy(dx: area.minX, dy: area.minY).union(rect)
    }
}
