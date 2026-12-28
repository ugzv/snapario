import SnaparioCore
import SwiftUI

/// Several pictures as one, on a background, just as it will be shared: beside each other, or two
/// of them compared. It has the editor's layout, so what was learned there works here too.
struct PictureBoardView: View {
    private let store: ShelfStore
    private weak var window: NSWindow?
    @State private var ids: [UUID]
    @State private var mode: PictureBoard.Mode
    @State private var look = Self.initialLook
    @State private var divider = 0.5
    /// How wide the compared pictures are on screen.
    @State private var shown: CGFloat = 0
    /// The arrow keys move the line while the picture has the keyboard.
    @FocusState private var steering: Bool
    @State private var board: Board?
    @State private var stage: Stage?
    @State private var pixels = 0
    @State private var hovering: PictureBoard.Mode?
    @State private var saving = false
    @State private var failed = false
    @Environment(\.displayScale) private var density

    /// The pictures put together, not on a background yet.
    private struct Board {
        let request: PictureBoard.Request
        let result: PictureBoard.Result?
        let small: CGImage?
    }

    /// The board on its background, and where on it the pictures are, in shares from the top left.
    private struct Stage {
        let request: PictureBoard.Request
        let image: CGImage
        let place: CGRect
    }

    private struct StageKey: Equatable {
        let board: PictureBoard.Request?
        let look: CaptureFrame
        let pixels: Int
    }

    /// Nothing to say in a caption: the pictures may come from anywhere.
    private static var initialLook: CaptureFrame {
        var look = CaptureFrame(.adaptive)
        look.footer = false
        return look
    }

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
        return .init(items: items, mode: mode, rounding: look.rounding)
    }

    var body: some View {
        let current = request
        ZStack {
            // Takes all the room there is, whatever it holds.
            Color.clear
            if current == nil {
                ContentUnavailableView("Pictures unavailable", systemImage: "photo.badge.exclamationmark",
                                       description: Text("Give it a moment, or select them again on the shelf."))
            } else if let board, board.request == current, board.result == nil {
                ContentUnavailableView("Couldn’t read a picture", systemImage: "photo")
            } else if let stage, let result = board?.result, stage.request.mode == mode {
                preview(stage, result)
            } else {
                ProgressView()
            }
        }
        .onGeometryChange(for: Int.self) { [density] in Int(max($0.size.width, $0.size.height) * density) } action: { pixels = $0 }
        .padding(.horizontal, 24)
        .padding(.top, 8)
        .safeAreaInset(edge: .top, spacing: 4) { actions(current).padding(.horizontal, 16).padding(.top, 6) }
        .safeAreaInset(edge: .bottom, spacing: 14) {
            VStack(spacing: 12) {
                LookRow(frame: $look, thumbnail: board?.small)
                layouts
            }
            .padding(.horizontal, 16).padding(.bottom, 14)
        }
        .disabled(saving)
        .frame(minWidth: 710, minHeight: 480)
        .background(.background.secondary)
        .tint(Brand.orange)
        .task(id: current) {
            guard let current else { board = nil; return }
            let work = Task.detached(priority: .userInitiated) {
                let result = PictureBoard.render(current)
                let small = result.map { $0.colors ?? $0.image }.flatMap { $0.scaled(by: min(1, 480 / CGFloat(max($0.width, $0.height)))) }
                return Board(request: current, result: result, small: small)
            }
            let made = await withTaskCancellationHandler(operation: { await work.value }, onCancel: { work.cancel() })
            if !Task.isCancelled, current == request { board = made }
        }
        .task(id: StageKey(board: board?.request, look: look, pixels: pixels)) {
            guard let board, let result = board.result, pixels > 0 else { return }
            let (item, limit) = (dressed(result), pixels)
            let options = await ShelfExports.presentation(for: item)
            let made = await Task.detached(priority: .userInitiated) {
                Annotator.stage(item, options, example: result.image, colors: result.colors, longSide: limit)
            }.value
            guard !Task.isCancelled, let made else { return }
            stage = Stage(request: board.request, image: made.image, place: made.place)
        }
        .alert("Couldn’t save this picture", isPresented: $failed) {
            Button("OK") {}
        } message: { Text("Try again, or select them again on the shelf.") }
    }

    /// The board as the shelf will have it, to be drawn the way everything on the shelf is.
    private func dressed(_ result: PictureBoard.Result) -> ShelfItem {
        var item = ShelfItem(url: ShelfDisk.captures, kind: .image, source: .snapario, createdAt: Date(),
                             pixelWidth: result.image.width, pixelHeight: result.image.height, ownsFile: false)
        item.frame = look
        // Each picture's corners are rounded already.
        item.frame?.rounding = nil
        return item
    }

    // MARK: Controls

    private func actions(_ current: PictureBoard.Request?) -> some View {
        HStack(spacing: 6) {
            Button(ids.count == 2 ? "Swap" : "Reverse", systemImage: mode == .column ? "arrow.up.arrow.down" : "arrow.left.arrow.right") { ids.reverse() }
                .buttonStyle(.quiet)
            Spacer(minLength: 4)
            Button("Copy & Close") {
                if let board, let result = board.result { save(result, for: board.request) }
            }
            .keyboardShortcut(.return, modifiers: .command)
            .buttonStyle(.brand)
            .disabled(board?.result == nil || board?.request != current)
        }
        .overlay {
            // Any change shows by itself.
            if mode == .changes, board?.result?.changes == 0 {
                Text("They look the same.").font(.callout).foregroundStyle(.secondary)
            }
        }
    }

    /// The ways to put them together, like the editor's tools: comparing two, then showing all.
    private var layouts: some View {
        HStack(spacing: 2) {
            if ids.count == 2 {
                layout(.wipe)
                layout(.changes)
                Divider().frame(height: 26).padding(.horizontal, 5)
            }
            layout(.row)
            layout(.column)
            // Two in a grid are two side by side.
            if ids.count > 2 { layout(.grid) }
        }
        .padding(5)
        .glassEffect(.regular, in: .rect(cornerRadius: 18))
    }

    private func layout(_ way: PictureBoard.Mode) -> some View {
        let selected = mode == way
        return Button { mode = way } label: {
            VStack(spacing: 4) {
                way.icon.view(size: 20).frame(height: 19)
                Text(way.rawValue).font(.caption.weight(.medium)).lineLimit(1)
            }
            .foregroundStyle(selected ? Color.white : Color.primary)
            .frame(width: 78, height: 46)
            .background(selected ? Brand.orange : Color.primary.opacity(hovering == way ? 0.08 : 0), in: .rect(cornerRadius: 13))
            .contentShape(.rect)
            .animation(.easeOut(duration: 0.12), value: hovering)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 ? way : nil }
        .accessibilityAddTraits(selected ? .isSelected : [])
    }

    // MARK: The picture

    private func preview(_ stage: Stage, _ result: PictureBoard.Result) -> some View {
        Image(decorative: stage.image, scale: 1)
            .resizable().scaledToFit()
            .overlay {
                if mode == .wipe, let before = result.before {
                    GeometryReader { proxy in
                        let place = CGRect(x: stage.place.minX * proxy.size.width, y: stage.place.minY * proxy.size.height,
                                           width: stage.place.width * proxy.size.width, height: stage.place.height * proxy.size.height)
                        slider(before).frame(width: place.width, height: place.height).offset(x: place.minX, y: place.minY)
                    }
                }
            }
            .asPrint()
    }

    /// One picture over the other, up to a line to drag.
    private func slider(_ before: CGImage) -> some View {
        GeometryReader { proxy in
            let x = divider * proxy.size.width
            ZStack(alignment: .leading) {
                // Each name is on its own picture, so the line wipes it away with it.
                Color.clear.overlay(alignment: .bottomTrailing) { tag(olderFirst ? "After" : "Before") }
                Image(decorative: before, scale: 1).resizable()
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
            .onGeometryChange(for: CGFloat.self, of: \.size.width) { shown = $0 }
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
            .font(.caption.weight(.semibold))
            .foregroundStyle(.white)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(.black.opacity(0.6), in: .capsule)
            .padding(10)
    }

    /// The slider as it stands on screen, but for its handle.
    private func split(_ result: PictureBoard.Result) -> CGImage? {
        guard shown > 0 else { return nil }
        let unit = CGFloat(result.image.width) / shown
        func drawn(_ name: String) -> CGImage? {
            let renderer = ImageRenderer(content: tag(name))
            renderer.scale = unit
            return renderer.cgImage
        }
        return PictureBoard.split(result, at: divider, unit: unit, left: drawn(olderFirst ? "Before" : "After"), right: drawn(olderFirst ? "After" : "Before"))
    }

    /// Two compared go to the shelf with their background in the picture: made again from the
    /// picture alone, it would take its colours from the line or the outlines.
    private func save(_ result: PictureBoard.Result, for snapshot: PictureBoard.Request) {
        guard let made = snapshot.mode == .wipe ? split(result) : result.image else { failed = true; return }
        let shape = dressed(result)
        saving = true
        Task {
            defer { saving = false }
            let options = await ShelfExports.presentation(for: shape)
            let (data, size) = await Task.detached(priority: .userInitiated) {
                let whole = result.colors == nil ? made : Annotator.stage(shape, options, example: made, colors: result.colors)?.image
                return (whole?.encoded(as: .png, dpi: result.dpi), whole.map { ($0.width, $0.height) } ?? (0, 0))
            }.value
            let name = switch snapshot.mode {
            case .wipe: "Before and After"
            case .changes: "Changes"
            default: "Combined"
            }
            guard snapshot == request, var item = ShelfDisk.keep(data, named: name, width: size.0, height: size.1)
            else { failed = true; return }
            item.guarded = snapshot.items.contains(where: \.keepsWordsIn)
            item.title = name
            item.setID = UUID()
            item.frame = shape.frame
            if result.colors != nil {
                item.frame = CaptureFrame(.clean)
                item.frame?.footer = false
            }
            store.add(item)
            store.selected = []
            store.copyFinishedPicture(of: item.id)
            window?.close()
        }
    }
}

private extension PictureBoard.Mode {
    var icon: Icon {
        switch self {
        case .wipe: .slider
        case .changes: .changes
        case .row: .row
        case .column: .column
        case .grid: .grid
        }
    }
}
