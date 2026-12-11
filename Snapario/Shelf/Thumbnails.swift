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
        /// The pixels asked for on the longer side. A bigger cell or a sharper screen needs
        /// a new preview; a smaller one reuses this.
        let pixels: Int
        /// When the file was last changed, as the preview was made.
        let modified: Date?

        init(image: NSImage, isIcon: Bool, pixels: Int, modified: Date?) {
            self.image = image
            self.isIcon = isIcon
            self.pixels = pixels
            self.modified = modified
        }

        /// Width over height.
        var aspect: CGFloat { image.size.height > 0 ? image.size.width / image.size.height : 1 }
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
    @ObservationIgnored private let cache = NSCache<NSString, Made>()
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
        cache.object(forKey: Self.key(url, hiding))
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
        let key = Self.key(request.url, request.hiding)
        let modified = (try? request.url.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate
        if let hit = cache.object(forKey: key), hit.pixels >= request.pixels, hit.modified == modified,
           !(hit.isIcon && request.kind != .file) {
            return hit
        }
        if let running = making[request] { return await running.value }
        let task = Task { await Self.make(request, modified: modified) }
        making[request] = task
        let made = await task.value
        making[request] = nil
        cache.setObject(made, forKey: key)
        return made
    }

    private static func make(_ request: Request, modified: Date?) async -> Made {
        var image: NSImage?
        if request.kind == .image {
            let small = await Task.detached(priority: .userInitiated) {
                request.hiding.isEmpty
                    ? downsampled(request.url, to: request.pixels)
                    : Redactor.hiding(request.hiding, in: request.url, maxSide: request.pixels)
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
            pixels: request.pixels, modified: modified)
    }

    /// A small, upright copy of a picture file, read without loading it at full size. A file
    /// still being written gives the part that is there; `isUnsettled` has it read again.
    /// Compare a small, low-pass version in memory. Never read a protected original.
    nonisolated static func similar(in items: [ShelfItem]) -> Set<UUID> {
        var samples: [UUID: [UInt8]] = [:]
        for item in items where item.canStack {
            if Task.isCancelled { return [] }
            samples[item.id] = downsampled(item.url, to: 96)?.rgbaBytes(width: 32, height: 32, quality: .high)
        }
        return Grouper.stacked(items, samples: samples)
    }

    private nonisolated static func downsampled(_ url: URL, to pixels: Int) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil) else { return nil }
        return CGImageSourceCreateThumbnailAtIndex(source, 0, [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            // Turns a photo that is stored on its side the right way up.
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: pixels,
            kCGImageSourceShouldCacheImmediately: true,
        ] as CFDictionary)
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
                let frame = made.isIcon ? Framing.iconFrame(in: proxy.size) : Framing.frame(of: shape, in: proxy.size)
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
