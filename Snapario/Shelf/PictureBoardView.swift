import SnaparioCore
import SwiftUI

struct PictureBoardView: View {
    private let store: ShelfStore
    private weak var window: NSWindow?
    @State private var ids: [UUID]
    @State private var mode: PictureBoard.Mode
    @State private var gap = 24
    @State private var paper = PictureBoard.Paper.dark
    @State private var divider = 0.5
    /// The arrow keys move the line while the picture has the keyboard.
    @FocusState private var steering: Bool
    @State private var rendered: PictureBoard.Request?
    @State private var result: PictureBoard.Result?
    @State private var saving = false
    @State private var failed = false

    init(store: ShelfStore, window: NSWindow?, ids: [UUID], mode: PictureBoard.Mode) {
        self.store = store
        self.window = window
        _ids = State(initialValue: ids)
        _mode = State(initialValue: mode)
    }

    static func open(_ items: [ShelfItem], store: ShelfStore, compare: Bool) {
        guard PictureBoard.available(items) else { return }
        Windows.shared.show(title: "Compare & Combine", size: CGSize(width: 940, height: 680)) { window in
            PictureBoardView(store: store, window: window, ids: items.map(\.id), mode: compare ? .wipe : .row)
        }
    }

    private var request: PictureBoard.Request? {
        let items = ids.compactMap(store.item)
        guard items.count == ids.count, PictureBoard.available(items) else { return nil }
        return .init(items: items, mode: mode, gap: gap, paper: paper)
    }

    var body: some View {
        let current = request
        VStack(spacing: 16) {
            Picker("Layout", selection: $mode) {
                ForEach(PictureBoard.Mode.allCases, id: \.self) { style in
                    if ids.count == 2 || (style != .wipe && style != .changes) {
                        Text(style.rawValue).tag(style)
                    }
                }
            }
            .labelsHidden().pickerStyle(.segmented).frame(maxWidth: 530)
            ZStack {
                // Takes all the room there is, whatever it holds.
                Color.clear
                if current == nil {
                    ContentUnavailableView("Pictures unavailable", systemImage: "photo.badge.exclamationmark",
                                           description: Text("Give it a moment, or select them again on the shelf."))
                } else if rendered != current {
                    ProgressView()
                } else if let result {
                    preview(result)
                } else {
                    ContentUnavailableView("Couldn’t read a picture", systemImage: "photo")
                }
            }
            HStack(spacing: 12) {
                if mode == .changes {
                    Image(systemName: "square.fill").foregroundStyle(Brand.orange)
                    if rendered == current, let count = result?.changes {
                        Text(count == 0 ? "They look the same" : "What changed is orange")
                    }
                } else if mode != .wipe {
                    Picker("Spacing", selection: $gap) {
                        Text("None").tag(0)
                        Text("Small").tag(12)
                        Text("Medium").tag(24)
                        Text("Large").tag(48)
                    }.fixedSize()
                    Picker("Background", selection: $paper) {
                        ForEach(PictureBoard.Paper.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }.fixedSize()
                }
                Spacer()
                Button(ids.count == 2 ? "Swap" : "Reverse", systemImage: "arrow.left.arrow.right") { ids.reverse() }
                    .buttonStyle(.quiet)
                if mode != .wipe {
                    Button("Save to Shelf") {
                        if let current, let result { save(result, for: current) }
                    }
                    .buttonStyle(.brand)
                    .disabled(result == nil || rendered != current || current == nil)
                }
            }
        }
        .disabled(saving)
        .padding(20)
        .frame(minWidth: 710, minHeight: 420)
        // The same quiet grey the editor shows a picture on, so a white one keeps its edge.
        .background(.background.secondary)
        .tint(Brand.orange)
        .task(id: current) {
            result = nil
            rendered = nil
            guard let current else { return }
            let work = Task.detached(priority: .userInitiated) { PictureBoard.render(current) }
            let value = await withTaskCancellationHandler(operation: { await work.value }, onCancel: { work.cancel() })
            guard !Task.isCancelled, current == request else { return }
            result = value
            rendered = current
        }
        .alert("Couldn’t save this picture", isPresented: $failed) {
            Button("OK") {}
        } message: { Text("Try again, or select them again on the shelf.") }
    }

    private func preview(_ result: PictureBoard.Result) -> some View {
        Image(decorative: result.image, scale: 1)
            .resizable().scaledToFit()
            .overlay {
                if let before = result.before {
                    GeometryReader { proxy in
                        let x = divider * proxy.size.width
                        ZStack(alignment: .leading) {
                            // Each name is on its own picture, so the line wipes it away with it.
                            Color.clear.overlay(alignment: .bottomTrailing) { tag(olderFirst ? "After" : "Before") }
                            Image(decorative: before, scale: 1).resizable()
                                .background(.background)
                                .overlay(alignment: .bottomLeading) { tag(olderFirst ? "Before" : "After") }
                                .mask(alignment: .leading) { Rectangle().frame(width: x) }
                            Rectangle().fill(Brand.orange).frame(width: 2)
                                .overlay {
                                    Image(systemName: "arrow.left.and.right")
                                        .font(.system(size: 12, weight: .bold))
                                        .foregroundStyle(.white).padding(8).background(Brand.orange, in: .circle)
                                        .overlay { Circle().strokeBorder(.white, lineWidth: 1.5) }
                                        .shadow(color: .black.opacity(0.25), radius: 4, y: 1)
                                }
                                .offset(x: x - 1)
                        }
                        .contentShape(.rect)
                        .gesture(DragGesture(minimumDistance: 0).onChanged {
                            divider = min(1, max(0, $0.location.x / max(1, proxy.size.width)))
                        })
                        .focusable()
                        .focused($steering)
                        .focusEffectDisabled()
                        .onKeyPress(keys: [.leftArrow, .rightArrow], phases: [.down, .repeat]) {
                            step($0.key == .leftArrow ? -0.02 : 0.02)
                            return .handled
                        }
                        .onAppear { steering = true }
                        .accessibilityElement()
                        .accessibilityLabel("Before and after")
                        .accessibilityValue(divider.formatted(.percent.precision(.fractionLength(0))))
                        .accessibilityAdjustableAction { step($0 == .decrement ? -0.1 : 0.1) }
                    }
                }
            }
            .asPrint()
    }

    private func step(_ by: Double) {
        divider = min(1, max(0, divider + by))
    }

    /// The names go by when the pictures were taken, whichever is on the left.
    private var olderFirst: Bool {
        let taken = ids.compactMap(store.item).map(\.createdAt)
        return taken.count < 2 || taken[0] <= taken[1]
    }

    private func tag(_ name: String) -> some View {
        Text(name)
            .font(.callout.weight(.semibold))
            .foregroundStyle(.white)
            .padding(.horizontal, 10)
            .padding(.vertical, 4)
            .background(.black.opacity(0.66), in: .capsule)
            .padding(12)
    }

    private func save(_ result: PictureBoard.Result, for snapshot: PictureBoard.Request) {
        saving = true
        Task {
            defer { saving = false }
            let data = await Task.detached(priority: .userInitiated) {
                result.image.encoded(as: .png, dpi: result.dpi)
            }.value
            let name = mode == .changes ? "Changes" : "Combined"
            guard snapshot == request, var item = ShelfDisk.keep(data, named: name, width: result.image.width, height: result.image.height)
            else { failed = true; return }
            item.guarded = snapshot.items.contains(where: \.keepsWordsIn)
            item.title = name
            item.setID = UUID()
            store.add(item)
            store.selected = []
            window?.close()
        }
    }
}
