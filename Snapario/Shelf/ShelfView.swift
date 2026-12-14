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
    var onScrolling: (Bool) -> Void

    /// Counts what has arrived, so a new item brings the list back to its top.
    @State private var arrivals = 0
    @State private var query = ""
    @FocusState private var typing: Bool
    @State private var words: [UUID: String] = [:]
    @State private var reading = false
    /// The project the shelf is showing alone, if one was chosen.
    @State private var project: String?

    /// A list longer than this always runs past the tallest the shelf gets, since no row is
    /// shorter than 48 points. So it takes that height outright and builds only the rows in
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
                                .minimumScaleFactor(0.82)
                        }
                        .buttonStyle(.pill)
                        .help(related.compactMap { $0.sourceApp }.joined(separator: " · "))
                        Spacer(minLength: 0)
                        ShelfButton(title: "Dismiss", symbol: "xmark", action: store.dismissTask)
                    }
                    .padding(.horizontal, ShelfLayout.inset).padding(.bottom, 6)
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
                        // Each list starts at its own top.
                        .id("\(arrivals) \(chosen ?? "")")
                }
                if !store.selected.isEmpty { selectionBar }
                if let toast = store.toast {
                    Text(toast)
                        .font(.callout.weight(.medium))
                        .foregroundStyle(.secondary)
                        .padding(.horizontal, ShelfLayout.inset * 2)
                        .padding(.top, 8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .transition(.opacity)
                }
                if clearable {
                    clearBar
                } else {
                    Color.clear.frame(height: shown.isEmpty ? 0 : ShelfLayout.inset)
                }
            }
            .frame(width: width)
            .fixedSize(horizontal: false, vertical: true)
            // Nothing is ever drawn outside the shelf.
            .clipShape(.rect(cornerRadius: Self.cornerRadius))
            .glassEffect(.regular, in: .rect(cornerRadius: Self.cornerRadius))
            .fontDesign(.rounded)
            .tint(Brand.orange)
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
            .frame(width: width - 2 * ShelfLayout.inset, alignment: .leading)
            .padding(.horizontal, ShelfLayout.inset)
        }
        .scrollIndicators(.never)
        .modifier(SoftEnds())
        .onScrollPhaseChange { _, phase in onScrolling(phase != .idle) }
        .onDisappear { onScrolling(false) }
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
                .buttonStyle(.subtle)
                .labelStyle(.iconOnly)
        }
        .font(.callout)
        .padding(.horizontal, 10)
        .frame(height: 30)
        .background(.primary.opacity(0.07), in: .capsule)
        .padding(.horizontal, ShelfLayout.inset)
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
        let strip = ScrollView(.horizontal) {
            HStack(spacing: 4) {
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
        .clipShape(.rect(cornerRadius: DragPreview.corner))
        let deselect = ShelfButton(title: "Deselect All", symbol: "xmark") { store.selected = [] }
        let tools = HStack(spacing: 6) {
            if PictureBoard.available(picked) {
                ShelfButton(title: "Choose a background for all selected pictures", symbol: "photo.artframe") { SetLooks.open(picked, store: store) }
                ShelfButton(title: picked.count == 2 ? "Compare or combine pictures" : "Combine pictures", symbol: "rectangle.split.2x1") {
                    PictureBoardView.open(picked, store: store, compare: picked.count == 2)
                }
            }
        }
        let actions = HStack(spacing: 6) {
            if picked.count > 1, picked.allSatisfy({ $0.source.isCapture }) {
                Button("Group") { store.group(picked, together: true) }
                    .buttonStyle(.pill)
            }
            Button(picked.count > 1 ? "Copy \(picked.count)" : "Copy") { store.copy(picked) }
                .buttonStyle(.pill(lit: true))
        }
        // The pictures give way, never the words on the buttons.
        .fixedSize()
        return Group {
            if layout.small {
                // Too narrow for the pictures and every button on one line: the buttons get their own.
                VStack(spacing: 6) {
                    HStack(spacing: 6) { deselect; strip }
                    HStack(spacing: 6) { tools; Spacer(minLength: 0); actions }
                }
            } else {
                HStack(spacing: 6) { deselect; strip; tools; actions }
            }
        }
        .padding(.horizontal, ShelfLayout.inset)
        .padding(.top, 8)
    }

    /// The strip along the top: close on the left, the grabber that moves the shelf, and on
    /// the right what makes something new.
    private var header: some View {
        let grabber = Capsule()
            .fill(.tertiary)
            .frame(width: 32, height: 4)
            .allowsHitTesting(false)
        return HStack(spacing: 6) {
            ShelfButton(title: "Hide Shelf", symbol: "xmark", action: onClose)
                .checkpoint("hide")
            Spacer(minLength: 0)
                // The narrow shelf has no room for it in the middle.
                .overlay { if layout.small { grabber } }
            ShelfButton(title: "Search", symbol: "magnifyingglass") { store.searching.toggle() }
                .checkpoint("search")
            ShelfButton(title: "Screenshot (\(Shortcut.capture.label))", symbol: "camera", action: actions.capture)
            ShelfButton(title: "Record Video (\(Shortcut.record.label))", symbol: "video", action: actions.record)
                .checkpoint("shelfVideo")
            ShelfButton(title: "More", symbol: "ellipsis", action: actions.more)
        }
        .overlay { if !layout.small { grabber } }
        .padding(.horizontal, ShelfLayout.inset)
        .frame(height: 40)
        .background(WindowDragArea())
    }

    /// Clears what was used and has aged out of sight, so the list does not fill up with it.
    private var clearBar: some View {
        HStack {
            Spacer(minLength: 0)
            Button(layout.small ? "Clear" : "Clear Used") { store.clearUsed() }
                .buttonStyle(.pill)
                .help("Clear used items. Pinned sets stay.")
        }
        .padding(.horizontal, ShelfLayout.inset)
        .frame(height: PillButtonStyle.height + 2 * ShelfLayout.inset)
        .background(WindowDragArea())
    }
}

/// Fades a list out where it runs on past its top or bottom, instead of cutting a row in two.
private struct SoftEnds: ViewModifier {
    private struct Ends: Equatable {
        var above = false
        var below = false
    }

    private static let fade: CGFloat = 16
    @State private var runsOn = Ends()

    func body(content: Content) -> some View {
        content
            .onScrollGeometryChange(for: Ends.self) { list in
                Ends(above: list.visibleRect.minY > 1, below: list.visibleRect.maxY < list.contentSize.height - 1)
            } action: { runsOn = $1 }
            .mask {
                VStack(spacing: 0) {
                    end(faded: runsOn.above, from: .top)
                    Color.black
                    end(faded: runsOn.below, from: .bottom)
                }
                .animation(.easeOut(duration: 0.15), value: runsOn)
            }
    }

    private func end(faded: Bool, from edge: UnitPoint) -> some View {
        LinearGradient(colors: [.black.opacity(faded ? 0 : 1), .black], startPoint: edge, endPoint: edge == .top ? .bottom : .top)
            .frame(height: Self.fade)
    }
}

/// A round button on the shelf itself.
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
    static let corner: CGFloat = 5
    let item: ShelfItem
    @State private var image: NSImage?

    var body: some View {
        Group {
            if let image { Image(nsImage: image).resizable().scaledToFill() }
            else { Image(systemName: "photo") }
        }
        .frame(width: 28, height: 28)
        .clipShape(.rect(cornerRadius: Self.corner))
        .contentShape(.rect)
        .task {
            guard item.awaitingCheck != true else { return }
            image = await ThumbnailCache.shared.preview(.init(url: item.url, kind: item.kind, hiding: item.covered, pixels: 96)).image
        }
    }
}
