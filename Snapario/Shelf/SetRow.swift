import SnaparioCore
import SwiftUI

/// Dragging the heading takes the whole set. Dragging a thumbnail takes that item.
struct SetRow: View {
    let group: ShelfSet
    let store: ShelfStore
    /// The shelf's clock, for the set's age.
    let now: Date
    /// The tallest a row of thumbnails may be in the main list.
    let thumbnailHeight: CGFloat
    /// True on the narrow shelf of a small screen.
    let narrow: Bool

    /// Reported by the row's drag surface, which sees every pointer move in the row.
    @State private var hover: RowHover = .outside

    @State private var folded = Set<UUID>()
    @State private var expanded = false

    private var visible: [ShelfItem] {
        if expanded { return group.items }
        return group.items.filter { !folded.contains($0.id) || store.selected.contains($0.id) || !$0.canStack }
    }

    private func ringed(_ item: ShelfItem) -> Bool {
        store.selected.contains(item.id) || wholeSetTargeted || hoveredItem == item.id && store.selected.isEmpty
    }

    private var hoveringRow: Bool { hover != .outside }
    private var hoveredItem: UUID? {
        if case .item(let id) = hover { id } else { nil }
    }
    /// Documents are listed by name, one line each, since a page of text shows little at
    /// thumbnail size. Pictures always show as pictures, above any documents they came with.
    private var listsByName: Bool { group.items.allSatisfy { $0.kind == .file } }
    /// One file says everything on its own line, so its row needs no header.
    private var hasHeader: Bool { !listsByName || group.items.count > 1 }

    /// The captures come from more than one app, so each thumbnail carries its own app icon
    /// and the row shows none.
    private var mixedApps: Bool {
        group.isCapture && Set(group.items.map { $0.sourceHost ?? $0.sourceBundleID }).count > 1
    }
    /// Fewer pictures get bigger previews: up to three share one row, so each is large
    /// enough to read, and a long burst spreads over more, smaller rows.
    private var thumbnailRows: Int {
        let count = visible.count { $0.kind != .file }
        switch count {
        case ...3: return 1
        case 4...6: return 2
        case 7...9: return 3
        default: return (count + 3) / 4
        }
    }
    /// A set of several can be cleared while the pointer is on it.
    private var showsClear: Bool { hoveringRow && group.items.count > 1 }
    private var wholeSetTargeted: Bool { hover == .row && group.items.count > 1 }

    var body: some View {
        VStack(alignment: .leading, spacing: Cells.headingGap) {
            if hasHeader { header }
            // Newest first, like the sets themselves: the picture just taken is top left.
            // Pictures put together by hand stand in the order they are sent.
            let shown = group.items[0].setID == nil ? visible.reversed() : visible
            let files = shown.filter { $0.kind == .file }
            if files.count < shown.count {
                JustifiedLayout(rows: thumbnailRows, maxHeight: thumbnailHeight, spacing: 5) {
                    ForEach(shown.filter { $0.kind != .file }) { item in
                        ItemCell(item: item, store: store, ringed: ringed(item), lifted: hoveredItem == item.id, showsSource: mixedApps)
                            .transition(.scale(scale: 0.6).combined(with: .opacity))
                    }
                }
            }
            if !files.isEmpty {
                VStack(spacing: 2) {
                    ForEach(files) { item in
                        FileLine(
                            item: item, store: store, detail: group.items.count == 1 ? [origin, age].compactMap { $0 }.joined(separator: " · ") : nil,
                            ringed: ringed(item))
                            .transition(.scale(scale: 0.6).combined(with: .opacity))
                    }
                }
                // A line's ring reaches past it, so its picture lines up with those of other rows.
                .padding(-FileLine.ringGap)
            }
        }
        .padding(8)
        .frame(maxWidth: .infinity, alignment: .leading)
        // On top of the whole row, so a drag can start anywhere in it, label included.
        .overlay { DragSurface(items: group.items, store: store) { hover = $0 } }
        // A pointer on the row may be about to drag it: get its pictures ready to hand out.
        .onChange(of: hoveringRow) { if hoveringRow { store.prepareExports(for: group.items) } }
        .onChange(of: hoveredItem) { (store.restyled, store.restyling) = (nil, nil) }
        // Above the drag surface, so the buttons take their own clicks.
        .overlayPreferenceValue(CellBoundsKey.self) { bounds in
            GeometryReader { proxy in
                // While picking several, a click anywhere on a picture picks it.
                if store.dragging.isEmpty, store.selected.isEmpty, let id = hoveredItem, let anchor = bounds[id],
                   let item = group.items.first(where: { $0.id == id }) {
                    let frame = proxy[anchor]
                    // The shelf shows pictures bare. One whose background was just changed is shown
                    // as it will be sent, for as long as the pointer stays.
                    if let restyled = store.restyled, restyled.id == id {
                        let face = Image(decorative: restyled.face, scale: 1).resizable()
                        face.scaledToFill().blur(radius: 10)
                            .frame(width: frame.width, height: frame.height)
                            .overlay { face.scaledToFit() }
                            .clipShape(.rect(cornerRadius: 7))
                            .allowsHitTesting(false)
                            .position(x: frame.midX, y: frame.midY)
                    }
                    ItemControls(item: item, store: store, size: frame.size, isLine: item.kind == .file, offersActions: item.kind != .file,
                                 room: (frame.minX, proxy.size.width - frame.maxX))
                        .position(x: frame.midX, y: frame.midY)
                        .transition(.opacity)
                }
            }
            .animation(.easeOut(duration: 0.12), value: hoveredItem)
        }
        // Removing one thing is on the thing itself; this removes the whole set.
        .overlay(alignment: .topTrailing) {
            if showsClear {
                Button("Clear") { store.clear(group.items.map(\.id)) }
                    .help("Remove all \(group.items.count) from the shelf")
                    .buttonStyle(.pill)
                    .padding(.top, 8)
                    .padding(.trailing, 8)
            }
        }
        // Below the drag surface, which would take their clicks, and still on the row's card.
        .safeAreaInset(edge: .bottom, spacing: 0) { extras }
        .background {
            RoundedRectangle(cornerRadius: 14)
                .fill(.quaternary.opacity(wholeSetTargeted ? 0.9 : 0.45))
                .animation(.easeOut(duration: 0.12), value: wholeSetTargeted)
        }
        .task(id: group.items, priority: .utility) {
            let items = group.items
            guard items.count > 1, items.contains(where: \.canStack) else { folded = []; return }
            let similar = await ThumbnailCache.similar(in: items)
            if !Task.isCancelled, folded != similar { folded = similar }
        }
    }

    /// What can be done with pictures that are nearly the same.
    @ViewBuilder private var extras: some View {
        let pair = group.items.count == 2 && Grouper.sameFrame(group.items[0], group.items[1]) && PictureBoard.available(group.items)
        // One that is picked shows anyway, so it is not offered.
        let hidden = group.items.count - visible.count
        let stacked = hidden > 0 || expanded && !folded.isEmpty
        if pair || stacked {
            HStack(spacing: 6) {
                if pair {
                    Button("Compare", systemImage: "rectangle.split.2x1") {
                        PictureBoardView.open(group.items, store: store, compare: true)
                    }
                }
                if stacked {
                    Button(expanded ? "Hide Similar" : "Show \(hidden) Similar",
                           systemImage: "square.stack.3d.up") { expanded.toggle() }
                }
            }
            .buttonStyle(.pill)
            .padding(.bottom, 8)
        }
    }

    /// Tall enough for "Clear", so nothing moves when it appears.
    private static let headerHeight = PillButtonStyle.height

    private var header: some View {
        HStack(spacing: 6) {
            if group.isPinned {
                Image(systemName: "pin.fill").foregroundStyle(Brand.orange)
            } else if mixedApps {
                Image(systemName: "square.stack.fill")
                    .foregroundStyle(.secondary)
                    .frame(width: 16, height: 16)
            } else {
                SourceIcon(item: group.items[0])
                    .opacity(group.isUsed ? 0.6 : 1)
            }
            // A narrow header names the site only when that leaves the title whole.
            ViewThatFits(in: .horizontal) {
                heading(origin: origin)
                heading(origin: narrow ? nil : origin)
            }
            Spacer(minLength: 0)
        }
        // Quieter than the pictures, which are what the eye should find first.
        .font(.subheadline)
        // Room for "Clear", so it never covers the text.
        .padding(.trailing, showsClear ? 52 : 0)
        .frame(height: Self.headerHeight)
    }

    private func heading(origin: String?) -> some View {
        HStack(spacing: 4) {
            Text(title)
                .fontWeight(.medium)
                .lineLimit(1)
                .truncationMode(group.items[0].nameTruncation)
            Group {
                if let origin {
                    Text("·")
                    Text(origin)
                        .lineLimit(1)
                        .truncationMode(.middle)
                        .frame(maxWidth: 130)
                        .fixedSize()
                }
                Text("·")
                Text(age)
                    .fixedSize()
            }
        }
        .foregroundStyle(.secondary)
    }

    /// The name of the item in focus, or else what the whole set is.
    private var title: String {
        let items = group.items
        // A file's line shows its own name, so the header above the lines stays put.
        let pointed = items.first { $0.id == hoveredItem && $0.kind != .file }
        if let one = pointed ?? (items.count == 1 ? items[0] : nil) {
            if let title = one.title { return title }
            if !group.isCapture { return one.url.lastPathComponent }
            return one.kind == .video ? "Video" : "Screenshot"
        }
        if items.count == 2, Grouper.sameFrame(items[0], items[1]) { return "Before & After" }
        if !group.isCapture { return "\(items.count) files" }
        let kinds = Set(items.map(\.kind))
        let noun = kinds == [.image] ? "screenshots" : kinds == [.video] ? "videos" : "items"
        return "\(items.count) \(noun)"
    }

    /// How old the set is.
    private var age: String {
        let minutes = Int(now.timeIntervalSince(group.newest) / 60)
        return minutes < 1 ? "now" : minutes < 60 ? "\(minutes) min" : minutes < 1440 ? "\(minutes / 60) hr" : minutes < 2880 ? "1 day" : "\(minutes / 1440) days"
    }

    /// The one site or app the set, or the item pointed at, came from.
    private var origin: String? {
        let shown = group.items.first { $0.id == hoveredItem }.map { [$0] } ?? group.items
        let origins = Set(shown.compactMap { $0.sourceHost ?? (group.isCapture ? $0.sourceApp : nil) })
        return origins.count == 1 ? origins.first : nil
    }
}

/// One download or document: a small picture of it beside its name.
private struct FileLine: View {
    let item: ShelfItem
    let store: ShelfStore
    /// Where it came from and when, for a file that has no header to say it.
    let detail: String?
    /// Shows that a drag started here would take this file.
    let ringed: Bool

    /// The space between the line and the ring round it.
    static let ringGap: CGFloat = 3
    private static let corner: CGFloat = 5

    var body: some View {
        HStack(spacing: 8) {
            ItemCell(item: item, store: store, ringed: false, lifted: false, showsSource: false, corner: Self.corner)
                .frame(width: 36, height: 46)
            VStack(alignment: .leading, spacing: 1) {
                Text(item.displayName)
                    .fontWeight(.medium)
                    .foregroundStyle(item.usedAt == nil ? .primary : .secondary)
                    .truncationMode(item.nameTruncation)
                if let detail {
                    Text(detail).foregroundStyle(.secondary)
                }
            }
            .font(.callout)
            .lineLimit(1)
            Spacer(minLength: 0)
        }
        .padding(Self.ringGap)
        // Room for the remove button.
        .padding(.trailing, 24)
        .overlay { RoundedRectangle(cornerRadius: Self.corner + Self.ringGap).strokeBorder(.tint, lineWidth: ringed ? 2 : 0) }
        .overlay { CellMarker(id: item.id, line: true) }
        // The whole line, not just its small picture, is where the controls go.
        .anchorPreference(key: CellBoundsKey.self, value: .bounds) { [item.id: $0] }
    }
}

private extension ShelfItem {
    /// A title is cut at its end. A file's name is cut in the middle, which keeps its ending.
    var nameTruncation: Text.TruncationMode { source.isCapture ? .tail : .middle }
}
