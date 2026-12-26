import Foundation
import zlib

/// Writes a PNG again so it takes less room, with every pixel, its colour profile and its density
/// as they were. macOS saves a PNG fast and loosely, which suits a copy that is about to be pasted.
/// This takes longer, so it is done to the file afterwards.
public enum PackedPNG {
    /// The same picture in fewer bytes, or nil when it can't be made smaller or is of a kind this
    /// leaves alone: anything but 8 bits a channel in colour.
    public static func pack(_ png: Data) -> Data? {
        guard let file = Chunks(png), let picture = Rows(file) else { return nil }
        guard let body = picture.deflated() else { return nil }
        let packed = file.data(with: body)
        // It may take the place of the only copy, so it is read back first.
        guard packed.count < png.count, let again = Chunks(packed).flatMap(Rows.init), again.pixels == picture.pixels else { return nil }
        return packed
    }

    /// Packs a file where it lies, by way of `scratch`, a folder on the same disk. A file that has been
    /// deleted meanwhile stays so, and its dates stay as they were.
    ///
    /// An app may have opened the file and read only its size so far. ImageIO then takes the pixels from
    /// the new one, so these must be laid out as before: alpha that no pixel uses is kept for that.
    @discardableResult public static func pack(fileAt url: URL, scratch: URL) -> Bool {
        guard let png = try? Data(contentsOf: url), let packed = pack(png) else { return false }
        return replace(url, holding: png, with: packed, scratch: scratch)
    }

    /// Only while the file still holds what was packed: another picture may have taken its name since.
    static func replace(_ url: URL, holding png: Data, with packed: Data, scratch: URL) -> Bool {
        let new = scratch.appendingPathComponent("\(UUID().uuidString).png")
        defer { try? FileManager.default.removeItem(at: new) }
        guard (try? packed.write(to: new)) != nil,
              copyfile(url.path, new.path, nil, copyfile_flags_t(COPYFILE_METADATA)) == 0 else { return false }
        if let made = try? url.resourceValues(forKeys: [.creationDateKey]).creationDate {
            try? FileManager.default.setAttributes([.creationDate: made], ofItemAtPath: new.path)
        }
        // They trade places in one step, and only when both are there. What was there is then deleted,
        // unless it is another picture, which goes back.
        guard renamex_np(new.path, url.path, UInt32(RENAME_SWAP)) == 0 else { return false }
        guard (try? Data(contentsOf: new)) == png else {
            _ = renamex_np(new.path, url.path, UInt32(RENAME_SWAP))
            return false
        }
        return true
    }

    /// The parts a PNG is made of.
    private struct Chunks {
        static let signature: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]
        var width = 0, height = 0, channels = 0
        /// What comes before the pixels and after them, but for the header and the end.
        var before: [(kind: String, body: Data)] = [], after: [(kind: String, body: Data)] = []
        var pixels = Data()

        init?(_ png: Data) {
            let png = Data(png)
            guard png.count > 45, png.starts(with: Self.signature) else { return nil }
            func number(_ at: Int) -> Int { png[at..<at + 4].reduce(0) { $0 << 8 | Int($1) } }
            var at = 8
            while at + 12 <= png.count {
                let length = number(at), body = at + 8
                guard body + length + 4 <= png.count else { return nil }
                let kind = String(decoding: png[at + 4..<body], as: UTF8.self)
                switch kind {
                case "IHDR":
                    // 8 bits a channel, with or without alpha, and not interlaced.
                    guard length == 13, png[body + 8] == 8, [2, 6].contains(png[body + 9]), png[body + 12] == 0 else { return nil }
                    (width, height, channels) = (number(body), number(body + 4), png[body + 9] == 6 ? 4 : 3)
                case "IDAT": pixels.append(png[body..<body + length])
                case "IEND": return
                // More than one picture, or one colour that stands for clear.
                case "acTL", "tRNS": return nil
                // Where Apple's reader finds the rows, which move.
                case "iDOT": break
                default:
                    if pixels.isEmpty { before.append((kind, png[body..<body + length])) }
                    else { after.append((kind, png[body..<body + length])) }
                }
                at = body + length + 4
            }
            return nil
        }

        func data(with body: Data) -> Data {
            var png = Data(Self.signature)
            func big(_ number: Int) -> Data { withUnsafeBytes(of: UInt32(number).bigEndian) { Data($0) } }
            func add(_ kind: String, _ body: Data) {
                let typed = Data(kind.utf8) + body
                let sum = typed.withUnsafeBytes { crc32(0, $0.bindMemory(to: UInt8.self).baseAddress, uInt(typed.count)) }
                png += big(body.count) + typed + big(Int(sum))
            }
            add("IHDR", big(width) + big(height) + Data([8, channels == 4 ? 6 : 2, 0, 0, 0]))
            before.forEach(add)
            add("IDAT", body)
            after.forEach(add)
            add("IEND", Data())
            return png
        }
    }

    /// A picture's plain bytes, row after row.
    private struct Rows {
        let width: Int, height: Int, channels: Int
        private(set) var pixels: [UInt8]

        init?(_ file: Chunks) {
            (width, height, channels) = (file.width, file.height, file.channels)
            let line = width * channels
            guard width > 0, height > 0, line < 1 << 24, height < 1 << 24 else { return nil }
            var raw = [UInt8](repeating: 0, count: height * (line + 1))
            var length = uLong(raw.count)
            let state = file.pixels.withUnsafeBytes { uncompress(&raw, &length, $0.bindMemory(to: UInt8.self).baseAddress, uLong(file.pixels.count)) }
            guard state == Z_OK, length == raw.count else { return nil }
            pixels = [UInt8](repeating: 0, count: height * line)
            let step = channels, rows = height
            let known = raw.withUnsafeBufferPointer { raw in
                pixels.withUnsafeMutableBufferPointer { out -> Bool in
                    for y in 0..<rows {
                        let from = y * (line + 1), to = y * line
                        guard let filter = Filter(rawValue: raw[from]) else { return false }
                        for x in 0..<line {
                            let left = x >= step ? out[to + x - step] : 0
                            let up = y > 0 ? out[to + x - line] : 0
                            let corner = x >= step && y > 0 ? out[to + x - line - step] : 0
                            out[to + x] = raw[from + 1 + x] &+ filter.guess(left, up, corner)
                        }
                    }
                    return true
                }
            }
            guard known else { return nil }
        }

        /// Photos and soft blends pack best as what each row adds to the ones round it. Pages, text and
        /// a repeated pattern do best as they are. No rule of thumb tells them apart as well as trying.
        func deflated() -> Data? {
            [deflated(Filter.allCases, level: 6), deflated([.none], level: 9)].compactMap { $0 }.min { $0.count < $1.count }
        }

        /// Each row by the filter that leaves the least of it.
        private func deflated(_ filters: [Filter], level: Int32) -> Data? {
            let line = width * channels, step = channels
            var raw = [UInt8](repeating: 0, count: height * (line + 1))
            var tries = [[UInt8]](repeating: [UInt8](repeating: 0, count: line), count: filters.count)
            pixels.withUnsafeBufferPointer { px in
                for y in 0..<height {
                    let row = y * line
                    var best = 0, least = Int.max
                    for (k, filter) in filters.enumerated() {
                        var cost = 0
                        tries[k].withUnsafeMutableBufferPointer { out in
                            for x in 0..<line {
                                let left = x >= step ? px[row + x - step] : 0
                                let up = y > 0 ? px[row + x - line] : 0
                                let corner = x >= step && y > 0 ? px[row + x - line - step] : 0
                                let rest = px[row + x] &- filter.guess(left, up, corner)
                                out[x] = rest
                                cost += Int(Int8(bitPattern: rest).magnitude)
                            }
                        }
                        if cost < least { (best, least) = (k, cost) }
                    }
                    raw[y * (line + 1)] = filters[best].rawValue
                    raw.replaceSubrange(y * (line + 1) + 1..<(y + 1) * (line + 1), with: tries[best])
                }
            }
            var stream = z_stream()
            guard deflateInit2_(&stream, level, Z_DEFLATED, 15, 9, Z_DEFAULT_STRATEGY, ZLIB_VERSION, Int32(MemoryLayout<z_stream>.size)) == Z_OK else { return nil }
            defer { deflateEnd(&stream) }
            var out = [UInt8](repeating: 0, count: Int(deflateBound(&stream, uLong(raw.count))))
            let room = out.count
            let state = raw.withUnsafeMutableBufferPointer { raw in
                out.withUnsafeMutableBufferPointer { out -> Int32 in
                    stream.next_in = raw.baseAddress
                    stream.avail_in = uInt(raw.count)
                    stream.next_out = out.baseAddress
                    stream.avail_out = uInt(room)
                    return deflate(&stream, Z_FINISH)
                }
            }
            return state == Z_STREAM_END ? Data(out.prefix(Int(stream.total_out))) : nil
        }
    }

    /// How a PNG guesses a byte from the ones round it, to store only what is left over.
    private enum Filter: UInt8, CaseIterable {
        case none, left, up, mean, nearest

        @inline(__always) func guess(_ left: UInt8, _ up: UInt8, _ corner: UInt8) -> UInt8 {
            switch self {
            case .none: return 0
            case .left: return left
            case .up: return up
            case .mean: return UInt8((Int(left) + Int(up)) / 2)
            case .nearest:
                let a = Int(left), b = Int(up), c = Int(corner)
                let toLeft = abs(b - c), toUp = abs(a - c), toCorner = abs(a + b - 2 * c)
                return toLeft <= toUp && toLeft <= toCorner ? left : toUp <= toCorner ? up : corner
            }
        }
    }
}
