import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// A draft changes only the preview. Rendering uses the same pipeline as a drag.
struct FrameEditor: View {
    let model: MarkupModel
    weak var window: NSWindow?
    @State private var draft: CaptureFrame
    @State private var rendered: ShelfItem?
    @State private var image: CGImage?
    @State private var fallback = false
    @State private var saving = false
    @State private var failure = false

    init(model: MarkupModel, window: NSWindow?) {
        self.model = model
        self.window = window
        _draft = State(initialValue: model.store.item(model.item.id)?.frame ?? CaptureFrame())
    }

    private var request: ShelfItem? {
        guard var item = model.store.item(model.item.id), item.awaitingCheck != true else { return nil }
        item.frame = draft
        return item
    }

    var body: some View {
        let item = request
        let ready = rendered == item && item != nil && image != nil
        VStack(spacing: 14) {
            Picker("Background", selection: $draft.background) {
                Label("Clean", systemImage: "rectangle").tag(CaptureFrame.Background.clean)
                Label("Desktop", systemImage: "desktopcomputer").tag(CaptureFrame.Background.desktop)
                Label("Studio", systemImage: "paintpalette").tag(CaptureFrame.Background.studio)
            }
            .labelsHidden().pickerStyle(.segmented).frame(maxWidth: 380)
            ZStack {
                RoundedRectangle(cornerRadius: 16).fill(.black.opacity(0.08))
                if item == nil {
                    Text("Picture unavailable")
                } else if rendered != item {
                    ProgressView()
                } else if let image {
                    Image(decorative: image, scale: 1).resizable().scaledToFit().padding(16)
                } else {
                    Text("Couldn’t render this picture.")
                }
            }
            if ready, let image {
                Text("\(image.width) × \(image.height) px" + (fallback ? " · Wallpaper unavailable, using Studio" : ""))
                    .font(.caption).monospacedDigit().foregroundStyle(.secondary)
            }
            HStack(spacing: 12) {
                if draft.background != .clean {
                    Picker("Padding", selection: $draft.padding) {
                        Text("Compact").tag(CaptureFrame.Padding.compact)
                        Text("Regular").tag(CaptureFrame.Padding.regular)
                        Text("Spacious").tag(CaptureFrame.Padding.spacious)
                    }.fixedSize()
                    Toggle("Shadow", isOn: $draft.shadow)
                }
                if item?.strip != nil {
                    Menu("Footer", systemImage: "text.below.photo") {
                        Picker("Info strip", selection: $draft.footer) {
                            Text("Automatic").tag(nil as Bool?)
                            Text("Show").tag(true as Bool?)
                            Text("Hide").tag(false as Bool?)
                        }
                        Picker("Snapario logo", selection: $draft.branding) {
                            Text("Use default").tag(nil as Bool?)
                            Text("Show").tag(true as Bool?)
                            Text("Hide").tag(false as Bool?)
                        }.disabled(draft.footer == false)
                    }.fixedSize()
                }
            }
            HStack {
                Menu("Save As…", systemImage: "square.and.arrow.down") {
                    Button("PNG · Lossless") { save(as: .png) }
                    Button("JPEG · Compressed") { save(as: .jpeg) }
                }.fixedSize().disabled(!ready)
                Spacer()
                Button("Cancel") { model.styling = false }.keyboardShortcut(.cancelAction)
                Button("Apply") {
                    model.apply(draft)
                    model.styling = false
                }
                .checkpoint("applyStyle")
                .keyboardShortcut(.defaultAction)
                .buttonStyle(.glassProminent)
                .disabled(!ready)
            }
        }
        .padding(18)
        .tint(Brand.orange)
        .disabled(saving)
        .task(id: item) {
            rendered = nil
            image = nil
            guard let item else { return }
            let options = await ShelfExports.presentation(for: item)
            guard !Task.isCancelled else { return }
            let result = await Task.detached(priority: .userInitiated) { Annotator.render(item, options)?.0 }.value
            guard !Task.isCancelled, item == request else { return }
            image = result
            fallback = draft.background == .desktop && options.wallpaper == nil
            rendered = item
        }
        .alert("Couldn’t save the picture", isPresented: $failure) {
            Button("OK") {}
        } message: { Text("Check the picture and choose a location outside the Snapario library.") }
    }

    private func save(as type: UTType) {
        guard let window, let snapshot = request, snapshot == rendered, let image else { return }
        let panel = NSSavePanel()
        panel.allowedContentTypes = [type]
        panel.nameFieldStringValue = snapshot.outgoingName + (type == .jpeg ? ".jpg" : ".png")
        saving = true
        panel.beginSheetModal(for: window) { response in
            guard response == .OK, let url = panel.url else { saving = false; return }
            Task {
                defer { saving = false }
                let destination = url.resolvingSymlinksInPath().standardizedFileURL
                let library = ShelfDisk.folder.resolvingSymlinksInPath().standardizedFileURL
                guard !destination.path.hasPrefix(library.path + "/"),
                      !model.store.items.contains(where: { $0.url.resolvingSymlinksInPath().standardizedFileURL == destination })
                else { failure = true; return }
                let data = await Task.detached(priority: .userInitiated) { image.encoded(as: type) }.value
                guard let data, snapshot == request else { failure = true; return }
                do { try data.write(to: url, options: .atomic) }
                catch { failure = true }
            }
        }
    }
}
