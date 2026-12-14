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

    private init(store: ShelfStore, items: [ShelfItem], window: NSWindow) {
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
                LazyVGrid(columns: [GridItem(.adaptive(minimum: ids.count < 5 ? 360 : 240), spacing: 18)], spacing: 18) {
                    ForEach(ids, id: \.self) { id in
                        if let item = store.item(id) { Dressed(item: item, draft: draft) }
                    }
                }
                .padding(20)
            }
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
            thumbnail = await Task.detached { StyleLibrary.thumbnail(url, limit: 320) }.value
        }
        .alert("Couldn’t change the background. Select the pictures again on the shelf.", isPresented: $failed) { Button("OK") {} }
    }
}

/// One picture as it will look, notes and hidden parts included.
private struct Dressed: View {
    let item: ShelfItem
    let draft: CaptureFrame
    @State private var image: CGImage?

    var body: some View {
        var item = item
        item.frame = draft.applying(to: item.frame)
        let wanted = item
        return ZStack {
            if let image {
                Image(decorative: image, scale: 1).resizable().scaledToFit()
                    .clipShape(.rect(cornerRadius: 8))
                    .shadow(color: .black.opacity(0.16), radius: 10, y: 4)
            } else {
                ProgressView()
            }
        }
        .frame(maxWidth: .infinity).frame(height: 230)
        .task(id: wanted) {
            do { try await Task.sleep(for: .milliseconds(65)) } catch { return }
            let options = await ShelfExports.presentation(for: wanted)
            let made = await Task.detached(priority: .userInitiated) { Annotator.render(wanted, options)?.0 }.value
            if !Task.isCancelled { image = made }
        }
    }
}
