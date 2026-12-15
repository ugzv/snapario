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
                                           description: Text("Wait for privacy checks to finish. If you removed a picture, select the remaining ones again."))
                } else if rendered != current {
                    ProgressView()
                } else if let result {
                    preview(result)
                } else {
                    ContentUnavailableView("Couldn’t read a picture", systemImage: "photo")
                }
            }
            HStack(spacing: 12) {
                if mode == .wipe {
                    Text("Show first picture")
                    Slider(value: $divider, in: 0...1).frame(maxWidth: 300).accessibilityLabel("Show first picture")
                    Text(divider, format: .percent.precision(.fractionLength(0))).monospacedDigit()
                } else if mode == .changes {
                    Image(systemName: "square.fill").foregroundStyle(Brand.orange)
                    if rendered == current, let count = result?.changes {
                        Text(count == 0 ? "No visible changes" : count == 1 ? "1 pixel changed" : "\(count.formatted()) pixels changed")
                    }
                } else {
                    Picker("Spacing", selection: $gap) {
                        Text("None").tag(0)
                        Text("Small").tag(12)
                        Text("Medium").tag(24)
                        Text("Large").tag(48)
                    }.fixedSize()
                    Picker("Canvas", selection: $paper) {
                        ForEach(PictureBoard.Paper.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                    }.fixedSize()
                }
                Spacer()
                Button(ids.count == 2 ? "Swap" : "Reverse", systemImage: "arrow.left.arrow.right") { ids.reverse() }
                    .buttonStyle(.quiet)
                if mode != .wipe {
                    Button("Save to Shelf") {
                        if let current, let result { save(result.image, for: current) }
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
        } message: { Text("Check that the originals are still available and try again.") }
    }

    private func preview(_ result: PictureBoard.Result) -> some View {
        Image(decorative: result.image, scale: 1)
            .resizable().scaledToFit()
            .overlay {
                if let before = result.before {
                    GeometryReader { proxy in
                        let x = divider * proxy.size.width
                        ZStack(alignment: .leading) {
                            Image(decorative: before, scale: 1).resizable()
                                .background(.background)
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
                    }
                }
            }
            .asPrint()
    }

    private func save(_ image: CGImage, for snapshot: PictureBoard.Request) {
        saving = true
        Task {
            defer { saving = false }
            let data = await Task.detached(priority: .userInitiated) {
                image.encoded(as: .png)
            }.value
            let name = mode == .changes ? "Changes" : "Combined captures"
            guard snapshot == request, var item = ShelfDisk.keep(data, named: name, width: image.width, height: image.height)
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
