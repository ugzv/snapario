import SnaparioCore
import SwiftUI

/// What the shelf's own buttons can start.
struct ShelfActions {
    var capture: () -> Void
    var record: () -> Void
    /// Opens the menu bar icon's menu.
    var more: () -> Void
}

struct ShelfView: View {
    let store: ShelfStore
    let layout: ShelfLayout
    let actions: ShelfActions
    let onClose: () -> Void
    /// Called when the pointer comes onto the shelf.
    var onPointedAt: () -> Void = {}

    /// Counts what has arrived, so a new item brings the list back to its top.
    @State private var arrivals = 0
    @State private var query = ""
    @FocusState private var typing: Bool
    @State private var words: [UUID: String] = [:]
    @State private var reading = false
    /// The project the shelf is showing alone, if one was chosen.
    @State private var project: String?

    /// A list longer than this always runs past the tallest the shelf gets, since no row is
    /// shorter than 54 points. So it takes that height outright and builds only the rows in
    /// view. A shorter one is measured, which means building all of it.
    private static let lazyAfter = 12

    /// The shelf's sizes follow the screen it is on (see `ShelfLayout`).
    private var width: CGFloat { layout.width }
    private static let cornerRadius: CGFloat = 22

    var body: some View {
        // Re-read the clock now and then, so sets pack tighter as they age.
        TimelineView(.periodic(from: .now, by: 15)) { timeline in
            let sets = store.sets
            let recent = sets.filter { Grouper.isCurrent($0, now: timeline.date) }.reversed()
            let current = recent.filter(\.isPinned) + recent.filter { !$0.isPinned }
            let older = Array(sets.filter { !Grouper.isCurrent($0, now: timeline.date) }.reversed())
            let projects = store.items.projectCounts
            // A project with nothing left on the shelf is no longer a choice.
            let chosen = projects.contains { $0.name == project } ? project : nil
            // A project's items show together, whether fresh or older.
            let finding = store.searching && !query.isEmpty
            let filtered = chosen.map { name in Array(sets.keeping { $0.project == name }.reversed()) }
            let shown = finding
                ? (filtered ?? Array(sets.reversed())).keeping { $0.matches(query, visibleText: words[$0.id]) }
                : filtered ?? current + older
            let clearable = !finding && chosen == nil && older.contains(where: \.isUsed)

            VStack(spacing: 0) {
                header
                if store.searching { searchBar }
                if !store.searching, chosen == nil, store.selected.isEmpty,
                   let related = store.taskSuggestion(now: timeline.date) {
                    HStack(spacing: 6) {
                        Button {
                            // Inspect the exact images before grouping or dragging them.
                            store.selected = related.map(\.id)
                            store.prepareExports(for: related)
                            store.dismissTask()
                        } label: {
                            Label("Review \(related.count) related captures", systemImage: "square.stack")
                                .lineLimit(1).minimumScaleFactor(0.82)
                        }
                        .help(related.compactMap { $0.sourceApp }.joined(separator: " · "))
                        Spacer(minLength: 0)
                        Button("Dismiss", systemImage: "xmark", action: store.dismissTask)
                            .labelStyle(.iconOnly)
                    }
                    .buttonStyle(.plain)
                    .font(.caption.weight(.medium))
                    .foregroundStyle(Brand.orange)
                    .padding(.horizontal, 15).padding(.bottom, 8)
                }
                if !projects.isEmpty {
                    ProjectBar(projects: projects, chosen: $project, narrow: layout.small)
                }
                if shown.isEmpty {
                    VStack(spacing: 6) {
                        if !finding {
                            Brand.glyph
                                .resizable()
                                .frame(width: 28, height: 28)
                                .foregroundStyle(.secondary)
                                .padding(.top, 4)
                        }
                        Text(finding ? (reading ? "Searching pictures…" : "No matches") : "Press \(Shortcut.capture.label) for a screenshot\nor drop a file here.")
                            .font(.callout)
                            .foregroundStyle(.secondary)
                            .multilineTextAlignment(.center)
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, 14)
                } else {
                    list(shown, now: timeline.date) { !Grouper.isCurrent($0, now: timeline.date) }
                        .tint(Brand.orange)
                        // Each list starts at its own top.
                        .id("\(arrivals) \(chosen ?? "")")
                }
                if let id = store.undoID { undoBar(id) }
                if !store.selected.isEmpty { selectionBar }
                if let toast = store.toast {
                    Text(toast)
                        .font(.callout.weight(.medium))
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, 14)
                        .padding(.top, 8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .transition(.opacity)
                }
                if clearable {
                    clearBar
                } else {
                    Color.clear.frame(height: shown.isEmpty ? 0 : 8)
                }
            }
            .frame(width: width)
            .fixedSize(horizontal: false, vertical: true)
            // Nothing is ever drawn outside the shelf.
            .clipShape(.rect(cornerRadius: Self.cornerRadius))
            .glassEffect(.regular, in: .rect(cornerRadius: Self.cornerRadius))
            .fontDesign(.rounded)
            .onHover { _ in onPointedAt() }
            .onChange(of: store.searching) {
                store.onSearch?(store.searching)
                if !store.searching {
                    typing = false
                    query = ""
                    words = [:]
                    reading = false
                }
            }
            .animation(.snappy(duration: 0.22), value: store.items)
            // What just arrived is at the top, and may be of any project, so show all of that.
            .onChange(of: store.items.count) { old, new in
                if new > old { (arrivals, project) = (arrivals + 1, nil) }
            }
            .animation(.snappy(duration: 0.22), value: project)
            .animation(.snappy(duration: 0.22), value: store.toast)
            .animation(.snappy(duration: 0.22), value: store.undoID)
            .animation(.snappy(duration: 0.22), value: current.map(\.id))
            .animation(.easeOut(duration: 0.12), value: store.dragging)
            .dropDestination(for: URL.self) { urls, _ in
                for url in urls where url.isFileURL { store.addFile(url, source: .dropped) }
                return true
            }
            // Clear room around the glass for its shadow.
            .padding(14)
        }
    }

    /// `compact` says which sets pack tighter, as those that are no longer fresh do.
    @ViewBuilder private func list(_ shown: [ShelfSet], now: Date, compact: @escaping (ShelfSet) -> Bool) -> some View {
        let long = shown.count > Self.lazyAfter
        let rows = ForEach(shown) {
            SetRow(group: $0, store: store, now: now, thumbnailHeight: layout.thumbnailHeight, compact: compact($0), narrow: layout.small)
        }
        ScrollView {
            Group {
                if long {
                    LazyVStack(alignment: .leading, spacing: 6) { rows }
                } else {
                    VStack(alignment: .leading, spacing: 6) { rows }
                }
            }
            // Held at the shelf's width whatever a row asks for. Left to itself the list
            // takes its widest row's width and centres, which cuts every row at both sides.
            .frame(width: width - 16, alignment: .leading)
            .padding(.horizontal, 8)
        }
        .scrollIndicators(.never)
        .frame(height: long ? layout.listHeight : nil)
        .frame(maxHeight: layout.listHeight)
        .fixedSize(horizontal: false, vertical: true)
    }

    private var searchBar: some View {
        let readable = query.isEmpty ? [] : store.items.filter {
            $0.source.isCapture && $0.kind == .image && !$0.keepsWordsIn
        }
        return HStack(spacing: 5) {
            TextField("Search files and screenshot text", text: $query)
                .textFieldStyle(.plain)
                .focused($typing)
                .task {
                    await Task.yield()
                    if store.searching { typing = true }
                }
                .onExitCommand { store.searching = false }
            if reading { ProgressView().controlSize(.small) }
            Button("Close Search", systemImage: "xmark.circle.fill") { store.searching = false }
                .buttonStyle(.plain)
                .labelStyle(.iconOnly)
        }
        .font(.callout)
        .padding(.horizontal, 10)
        .frame(height: 30)
        .background(.primary.opacity(0.06), in: .capsule)
        .padding(.horizontal, 10)
        .padding(.bottom, 6)
        .task(id: readable.map(\.id)) {
            let ids = Set(readable.map(\.id))
            words = words.filter { ids.contains($0.key) }
            reading = !readable.isEmpty
            // Keep recognized text in memory only for this search. Newer pictures first.
            for item in readable.sorted(by: { $0.createdAt > $1.createdAt }) where words[item.id] == nil {
                if Task.isCancelled { return }
                let text = await Task.detached(priority: .utility) { PrivateDetails.text(in: item.url) }.value
                guard !Task.isCancelled, store.searching else { return }
                if store.item(item.id)?.keepsWordsIn == false { words[item.id] = text ?? "" }
            }
            reading = false
        }
    }

    /// The exact items a drag from any selected thumbnail will take, in drag order.
    private var selectionBar: some View {
        let picked = store.selection
        return HStack(spacing: 6) {
            ScrollView(.horizontal) {
                HStack(spacing: 3) {
                    ForEach(picked) { item in
                        Button { store.toggleSelection(item.id) } label: {
                            DragPreview(item: item).id(item)
                        }
                        .buttonStyle(.plain)
                        .help("Remove from selection")
                    }
                }
            }
            .scrollIndicators(.hidden)
            Text("\(picked.count)").monospacedDigit()
            if PictureBoard.available(picked) {
                Button("Style Selection", systemImage: "paintpalette") { FrameEditor.open(picked, store: store) }
                    .labelStyle(.iconOnly)
                    .help("Apply a style to all selected pictures")
                Button("Compare & Combine", systemImage: "rectangle.split.2x1") {
                    PictureBoardView.open(picked, store: store, compare: picked.count == 2)
                }
                .labelStyle(.iconOnly)
                .help(picked.count == 2 ? "Compare or combine pictures" : "Combine pictures")
            }
            if picked.count > 1, picked.allSatisfy({ $0.source.isCapture }) {
                Button("Group") { store.group(picked, together: true) }
            }
            Button("Copy") { store.copy(picked) }
            Button("Deselect All", systemImage: "xmark") { store.selected = [] }
                .labelStyle(.iconOnly)
        }
        .font(.caption.weight(.medium))
        .controlSize(.small)
        .padding(.horizontal, 12)
        .frame(height: 40)
    }

    /// For a few seconds after a screenshot, the way to take it back. It has a row of its own,
    /// so the header never gives up room to it. The pill drains as the time runs out. Click it,
    /// or swipe it left.
    private func undoBar(_ id: UUID) -> some View {
        Button { store.undoCapture(id) } label: {
            Label("Undo Screenshot", systemImage: "arrow.uturn.backward")
                .font(.callout.weight(.medium))
                .foregroundStyle(Brand.orange)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.horizontal, 12)
                .frame(height: 30)
                .background { UndoTimer(seconds: ShelfStore.undoSeconds) }
                .clipShape(.capsule)
                .contentShape(.capsule)
        }
        .buttonStyle(.plain)
        .help("Move the screenshot to the Trash. Click or swipe left.")
        .checkpoint("undoCapture")
        .simultaneousGesture(DragGesture(minimumDistance: 12).onEnded { drag in
            if drag.translation.width < -28, abs(drag.translation.height) < 20 { store.undoCapture(id) }
        })
        .padding(.horizontal, 10)
        .padding(.top, 8)
        .transition(.opacity)
        .id(id)
    }

    /// The strip along the top: close on the left, the grabber that moves the shelf, and on
    /// the right what makes something new.
    private var header: some View {
        HStack(spacing: 6) {
            ShelfButton(title: "Hide Shelf", symbol: "xmark", action: onClose)
                .checkpoint("hide")
            Spacer(minLength: 0)
                .overlay {
                    Capsule()
                        .fill(.tertiary)
                        .frame(maxWidth: 32, maxHeight: 4)
                        .allowsHitTesting(false)
                }
            ShelfButton(title: "Search", symbol: "magnifyingglass") { store.searching.toggle() }
                .checkpoint("search")
            ShelfButton(title: "Screenshot (\(Shortcut.capture.label))", symbol: "camera", action: actions.capture)
            ShelfButton(title: "Record Video (\(Shortcut.record.label))", symbol: "video", action: actions.record)
                .checkpoint("shelfVideo")
            ShelfButton(title: "More", symbol: "ellipsis", action: actions.more)
        }
        .padding(.horizontal, 10)
        .frame(height: 40)
        .background(WindowDragArea())
    }

    /// Clears what was used and has aged out of sight, so the list does not fill up with it.
    private var clearBar: some View {
        HStack {
            Spacer(minLength: 0)
            Button(layout.small ? "Clear" : "Clear Used") { store.clearUsed() }
                .fixedSize()
                .buttonStyle(.plain)
                .foregroundStyle(.secondary)
                .padding(.horizontal, 10)
                .frame(height: 24)
                .background(.primary.opacity(0.06), in: .capsule)
                .help("Clear used items. Pinned sets stay.")
        }
        .font(.callout.weight(.medium))
        .padding(.horizontal, 10)
        .frame(height: 40)
        .background(WindowDragArea())
    }
}

/// The pill behind the Undo row: full when it appears, empty when Undo is gone.
private struct UndoTimer: View {
    let seconds: Double
    @State private var left = 1.0

    var body: some View {
        GeometryReader { box in
            Color.primary.opacity(0.06)
            Brand.orange.opacity(0.13).frame(width: box.size.width * left)
        }
        .onAppear { withAnimation(.linear(duration: seconds)) { left = 0 } }
    }
}

/// A round button in the shelf's header.
private struct ShelfButton: View {
    let title: String
    let symbol: String
    let action: () -> Void

    @State private var hovering = false

    var body: some View {
        Button(action: action) {
            Image(systemName: symbol)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(hovering ? .primary : .secondary)
                .frame(width: 24, height: 24)
                .background(.primary.opacity(hovering ? 0.16 : 0.07), in: .circle)
                .contentShape(.circle)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .help(title)
        .accessibilityLabel(title)
    }
}

private struct DragPreview: View {
    let item: ShelfItem
    @State private var image: NSImage?

    var body: some View {
        Group {
            if let image { Image(nsImage: image).resizable().scaledToFit() }
            else { Image(systemName: "photo") }
        }
        .frame(width: 32, height: 28)
        .clipShape(.rect(cornerRadius: 4))
        .task {
            guard item.awaitingCheck != true else { return }
            image = await ThumbnailCache.shared.preview(.init(url: item.url, kind: item.kind, hiding: item.covered, pixels: 96)).image
        }
    }
}
