import SnaparioCore
import SwiftUI

struct SharingSettings: View {
    let store: ShelfStore
    private let library = StyleLibrary.shared
    @State private var editing: StyleLibrary.Slot?
    @AppStorage(Setting.frameWindowCaptures) private var wallpaper = true
    @AppStorage(Setting.smartFrames) private var smartFrames = true
    @AppStorage(Setting.contextStrip) private var strip = true
    @AppStorage(Setting.blendStrip) private var blendStrip = true
    @AppStorage(Setting.branding) private var logo = true
    @AppStorage(Setting.shrinkCaptures) private var shrink = true

    var body: some View {
        Section {
            ForEach(StyleLibrary.Slot.allCases) { slot in
                HStack(spacing: 12) {
                    Image(systemName: icon(slot)).foregroundStyle(Brand.orange)
                        .font(.title3).frame(width: 26)
                    Text(slot.rawValue)
                    Spacer()
                    Menu(summary(slot, library.defaultFrame(for: slot))) {
                        Button("Automatic") { reset(slot) }
                        Divider()
                        ForEach(CaptureFrame.looks, id: \.self) { look in
                            Button(look.title) { library.setDefault(CaptureFrame(look), for: slot) }
                        }
                        if !library.presets.isEmpty {
                            Section("Presets") {
                                ForEach(library.presets) { preset in
                                    Button(preset.name) { library.setDefault(preset.frame, for: slot) }
                                }
                            }
                        }
                        Divider()
                        Button("Customize…") { editing = slot }
                    }
                    .fixedSize()
                }
            }
        } header: {
            Text("Background for new captures")
        } footer: {
            Text("Adaptive uses colors from the picture. Wallpaper saves a copy of yours on this Mac.")
        }
        .sheet(item: $editing) { slot in
            DefaultStyleEditor(slot: slot, initial: library.defaultFrame(for: slot) ?? automatic(slot))
        }

        Section("Presentation") {
            Toggle(isOn: $strip) {
                Text("Show info strip")
                Text("Show the source, title, project and time when they fit.")
            }
            .onChange(of: strip) { store.refreshAllExports() }
            Toggle(isOn: $blendStrip) {
                Text("Blend info strip into background")
                Text("A picture with no background keeps a separate strip.")
            }
            .onChange(of: blendStrip) { store.refreshAllExports() }
            Toggle("Show Snapario logo in the strip", isOn: Binding(
                get: { strip && logo }, set: { logo = $0 }
            ))
            .disabled(!strip)
            .onChange(of: logo) { store.refreshAllExports() }
        }
        Section {
            Toggle(isOn: $shrink) {
                Text("Shrink large screenshots")
                Text("Limit the longer side to \(Annotator.maxLongSide) pixels.")
            }
        } header: {
            Text("Agent copies")
        } footer: {
            Text("Agent copies include notes and keep private areas covered. They omit backgrounds, watermarks and the info strip.")
        }
    }

    private func icon(_ slot: StyleLibrary.Slot) -> String {
        switch slot {
        case .window: "macwindow"
        case .selection: "rectangle.dashed"
        case .plain: "crop"
        }
    }

    private func automatic(_ slot: StyleLibrary.Slot) -> CaptureFrame {
        switch slot {
        case .window: CaptureFrame(wallpaper ? .desktop : .clean)
        case .selection: CaptureFrame(smartFrames ? .adaptive : .clean)
        case .plain: CaptureFrame()
        }
    }

    private func reset(_ slot: StyleLibrary.Slot) {
        if slot == .window { wallpaper = true }
        if slot == .selection { smartFrames = true }
        library.setDefault(nil, for: slot)
    }

    private func summary(_ slot: StyleLibrary.Slot, _ saved: CaptureFrame?) -> String {
        if let saved {
            if let preset = library.presets.first(where: { $0.frame == saved }) { return preset.name }
            let name = library.assets.first { $0.id == saved.wallpaper }?.name ?? saved.background.title
            let shape = saved.canvas ?? .original
            return shape == .original ? name : "\(name) · \(shape.rawValue)"
        }
        return "Automatic · " + automatic(slot).background.title
    }
}

private struct DefaultStyleEditor: View {
    let slot: StyleLibrary.Slot
    @Environment(\.dismiss) private var dismiss
    @State private var frame: CaptureFrame
    @State private var sample: CGImage?
    @State private var preview: CGImage?
    @State private var ready = false
    @State private var fallback = false
    @State private var example = ShelfItem(url: URL(fileURLWithPath: "/"), kind: .image, source: .snapario,
                                          createdAt: Date(), sourceApp: "Weather", pixelWidth: 840, pixelHeight: 420)

    init(slot: StyleLibrary.Slot, initial: CaptureFrame) {
        self.slot = slot
        _frame = State(initialValue: initial)
    }

    var body: some View {
        HStack(spacing: 18) {
            VStack(spacing: 16) {
                Text(slot.rawValue).font(.title2.bold())
                ZStack {
                    RoundedRectangle(cornerRadius: 16).fill(.black.opacity(0.06))
                    if let preview { Image(decorative: preview, scale: 2).resizable().scaledToFit().padding(12) }
                    else if ready { Text("Check the canvas size and any imported images.") }
                    else { ProgressView() }
                }
                Text(fallback ? "Wallpaper unavailable. Showing Adaptive instead." : "Sample screenshot")
                    .font(.caption).foregroundStyle(.secondary)
                HStack {
                    Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction)
                    Spacer()
                    Button("Set Default") {
                        StyleLibrary.shared.setDefault(frame, for: slot)
                        if StyleLibrary.shared.error == nil { dismiss() }
                    }
                    .buttonStyle(.borderedProminent).keyboardShortcut(.defaultAction)
                    .disabled(!ready || preview == nil)
                }
            }
            ScrollView {
                VStack(spacing: 16) {
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 8), count: 4), spacing: 10) {
                        LookTiles(frame: $frame, thumbnail: sample)
                    }
                    StyleControls(frame: $frame, isDefault: true)
                }
                .padding(4)
            }
            .scrollIndicators(.never)
            .frame(width: 306)
        }
        .padding(20).frame(width: 732, height: 548)
        .background(.background)
        .tint(Brand.orange)
        .task(id: frame) {
            ready = false
            if sample == nil {
                let renderer = ImageRenderer(content: sampleCard)
                renderer.scale = 2
                sample = renderer.cgImage
                example.title = "Ljubljana"
            }
            guard let sample else { return }
            do { try await Task.sleep(for: .milliseconds(65)) } catch { return }
            var item = example
            var card = ScreenBox(CGRect(x: 0, y: 0, width: 420, height: 210), .surface)
            card.cornerRadius = 18
            item.frame = frame.applying(to: .selection(card))
            let options = await ShelfExports.presentation(for: item)
            let current = item
            guard !Task.isCancelled else { return }
            let result = await Task.detached { Annotator.render(current, options, example: sample)?.0 }.value
            guard !Task.isCancelled else { return }
            fallback = frame.background == .desktop && options.wallpaper == nil
            preview = result
            ready = true
        }
    }

    private var sampleCard: some View {
        VStack(alignment: .leading, spacing: 10) {
            Label("Ljubljana", systemImage: "location.fill").font(.title2.weight(.semibold))
            HStack {
                Text("21°").font(.system(size: 66, weight: .light))
                Spacer()
                Image(systemName: "cloud.sun.fill").symbolRenderingMode(.multicolor).font(.system(size: 65))
            }
            Text("Partly cloudy    H 24°    L 14°").font(.body.weight(.medium))
        }
        .foregroundStyle(.white).padding(24).frame(width: 420, height: 210)
        .background(.linearGradient(colors: [Color(red: 0.21, green: 0.39, blue: 0.67), .indigo], startPoint: .top, endPoint: .bottom))
    }
}
