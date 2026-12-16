import AppKit
import ImageIO
import QuickLookThumbnailing
import SnaparioCore
import SwiftUI

/// Makes and keeps file previews.
@Observable final class ThumbnailCache {
    static let shared = ThumbnailCache()

    /// One preview, as made.
    final class Made {
        let image: NSImage
        /// True when no preview could be made and this is the file's icon, which is shown
        /// whole and never cut to fill a cell.
        let isIcon: Bool
        let request: Request
        /// When the file was last changed, as the preview was made.
        let modified: Date?

        init(image: NSImage, isIcon: Bool, request: Request, modified: Date?) {
            self.image = image
            self.isIcon = isIcon
            self.request = request
            self.modified = modified
        }

        /// Width over height.
        var aspect: CGFloat { image.size.height > 0 ? image.size.width / image.size.height : 1 }

        var cost: Int {
            image.representations.reduce(0) { $0 + $1.pixelsWide * $1.pixelsHigh * 4 }
        }
    }

    /// What it takes to make one preview.
    struct Request: Hashable {
        var url: URL
        var kind: ShelfItem.Kind
        /// Parts of the picture to cover, so the shelf never shows what was hidden.
        var hiding: [HiddenArea] = []
        var pixels: Int
    }

    /// Goes up when files may have changed behind the shelf's back, so each picture on
    /// screen checks its file again.
    private(set) var epoch = 0
    @ObservationIgnored private let cache: NSCache<NSString, Made> = {
        let cache = NSCache<NSString, Made>()
        cache.totalCostLimit = 32 * 1024 * 1024
        cache.countLimit = 128
        return cache
    }()
    /// Previews being made now, so two askers share one piece of work.
    @ObservationIgnored private var making: [Request: Task<Made, Never>] = [:]

    /// How long to wait before each new look at a file that may still be arriving.
    static let rechecks: [Duration] = [.milliseconds(400), .milliseconds(1500), .seconds(4)]
    /// A file changed this short a time ago may still be being written.
    private static let settleTime: TimeInterval = 5

    /// Names one preview: the file, and the parts of it that are covered.
    private static func key(_ url: URL, _ hiding: [HiddenArea]) -> NSString {
        (hiding.isEmpty ? url.path : "\(url.path)#\(hiding.hashValue)") as NSString
    }

    /// Call when files may have been edited or replaced while nothing was looking, such as
    /// each time the shelf is shown.
    func filesMayHaveChanged() { epoch += 1 }

    /// A preview that is already made, for use where waiting is not possible. It may be a
    /// little out of date; `preview` checks.
    func cached(for url: URL, hiding: [HiddenArea] = []) -> Made? {
        guard let hit = cache.object(forKey: Self.key(url, hiding)),
              hit.request.url == url, hit.request.hiding == hiding else { return nil }
        return hit
    }

    /// True when a preview should be asked for again soon: the file may still be arriving.
    func isUnsettled(_ made: Made, for request: Request) -> Bool {
        if made.isIcon && request.kind != .file { return true }
        return made.modified.map { -$0.timeIntervalSinceNow < Self.settleTime } ?? false
    }

    /// The preview of a file, with the `hiding` parts covered the way they are when sent.
    /// One made earlier is used again unless the file has changed since, more pixels are
    /// needed now, or it is an icon standing in for a picture that could not be read then.
    func preview(_ request: Request) async -> Made {
        if let running = making[request] { return await running.value }
        let task = Task {
            let modified = await Self.modificationDate(request.url)
            if let hit = cached(for: request.url, hiding: request.hiding),
               hit.request.pixels >= request.pixels, hit.modified == modified, !(hit.isIcon && request.kind != .file) {
                return hit
            }
            let made = await Self.make(request, modified: modified)
            // A small selection preview can finish after the full cell.
            if let hit = cached(for: request.url, hiding: request.hiding), !hit.isIcon,
               hit.modified == modified, hit.request.pixels >= request.pixels { return hit }
            cache.setObject(made, forKey: Self.key(request.url, request.hiding), cost: made.cost)
            return made
        }
        making[request] = task
        defer { making[request] = nil }
        return await task.value
    }

    @concurrent private static func modificationDate(_ url: URL) async -> Date? {
        (try? url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate
    }

    private static func make(_ request: Request, modified: Date?) async -> Made {
        var image: NSImage?
        if request.kind == .image {
            let small = await Task.detached(priority: .userInitiated) {
                Redactor.picture(at: request.url, hiding: request.hiding, limit: request.pixels)
            }.value
            image = small.map { NSImage(cgImage: $0, size: .zero) }
        }
        // Quick Look draws what Image I/O cannot read: videos, documents, odd picture formats.
        // Never for a picture with hidden parts: its preview would show them.
        if image == nil, request.hiding.isEmpty {
            let scale = NSScreen.screens.map(\.backingScaleFactor).max() ?? 2
            let side = CGFloat(request.pixels) / scale
            let ask = QLThumbnailGenerator.Request(
                fileAt: request.url, size: CGSize(width: side, height: side), scale: scale, representationTypes: .thumbnail)
            image = (try? await QLThumbnailGenerator.shared.generateBestRepresentation(for: ask))?.nsImage
        }
        return Made(
            image: image ?? NSWorkspace.shared.icon(forFile: request.url.path), isIcon: image == nil,
            request: request, modified: modified)
    }

    /// Compare a small, low-pass version in memory. Never read a protected original.
    @concurrent static func similar(in items: [ShelfItem]) async -> Set<UUID> {
        var samples: [UUID: [UInt8]] = [:]
        for item in items where item.canStack {
            if Task.isCancelled { return [] }
            samples[item.id] = Upright.image(at: item.url, limit: 96)?.rgbaBytes(width: 32, height: 32, quality: .high)
        }
        return Grouper.stacked(items, samples: samples)
    }
}

/// A preview drawn in its cell: a picture covers the cell without being stretched past its
/// true size, and a file icon is shown whole.
struct Thumbnail: View {
    let made: ThumbnailCache.Made?
    /// The picture's shape and true size, which decide the part of it the cell shows.
    let shape: CellShape

    var body: some View {
        GeometryReader { proxy in
            if let made {
                let frame = made.isIcon ? Cells.iconFrame(in: proxy.size) : Cells.frame(of: shape, in: proxy.size)
                Image(nsImage: made.image)
                    .resizable()
                    .interpolation(.high)
                    .frame(width: frame.width, height: frame.height)
                    .offset(x: frame.minX, y: frame.minY)
            }
        }
        // Shows while the preview is made, and around a picture smaller than its cell.
        .background(.quaternary)
    }
}
