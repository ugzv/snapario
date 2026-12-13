import SnaparioCore
import SwiftUI

struct ItemCell: View {
    let item: ShelfItem
    let store: ShelfStore
    /// Shows that a drag started here would take this item.
    let ringed: Bool
    /// The pointer is on this thumbnail, so it rises a little.
    let lifted: Bool
    /// Shows the source app's icon on the thumbnail.
    let showsSource: Bool
    /// Among the older sets, where a used picture steps further back.
    let compact: Bool
    var corner: CGFloat = 7

    /// The screen's pixels to a point. It changes when the shelf moves to another screen.
    @Environment(\.displayScale) private var displayScale
    /// The preview last made for this cell.
    @State private var made: ThumbnailCache.Made?

    private var request: ThumbnailCache.Request {
        let size = item.trueSize(scale: 1)
        return ThumbnailCache.Request(
            url: item.url, kind: item.kind, hiding: item.covered,
            pixels: Framing.pixelSide(
                aspect: size.map { $0.width / $0.height }, largestCell: ShelfLayout.largestCell, scale: displayScale))
    }

    /// The preview to draw. One made earlier shows at once, with no blank frame first, and
    /// the last one stays up while a new one is made.
    private var shown: ThumbnailCache.Made? {
        ThumbnailCache.shared.cached(for: item.url, hiding: item.covered) ?? made
    }

    /// The picture's shape and true size. The shape comes from the preview once there is
    /// one, so a video or a document, whose size is not on file, gets a cell of its own
    /// shape. A file icon has no shape to keep.
    private var shape: CellShape {
        let trueSize = item.trueSize(scale: displayScale)
        if let shown { return CellShape(aspect: shown.isIcon ? 1 : shown.aspect, trueSize: shown.isIcon ? nil : trueSize) }
        return CellShape(aspect: trueSize.map { $0.width / $0.height } ?? 1, trueSize: trueSize)
    }

    var body: some View {
        // The layout picks the cell's size from the shape and the room in the row. The clip
        // trims the part of the picture that spills over.
        Thumbnail(made: shown, shape: shape)
            .task(id: [AnyHashable(request), AnyHashable(ThumbnailCache.shared.epoch)]) {
                let cache = ThumbnailCache.shared, request = request
                var latest = await cache.preview(request)
                made = latest
                // A file that just landed may not be whole yet: look again until it settles.
                for wait in ThumbnailCache.rechecks where cache.isUnsettled(latest, for: request) {
                    guard (try? await Task.sleep(for: wait)) != nil else { return }
                    latest = await cache.preview(request)
                    made = latest
                }
            }
            .clipShape(.rect(cornerRadius: corner))
            .anchorPreference(key: CellBoundsKey.self, value: .bounds) { [item.id: $0] }
            .overlay(alignment: .bottomLeading) {
                // Only a changed picture is marked: one that hides nothing needs no sign.
                if !item.covered.isEmpty && !lifted {
                    CornerMark(round: true) { Image(systemName: "eye.slash.fill") }
                        .help("Hidden areas stay covered when you share this picture")
                }
            }
            .overlay {
                // Held until it has been checked for what a rule says to hide.
                if item.awaitingCheck == true {
                    ProgressView()
                        .controlSize(.small)
                        .padding(5)
                        .background(.thinMaterial, in: .circle)
                        .help("Checking for private details")
                }
            }
            .overlay(alignment: .bottomLeading) {
                if item.kind == .video && !lifted {
                    // On a picture too small to spare the room, the play icon stands alone.
                    ViewThatFits(in: .horizontal) {
                        CornerMark {
                            Image(systemName: "play.fill")
                            if let duration = item.duration {
                                Text(duration.rounded().asClock)
                                    .monospacedDigit()
                            }
                        }
                        .frame(minWidth: 80, alignment: .leading)
                        CornerMark(round: true) { Image(systemName: "play.fill") }
                    }
                }
            }
            // Dimmed while its preview is in the air, so it reads as lifted out.
            .opacity(store.dragging.contains(item.id) ? 0.25 : item.usedAt == nil ? 1 : compact ? 0.5 : 0.75)
            .overlay(alignment: .bottomTrailing) {
                if showsSource, !lifted, item.sourceBundleID != nil || item.sourceHost != nil {
                    SourceIcon(item: item)
                        .shadow(color: .black.opacity(0.35), radius: 1.5, y: 0.5)
                        .padding(3)
                }
            }
            .overlay {
                // A small dot for each marked spot, so a picture with notes shows it.
                // Each sits on its spot of the picture as drawn. One on a part the cell
                // cuts off is left out.
                GeometryReader { proxy in
                    let picture = Framing.frame(of: shape, in: proxy.size)
                    let cell = CGRect(origin: .zero, size: proxy.size)
                    ForEach(item.markers ?? []) { marker in
                        let spot = CGPoint(x: picture.minX + marker.x * picture.width, y: picture.minY + marker.y * picture.height)
                        let box = CGRect(origin: spot, size: CGSize(width: (marker.width ?? 0) * picture.width, height: (marker.height ?? 0) * picture.height))
                            .intersection(cell)
                        if !box.isEmpty {
                            Rectangle()
                                .strokeBorder(Color(nsColor: Annotator.markerColor), lineWidth: 1.5)
                                .frame(width: box.width, height: box.height)
                                .position(x: box.midX, y: box.midY)
                        }
                        if cell.contains(spot) {
                            Circle()
                                .fill(Color(nsColor: Annotator.markerColor))
                                .strokeBorder(.white, lineWidth: 1)
                                .frame(width: 8, height: 8)
                                .position(spot)
                        }
                    }
                }
            }
            .overlay(alignment: .topTrailing) {
                if item.usedAt != nil && !lifted {
                    // The word goes on a picture too small to spare the room.
                    ViewThatFits(in: .horizontal) {
                        CornerMark {
                            Image(systemName: "checkmark")
                            Text("Used")
                        }
                        .frame(minWidth: 110, alignment: .trailing)
                        CornerMark(round: true) { Image(systemName: "checkmark") }
                    }
                    .help("Used in a copy, paste, drag or agent request")
                }
            }
            .overlay {
                RoundedRectangle(cornerRadius: corner)
                    .strokeBorder(ringed ? AnyShapeStyle(.tint) : AnyShapeStyle(.separator), lineWidth: ringed ? 2 : 0.5)
            }
            .shadow(color: .black.opacity(lifted ? 0.28 : 0.14), radius: lifted ? 5 : 1.5, y: lifted ? 2 : 0.5)
            .scaleEffect(lifted ? Framing.lift : 1)
            .animation(.spring(duration: 0.22, bounce: 0.3), value: lifted)
            .animation(.easeOut(duration: 0.12), value: ringed)
            .zIndex(lifted ? 1 : 0)
            .overlay { CellMarker(id: item.id) }
            // Empty until the capture on its way here lands.
            .opacity(store.arriving.contains(item.id) ? 0 : 1)
            .layoutValue(key: ShapeKey.self, value: shape)
            .help(item.displayName)
            .accessibilityLabel(item.url.lastPathComponent)
    }
}
