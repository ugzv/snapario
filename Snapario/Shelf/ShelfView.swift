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

    @State private var showEarlier = false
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
        // Re-read the clock now and then, so sets fold into Earlier as they age.
        TimelineView(.periodic(from: .now, by: 15)) { timeline in
            let sets = store.sets
            let recent = sets.filter { Grouper.isCurrent($0, now: timeline.date) }.reversed()
            let current = recent.filter(\.isPinned) + recent.filter { !$0.isPinned }
            let earlier = Array(sets.filter { !Grouper.isCurrent($0, now: timeline.date) }.reversed())
            // Clearing the last of Earlier leaves nothing there to stay on.
            let inEarlier = showEarlier && !earlier.isEmpty
            let projects = store.items.projectCounts
            // A project with nothing left on the shelf is no longer a choice.
            let chosen = projects.contains { $0.name == project } ? project : nil
            // A project's items show together, whether recent or earlier.
            let finding = store.searching && !query.isEmpty
            let filtered = chosen.map { name in Array(sets.keeping { $0.project == name }.reversed()) }
            let shown = finding
                ? (filtered ?? Array(sets.reversed())).keeping { $0.matches(query, visibleText: words[$0.id]) }
                : filtered ?? (inEarlier ? earlier : current)

            VStack(spacing: 0) {
                header
                if store.searching { searchBar }
                if !inEarlier, !store.searching, chosen == nil, store.selected.isEmpty,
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
                        if sets.isEmpty {
                            Brand.glyph
                                .resizable()
                                .frame(width: 28, height: 28)
                                .foregroundStyle(.secondary)
                                .padding(.top, 4)
                        }
                        Text(finding ? (reading ? "Searching pictures…" : "No matches") : sets.isEmpty ? "Press \(Shortcut.capture.label) for a screenshot\nor drop a file here." : "No recent items.")
                            .font(.callout)
                            .foregroundStyle(.secondary)
                            .multilineTextAlignment(.center)
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, earlier.isEmpty ? 14 : 6)
                } else {
                    list(shown, now: timeline.date) {
                        chosen == nil ? inEarlier : !Grouper.isCurrent($0, now: timeline.date)
                    }
                    .tint(Brand.orange)
                    // Each list starts at its own top.
                    .id("\(inEarlier) \(chosen ?? "")")
                }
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
                if earlier.isEmpty || chosen != nil || finding {
                    Color.clear.frame(height: shown.isEmpty ? 0 : 8)
                } else {
                    footer(recent: current, earlier: earlier, inEarlier: inEarlier)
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
            .animation(.snappy(duration: 0.22), value: showEarlier)
            // What just arrived is in Recent, and may be of any project, so show all of that.
            .onChange(of: store.items.count) { old, new in
                if new > old { (showEarlier, project) = (false, nil) }
            }
            .animation(.snappy(duration: 0.22), value: project)
            .animation(.snappy(duration: 0.22), value: store.toast)
            .animation(.snappy(duration: 0.22), value: current.map(\.id))
            .animation(.easeOut(duration: 0.12), value: store.dragging)
            .dropDestination(for: URL.self) { urls, _ in
                for url in urls where url.isFileURL { store.addFile(url, source: .dropped) }
                return true
            }
            #if DEBUG
            // SNAPARIO_EARLIER=1 opens on Earlier, for scripted checks.
            .onAppear { if ProcessInfo.processInfo.environment["SNAPARIO_EARLIER"] != nil { showEarlier = true } }
            #endif
            // Clear room around the glass for its shadow.
            .padding(14)
        }
    }

    /// `compact` says which sets pack tighter, as those folded into Earlier do.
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

    /// The strip along the top: close on the left, the grabber that moves the shelf, and on
    /// the right what makes something new.
    private var header: some View {
        HStack(spacing: 6) {
            ShelfButton(title: "Hide Shelf", symbol: "xmark", action: onClose)
                .checkpoint("hide")
            if let id = store.undoID {
                Button { store.undoCapture(id) } label: {
                    Label("Undo", systemImage: "arrow.uturn.backward")
                        .font(.caption.weight(.medium))
                        .foregroundStyle(Brand.orange)
                        .frame(height: 24)
                        .contentShape(.rect)
                }
                .buttonStyle(.plain)
                .help("Move the last screenshot to the Trash. Click or swipe left.")
                .checkpoint("undoCapture")
                .simultaneousGesture(DragGesture(minimumDistance: 12).onEnded { drag in
                    if drag.translation.width < -28, abs(drag.translation.height) < 20 { store.undoCapture(id) }
                })
                .id(id)
            }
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

    /// Switches between what is fresh and what has folded into Earlier: used a while ago,
    /// or no longer new.
    private func footer(recent: [ShelfSet], earlier: [ShelfSet], inEarlier: Bool) -> some View {
        HStack(spacing: 6) {
            HStack(spacing: 2) {
                tab("Recent", sets: recent, on: !inEarlier) { showEarlier = false }
                tab("Earlier", sets: earlier, on: inEarlier) { showEarlier = true }
                    .checkpoint("earlier")
            }
            .padding(2)
            .background(.primary.opacity(0.06), in: .capsule)
            Spacer(minLength: 0)
            if inEarlier, earlier.contains(where: \.isUsed) {
                Button(layout.small ? "Clear" : "Clear Used") { store.clearUsed() }
                    .fixedSize()
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)
                    .padding(.horizontal, 10)
                    .frame(height: 24)
                    .background(.primary.opacity(0.06), in: .capsule)
                    .help("Clear used items across both tabs. Pinned sets stay.")
            }
        }
        .font(.callout.weight(.medium))
        .padding(.horizontal, 10)
        .frame(height: 42)
        .background(WindowDragArea())
    }

    private func tab(_ title: String, sets: [ShelfSet], on: Bool, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 4) {
                Text(title)
                // A narrow shelf has room for the words or the counts, and the words matter.
                if !layout.small {
                    Text("\(sets.reduce(0) { $0 + $1.items.count })")
                        .monospacedDigit()
                        .foregroundStyle(.tertiary)
                }
            }
            .fixedSize()
            .foregroundStyle(on ? .primary : .secondary)
            .padding(.horizontal, 10)
            .frame(height: 22)
            .background(.primary.opacity(on ? 0.12 : 0), in: .capsule)
            .contentShape(.capsule)
        }
        .buttonStyle(.plain)
        .accessibilityAddTraits(on ? .isSelected : [])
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
