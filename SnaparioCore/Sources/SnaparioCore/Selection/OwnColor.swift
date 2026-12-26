import CoreGraphics

/// Puts one side of a button right by the button's own colour. A picture on it can end the pick
/// halfway, and a button joined to another can have the pick run into its neighbour.
struct OwnColor {
    private let grid: PixelGrid
    private let area: CGRect
    private let fill: SIMD4<UInt8>

    /// `rect` with its wrong side put right, or nil when no side is certainly wrong.
    static func fit(_ rect: CGRect, in image: CGImage) -> CGRect? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height), box = rect.integral.intersection(bounds)
        guard box.width >= 24, box.height >= 14, box.width * box.height < bounds.width * bounds.height / 4 else { return nil }
        let far = min(max(box.width, box.height) * 1.5, 900)
        let area = box.insetBy(dx: -far, dy: -far).intersection(bounds)
        guard let crop = image.cropping(to: area), let context = crop.canvas(), let data = context.data else { return nil }
        let grid = PixelGrid(width: context.width, height: context.height, pixels: data.assumingMemoryBound(to: SIMD4<UInt8>.self))
        let inside = box.offsetBy(dx: -area.minX, dy: -area.minY)
        guard let fill = commonest(in: inside, of: grid) else { return nil }
        return OwnColor(grid: grid, area: area, fill: fill).fit(inside)?.offsetBy(dx: area.minX, dy: area.minY)
    }

    /// The colour that most of it has, if any has a third.
    private static func commonest(in box: CGRect, of grid: PixelGrid) -> SIMD4<UInt8>? {
        var counts: [UInt32: (Int, SIMD4<UInt8>)] = [:], all = 0
        for y in stride(from: Int(box.minY) + 2, to: Int(box.maxY) - 2, by: 2) {
            for x in stride(from: Int(box.minX) + 2, to: Int(box.maxX) - 2, by: 3) {
                let p = grid.pixels[y * grid.width + x], key = UInt32(p.x) << 16 | UInt32(p.y) << 8 | UInt32(p.z)
                counts[key, default: (0, p)].0 += 1
                all += 1
            }
        }
        guard let most = counts.values.max(by: { $0.0 < $1.0 }), most.0 * 3 > all else { return nil }
        return most.1
    }

    private func pixel(_ x: Int, _ y: Int) -> SIMD4<UInt8>? {
        x >= 0 && y >= 0 && x < grid.width && y < grid.height ? grid.pixels[y * grid.width + x] : nil
    }

    private static func same(_ a: SIMD4<UInt8>?, _ b: SIMD4<UInt8>) -> Bool {
        guard let a else { return false }
        return abs(Int(a.x) - Int(b.x)) <= 6 && abs(Int(a.y) - Int(b.y)) <= 6 && abs(Int(a.z) - Int(b.z)) <= 6
    }

    private enum Side: CaseIterable { case left, right, top, bottom }

    /// The point so far along a side, and so far outside it.
    private func pixel(_ side: Side, of box: CGRect, along: Int, out: Int) -> SIMD4<UInt8>? {
        switch side {
        case .left: pixel(Int(box.minX) - out, Int(box.minY) + along)
        case .right: pixel(Int(box.maxX) - 1 + out, Int(box.minY) + along)
        case .top: pixel(Int(box.minX) + along, Int(box.minY) - out)
        case .bottom: pixel(Int(box.minX) + along, Int(box.maxY) - 1 + out)
        }
    }

    private func length(_ side: Side, of box: CGRect) -> Int { Int(side == .left || side == .right ? box.height : box.width) }

    /// How much of a line along a side has a colour.
    private func amount(_ color: SIMD4<UInt8>, _ side: Side, of box: CGRect, out: Int) -> Double {
        let long = length(side, of: box)
        return Double((0..<long).count { Self.same(pixel(side, of: box, along: $0, out: out), color) }) / Double(long)
    }

    /// Whether its colour ends at a side, and the colour that is next to it there.
    private func edge(_ side: Side, of box: CGRect) -> SIMD4<UInt8>? {
        let long = length(side, of: box), ends = long / 5
        var inside = 0, both = 0, next: [UInt32: (Int, SIMD4<UInt8>)] = [:]
        for along in ends..<(long - ends) where Self.same(pixel(side, of: box, along: along, out: -3), fill) {
            guard let p = pixel(side, of: box, along: along, out: 3) else { return nil }
            inside += 1
            if Self.same(p, fill) { both += 1 }
            next[UInt32(p.x) << 16 | UInt32(p.y) << 8 | UInt32(p.z), default: (0, p)].0 += 1
        }
        guard inside * 10 >= (long - 2 * ends) * 4, both * 10 <= inside else { return nil }
        return next.values.max { $0.0 < $1.0 }?.1
    }

    /// Three sides have to be right, or it is not known to be a thing of one colour.
    private func fit(_ box: CGRect) -> CGRect? {
        let edges = Side.allCases.map { (side: $0, page: edge($0, of: box)) }, wrong = edges.filter { $0.page == nil }
        guard wrong.count == 1, let side = wrong.first?.side else { return nil }
        let pages = edges.compactMap(\.page)
        let across = Int(side == .left || side == .right ? box.width : box.height), thick = length(side, of: box)
        // From where it is certainly the thing, outwards.
        let start = -min(across / 4, 44)
        guard amount(fill, side, of: box, out: start) > 0.3 else { return nil }
        var last = start, before = 1.0, out = start
        while out < across / 2 {
            out += 1
            let has = amount(fill, side, of: box, out: out)
            if has > 0.03 { last = out } else {
                // The page, or a thin line that parts it from the next one.
                let parted = before > 0.9 && (2...6).contains { amount(fill, side, of: box, out: out + $0) > 0.9 }
                if pages.contains(where: { amount($0, side, of: box, out: out) > 0.5 }) || parted || (out - last) * 2 > thick * 3 { break }
            }
            before = has
        }
        guard out < across / 2, abs(last) >= 3 else { return nil }
        let whole = moved(box, side, by: last)
        return Side.allCases.allSatisfy { $0 == side || edge($0, of: whole) != nil } ? whole : nil
    }

    private func moved(_ box: CGRect, _ side: Side, by steps: Int) -> CGRect {
        let steps = CGFloat(steps)
        return switch side {
        case .left: CGRect(x: box.minX - steps, y: box.minY, width: box.width + steps, height: box.height)
        case .right: CGRect(x: box.minX, y: box.minY, width: box.width + steps, height: box.height)
        case .top: CGRect(x: box.minX, y: box.minY - steps, width: box.width, height: box.height + steps)
        case .bottom: CGRect(x: box.minX, y: box.minY, width: box.width, height: box.height + steps)
        }
    }
}
