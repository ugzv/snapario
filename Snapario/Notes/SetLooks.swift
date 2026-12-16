import SnaparioCore
import SwiftUI

/// One background for several pictures. Nothing changes on the shelf until it is applied.
struct SetLooks: View {
    private let store: ShelfStore
    private let ids: [UUID]
    private weak var window: NSWindow?
    @State private var draft: CaptureFrame
    @State private var thumbnail: CGImage?
    @State private var failed = false

    init(store: ShelfStore, items: [ShelfItem], window: NSWindow?) {
        self.store = store
        self.window = window
        ids = items.map(\.id)
        _draft = State(initialValue: items.first?.frame ?? CaptureFrame())
    }

    /// One picture gets the editor, where its background can be changed along with the rest.
    static func open(_ items: [ShelfItem], store: ShelfStore) {
        guard let first = items.first else { return }
        guard items.count > 1 else { return MarkerEditor.open(store.item(first.id) ?? first, store: store, tool: .background) }
        Windows.shared.show(title: "Background for \(items.count) Pictures", size: CGSize(width: 920, height: 640)) { window in
            SetLooks(store: store, items: items, window: window)
        }
    }

    var body: some View {
        VStack(spacing: 16) {
            ScrollView {
                // Two or four share two columns. Three, and more than four, go three across,
                // so a set of three is all in view.
                LazyVGrid(columns: [GridItem(.adaptive(minimum: ids.count == 3 || ids.count > 4 ? 240 : 360), spacing: 18)], spacing: 18) {
                    ForEach(ids, id: \.self) { id in
                        if let item = store.item(id) { Dressed(item: item, draft: draft) }
                    }
                }
                .padding(20)
            }
            // A few pictures sit in the middle of the room, not at its top.
            .defaultScrollAnchor(.center, for: .alignment)
            LookRow(frame: $draft, thumbnail: thumbnail)
            HStack {
                Spacer()
                Button("Cancel") { window?.close() }.keyboardShortcut(.cancelAction).buttonStyle(.quiet)
                Button("Apply to All") {
                    if store.applyStyle(draft, to: ids) { window?.close() } else { failed = true }
                }
                .checkpoint("applyStyle")
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.brand)
            }
            .padding(.horizontal, 20)
        }
        .padding(.bottom, 18)
        .background(.background.secondary)
        .tint(Brand.orange)
        .task {
            guard let url = ids.first.flatMap(store.item)?.url else { return }
            thumbnail = await Task.detached { Upright.image(at: url, limit: 320) }.value
        }
        .alert("Couldn’t change the background. Select the pictures again on the shelf.", isPresented: $failed) { Button("OK") {} }
    }
}

/// One picture as it will look, notes and hidden parts included.
private struct Dressed: View {
    let item: ShelfItem
    let draft: CaptureFrame
    @State private var image: CGImage?
    @State private var pixels = 0
    @Environment(\.displayScale) private var scale

    private struct Request: Equatable {
        let item: ShelfItem
        let pixels: Int
    }

    var body: some View {
        var item = item
        item.frame = draft.applying(to: item.frame)
        let wanted = item
        return ZStack {
            if let image {
                Image(decorative: image, scale: 1).resizable().scaledToFit()
                    .asPrint()
            } else {
                ProgressView()
            }
        }
        .frame(maxWidth: .infinity).frame(height: 230)
        .onGeometryChange(for: Int.self) { [scale] proxy in
            Int(ceil(max(proxy.size.width, proxy.size.height) * scale))
        } action: { pixels = $0 }
        .task(id: Request(item: wanted, pixels: pixels)) {
            let limit = pixels
            guard limit > 0 else { return }
            do { try await Task.sleep(for: .milliseconds(65)) } catch { return }
            let options = await ShelfExports.presentation(for: wanted)
            let made = await Preview.shared.render(wanted, options, limit: limit)
            if !Task.isCancelled { image = made }
        }
    }

    /// Only one full-size source at a time, even when a slider changes the whole grid.
    private actor Preview {
        static let shared = Preview()

        func render(_ item: ShelfItem, _ options: Annotator.Options, limit: Int) -> CGImage? {
            guard !Task.isCancelled else { return nil }
            return Annotator.render(item, options, longSide: limit)?.0
        }
    }
}
