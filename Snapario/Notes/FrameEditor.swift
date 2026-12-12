import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// A draft changes only the preview. Rendering uses the same pipeline as a drag.
struct FrameEditor: View {
    private let model: MarkupModel
    private weak var window: NSWindow?
    private let ids: [UUID]
    private let standalone: Bool
    @State private var draft: CaptureFrame
    @State private var index = 0
    @State private var rendered: ShelfItem?
    @State private var image: CGImage?
    @State private var fallback = false
    @State private var saving = false
    @State private var failure: String?
    @State private var subject: StyleSubject = .other
    @State private var compactInspector = false

    init(model: MarkupModel, window: NSWindow?, selection: [UUID]? = nil) {
        self.model = model
        self.window = window
        ids = selection ?? [model.item.id]
        standalone = selection != nil
        _draft = State(initialValue: model.store.item(model.item.id)?.frame ?? CaptureFrame())
    }

    static func open(_ items: [ShelfItem], store: ShelfStore) {
        guard let first = items.first else { return }
        let title = items.count == 1 ? "Style & Export" : "Style \(items.count) Pictures"
        let model = MarkupModel(item: first, store: store)
        Windows.shared.show(title: title, size: CGSize(width: 1010, height: 696)) { window in
            FrameEditor(model: model, window: window, selection: items.map(\.id))
        }
    }

    private struct PreviewKey: Equatable {
        let item: ShelfItem?
        let hasSiteIcon: Bool
    }

    private var request: ShelfItem? {
        guard var item = model.store.item(ids[index]), item.awaitingCheck != true else { return nil }
        item.frame = draft.applying(to: item.frame)
        return item
    }

    var body: some View {
        let item = request
        let saved = model.store.item(ids[0])?.frame ?? CaptureFrame()
        let recommendation = StyleSuggestions.design(subject, current: draft, variation: 0)
        let ready = rendered == item && item != nil && image != nil
        GeometryReader { room in
            let compact = room.size.width < 800
            HStack(spacing: 16) {
                VStack(spacing: 12) {
                    HStack(spacing: 6) {
                        Button("Preview Next Style", systemImage: "sparkles") {
                            draft = StyleSuggestions.next(subject, current: draft)
                        }
                        .help("Preview a different background and frame")
                        if !matchesRecommendation(recommendation) {
                            Button("Preview \(suggested)", systemImage: "wand.and.stars") {
                                draft = recommendation
                            }
                            .help("Preview the suggested style")
                            .transition(.opacity)
                        }
                        Spacer()
                        if draft != saved {
                            Button("Revert") { draft = saved }
                                .buttonStyle(.subtle)
                                .help("Restore the starting style")
                                .transition(.opacity)
                        }
                        if compact {
                            Button("Customize…", systemImage: "slider.horizontal.3") { compactInspector = true }
                                .popover(isPresented: $compactInspector) { inspector.frame(height: 476) }
                        }
                    }
                    .buttonStyle(.quiet)
                    .animation(.easeOut(duration: 0.15), value: draft == saved)
                    ZStack {
                        RoundedRectangle(cornerRadius: 16).fill(.primary.opacity(0.05))
                        if item == nil {
                            Text("Picture unavailable")
                        } else if let image, rendered?.id == item?.id, rendered?.covered == item?.covered {
                            Image(decorative: image, scale: 1).resizable().scaledToFit().padding(16)
                        } else if rendered != item {
                            ProgressView()
                        } else { Text("Check the canvas size and any imported images.") }
                    }
                    HStack(spacing: 8) {
                        if ids.count > 1 {
                            Button("Previous", systemImage: "chevron.left") { index -= 1 }
                                .labelStyle(.iconOnly).disabled(index == 0)
                            Text("\(index + 1) of \(ids.count)").monospacedDigit()
                            Button("Next", systemImage: "chevron.right") { index += 1 }
                                .labelStyle(.iconOnly).disabled(index == ids.count - 1)
                        }
                        Spacer()
                        Group {
                            if ready, let image {
                                Text("\(previewName) · \(image.width) × \(image.height) px")
                            } else if item != nil && rendered != item {
                                Text("Updating preview…")
                            } else {
                                Text(previewName)
                            }
                        }
                        .font(.callout).monospacedDigit().foregroundStyle(.secondary)
                        Spacer()
                    }
                    .buttonStyle(.quiet)
                    .frame(height: 28)
                    HStack {
                        Menu {
                            Button("PNG · Lossless") { save(as: .png) }
                            Button("JPEG · Compressed") { save(as: .jpeg) }
                        } label: { MenuLabel(title: "Save As…", symbol: "square.and.arrow.down") }
                        .menuStyle(.button).menuIndicator(.hidden).buttonStyle(.quiet).fixedSize().disabled(!ready)
                        .help("Save the preview to a file without changing the shelf")
                        Spacer()
                        Button("Cancel") { close() }.keyboardShortcut(.cancelAction).buttonStyle(.quiet)
                        Button(ids.count == 1 ? "Apply Style" : "Apply to All") {
                            if standalone {
                                guard model.store.applyStyle(draft, to: ids) else {
                                    failure = "Couldn’t apply the style. Select the pictures again on the shelf."
                                    return
                                }
                            } else if draft != saved {
                                model.apply(draft)
                                model.store.show(toast: "Style applied to the shared copy.")
                            }
                            close()
                        }
                        .checkpoint("applyStyle")
                        .keyboardShortcut(.defaultAction)
                        .buttonStyle(.brand)
                        .disabled(!ready)
                    }
                }
                if !compact { inspector }
            }
        }
        .padding(18)
        .tint(Brand.orange)
        .disabled(saving)
        .task(id: model.store.item(ids[index])) {
            guard let item = model.store.item(ids[index]) else { return }
            subject = StyleSuggestions.local(item)
            let recommended = await StyleSuggestions.recommendation(for: item)
            if !Task.isCancelled { subject = recommended }
        }
        .task(id: PreviewKey(item: item, hasSiteIcon: item?.sourceHost.flatMap { Favicons.shared.images[$0] } != nil)) {
            guard let item else { image = nil; rendered = nil; return }
            do { try await Task.sleep(for: .milliseconds(65)) } catch { return }
            let options = await ShelfExports.presentation(for: item)
            guard !Task.isCancelled else { return }
            let result = await Task.detached(priority: .userInitiated) { Annotator.render(item, options)?.0 }.value
            guard !Task.isCancelled, item == request else { return }
            image = result
            fallback = draft.background == .desktop && options.wallpaper == nil
            rendered = item
        }
        .alert(failure ?? "", isPresented: Binding(get: { failure != nil }, set: { if !$0 { failure = nil } })) {
            Button("OK") {}
        }
    }

    private func matchesRecommendation(_ recommendation: CaptureFrame) -> Bool {
        var current = draft
        current.variation = recommendation.variation
        return current == recommendation
    }

    private var previewName: String {
        if draft.agent == true { return "Agent copy" }
        if draft.background == .desktop && fallback { return "Studio (wallpaper unavailable)" }
        return draft.background.rawValue.capitalized
    }

    private var suggested: String {
        switch subject {
        case .code: "Developer"
        case .product: "Product"
        case .mobileScreen: "Device Frame"
        case .errorMessage: "Documentation"
        case .other: "Adaptive"
        }
    }

    private var inspector: some View { StyleControls(frame: $draft, footer: request?.strip != nil) }

    private func close() {
        if standalone { window?.close() } else { model.styling = false }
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
                else {
                    failure = "Choose a new file outside the Snapario library."
                    return
                }
                let data = await Task.detached(priority: .userInitiated) { image.encoded(as: type) }.value
                guard snapshot == request else {
                    failure = "The picture changed. Check the preview and save again."
                    return
                }
                guard let data else {
                    failure = "Couldn’t create the picture. Try another format."
                    return
                }
                do { try data.write(to: url, options: .atomic) }
                catch { failure = "Couldn’t save the picture. \(error.localizedDescription)" }
            }
        }
    }
}
