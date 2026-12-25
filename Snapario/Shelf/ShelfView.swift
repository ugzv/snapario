import SnaparioCore
import SwiftUI

/// What the shelf's own buttons can start.
struct ShelfActions {
    var capture: () -> Void
    var record: () -> Void
    /// Opens the menu bar icon's menu.
    var more: () -> Void
    /// Opens the privacy settings.
    var privacy: () -> Void = {}
}

struct ShelfView: View {
    let store: ShelfStore
    let layout: ShelfLayout
    let actions: ShelfActions
    let onClose: () -> Void
    /// Called when the pointer comes onto the shelf.
    var onPointedAt: () -> Void = {}
    var onScrolling: (Bool) -> Void

    @Environment(\.accessibilityReduceMotion) private var calm
    @State private var position = ScrollPosition(edge: .top)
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
        // Re-read the clock now and then, so each set's age stays right.
        TimelineView(.periodic(from: .now, by: 15)) { timeline in
            // Newest first below the pinned sets. A set keeps its size and place as it ages.
            let sets = Array(store.sets.reversed())
            let projects = store.items.projectCounts
            // A project with nothing left on the shelf is no longer a choice.
            let chosen = projects.contains { $0.name == project } ? project : nil
            let shown = chosen.map { name in sets.keeping { $0.project == name } }
                ?? sets.filter(\.isPinned) + sets.filter { !$0.isPinned }
            // Not next to what is about to be copied, where a slip would clear the shelf.
            let clearable = chosen == nil && store.selected.isEmpty && sets.contains { $0.isUsed && !Grouper.isCurrent($0, now: timeline.date) }

            VStack(spacing: 0) {
                header
                if chosen == nil, store.selected.isEmpty,
                   let related = store.taskSuggestion(now: timeline.date) {
                    offer("Select \(related.count) that go together", symbol: "square.stack",
                          help: related.compactMap { $0.sourceApp }.joined(separator: " · "), take: {
                              // Inspect the exact images before grouping or dragging them.
                              store.selected = related.map(\.id)
                              store.prepareExports(for: related)
                              store.dismissTask()
                          }, turnDown: store.dismissTask)
                }
                if UsageCount.shared.asks { counting } else if let version = Updater.state.news { news(of: version) }
                if !projects.isEmpty {
                    ProjectBar(projects: projects, chosen: $project, narrow: layout.small, joined: store.joined)
                }
                if shown.isEmpty {
                    VStack(spacing: 6) {
                        Brand.glyph
                            .resizable()
                            .frame(width: 28, height: 28)
                            .foregroundStyle(.secondary)
                            .padding(.top, 4)
                        Text(Shortcut.chosen(.capture).map { "Press \($0.label) for a screenshot\nor drop a file here." }
                             ?? "Click the camera for a screenshot\nor drop a file here.")
                            .font(.callout)
                            .foregroundStyle(.secondary)
                            .multilineTextAlignment(.center)
                    }
                    .padding(.horizontal, 16)
                    .padding(.bottom, 14)
                } else {
                    list(shown, now: timeline.date)
                        .id(chosen)
                }
                if !store.selected.isEmpty { selectionBar }
                if let toast = store.toast {
                    HStack(spacing: 8) {
                        Text(toast).foregroundStyle(.secondary)
                        if store.undo != nil {
                            Spacer(minLength: 0)
                            Button("Undo", action: store.takeBack).buttonStyle(.pill).checkpoint("undo")
                        }
                    }
                        .font(.callout.weight(.medium))
                        .padding(.leading, ShelfLayout.inset * 2)
                        .padding(.trailing, store.undo == nil ? ShelfLayout.inset * 2 : ShelfLayout.inset)
                        .padding(.top, 8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .transition(.opacity)
                }
                if clearable {
                    clearBar
                } else {
                    Color.clear.frame(height: shown.isEmpty && store.toast == nil ? 0 : ShelfLayout.inset)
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
            .animation(.snappy(duration: 0.22), value: shown.map(\.id))
            .animation(.snappy(duration: 0.22), value: store.items.count)
            // Return to the top without tearing down the rows and their previews.
            .onChange(of: store.items.count) { old, new in
                if new > old {
                    project = nil
                    position.scrollTo(edge: .top)
                }
            }
            .onChange(of: chosen) { position.scrollTo(edge: .top) }
            .animation(.snappy(duration: 0.22), value: project)
            .animation(.snappy(duration: 0.22), value: store.toast)
            .animation(.easeOut(duration: 0.12), value: store.dragging)
            .transaction { if calm { $0.disablesAnimations = true; $0.animation = nil } }
            .dropDestination(for: URL.self) { urls, _ in
                for url in urls where url.isFileURL { store.addFile(url, source: .dropped) }
                return true
            }
            // Clear room around the glass for its shadow.
            .padding(14)
        }
    }

    @ViewBuilder private func list(_ shown: [ShelfSet], now: Date) -> some View {
        let long = shown.count > Self.lazyAfter
        let rows = ForEach(shown) {
            SetRow(group: $0, store: store, now: now, thumbnailHeight: layout.thumbnailHeight, narrow: layout.small)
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
        .scrollPosition($position)
        .modifier(SoftEnds())
        .onScrollPhaseChange { _, phase in onScrolling(phase != .idle) }
        .onDisappear { onScrolling(false) }
        .frame(height: long ? layout.listHeight : nil)
        .frame(maxHeight: layout.listHeight)
        .fixedSize(horizontal: false, vertical: true)
    }

    /// An update goes in where nobody sees it, so the shelf says so once, until it is answered.
    private func news(of version: String) -> some View {
        offer(layout.small ? "What’s new" : "What’s new in \(version)", symbol: "sparkles",
              help: "Snapario was updated. See what changed.", take: Updater.openNotes, turnDown: Updater.dismissNews)
    }

    /// Said once to people who had Snapario before it counted its users.
    private var counting: some View {
        offer(layout.small ? "Users counted" : "Snapario now counts its users", symbol: "person.2",
              help: "Without an ID, and nothing about you or your screenshots. Turn it off in Settings → Privacy.",
              take: {
                  UsageCount.shared.answered()
                  actions.privacy()
              }, turnDown: UsageCount.shared.answered)
    }

    /// Something to take up on the left, and the button that turns it down.
    private func offer(_ title: String, symbol: String, help: String, take: @escaping () -> Void, turnDown: @escaping () -> Void) -> some View {
        HStack(spacing: 6) {
            Button(action: take) { Label(title, systemImage: symbol).minimumScaleFactor(0.82) }
                .buttonStyle(.pill)
                .help(help)
            Spacer(minLength: 0)
            ShelfButton(title: "Dismiss", symbol: "xmark", action: turnDown)
        }
        .padding(.horizontal, ShelfLayout.inset).padding(.bottom, 6)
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
                    .help("Leave out")
                }
            }
        }
        .scrollIndicators(.hidden)
        .clipShape(.rect(cornerRadius: DragPreview.corner))
        let deselect = ShelfButton(title: "Deselect All", symbol: "xmark") { store.selected = [] }
        let actions = HStack(spacing: 6) {
            if PictureBoard.available(picked) {
                Button("Combine") { PictureBoardView.open(picked, store: store, compare: false) }
                    .buttonStyle(.pill)
            }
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
                    HStack(spacing: 6) { Spacer(minLength: 0); actions }
                }
            } else {
                HStack(spacing: 6) { deselect; strip; actions }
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
            ShelfButton(title: "Screenshot" + Shortcut.chosen(.capture).inBrackets, symbol: "camera", action: actions.capture)
            ShelfButton(title: "Record Video" + Shortcut.chosen(.record).inBrackets, symbol: "video", action: actions.record)
                .checkpoint("shelfVideo")
            ShelfButton(title: "More", symbol: "ellipsis", action: actions.more)
        }
        .overlay { if !layout.small { grabber } }
        .padding(.horizontal, ShelfLayout.inset)
        .frame(height: 40)
        .background(WindowDragArea())
    }

    /// Clears what was used, so the list does not fill up with it. Shown once a used set is
    /// no longer fresh.
    private var clearBar: some View {
        HStack {
            Spacer(minLength: 0)
            Button("Clear Used") { store.clearUsed() }
                .buttonStyle(.pill)
                .help("Clears the ones with a tick. Pinned ones stay.")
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
                .animation(.easeOut(duration: 0.12), value: hovering)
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
        // A hairline, as on the shelf's own pictures, so a white one keeps its edge on the glass.
        .overlay { RoundedRectangle(cornerRadius: Self.corner).strokeBorder(.separator, lineWidth: 0.5) }
        .contentShape(.rect)
        .task {
            guard item.awaitingCheck != true else { return }
            image = await ThumbnailCache.shared.preview(.init(url: item.url, kind: item.kind, hiding: item.covered, pixels: 96)).image
        }
    }
}
