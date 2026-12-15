import SnaparioCore
import SwiftUI

struct SharingSettings: View {
    let store: ShelfStore
    private let library = StyleLibrary.shared
    @State private var editing: StyleLibrary.Slot?
    @AppStorage(Setting.contextStrip) private var strip = true
    @AppStorage(Setting.blendStrip) private var blendStrip = true
    @AppStorage(Setting.branding) private var logo = true

    var body: some View {
        Section {
            ForEach(StyleLibrary.Slot.allCases) { slot in
                HStack(spacing: 12) {
                    Image(systemName: icon(slot)).foregroundStyle(Brand.orange)
                        .font(.title3).frame(width: 26)
                    Text(slot.rawValue)
                    Spacer()
                    // The background itself, small, so the choice shows without reading it.
                    LookSwatch(frame: library.defaultFrame(for: slot) ?? slot.automatic, thumbnail: nil)
                        .frame(width: 34, height: 22)
                        .clipShape(.rect(cornerRadius: 5))
                        .overlay { RoundedRectangle(cornerRadius: 5).strokeBorder(.primary.opacity(0.1)) }
                        .accessibilityHidden(true)
                    Menu(summary(slot, library.defaultFrame(for: slot))) {
                        Button("Automatic") { library.setDefault(nil, for: slot) }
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
                    // One width for the usual names, so the swatches line up down the rows.
                    .frame(minWidth: 190, alignment: .trailing)
                }
            }
        } header: {
            Text("Background for new captures")
        } footer: {
            Text("Adaptive uses colors from the picture. Wallpaper saves a copy of yours on this Mac.")
        }
        .sheet(item: $editing) { slot in
            DefaultStyleEditor(slot: slot, initial: library.defaultFrame(for: slot) ?? slot.automatic)
        }

        Section("Info strip") {
            Toggle(isOn: $strip) {
                Text("Show info strip")
                Text("Show the source, title, project and time when they fit.")
            }
            .onChange(of: strip) { store.refreshAllExports() }
            if strip {
                Toggle(isOn: $blendStrip) {
                    Text("Blend into the background")
                    Text("A picture with no background keeps a separate strip.")
                }
                .onChange(of: blendStrip) { store.refreshAllExports() }
                Toggle("Show the Snapario logo", isOn: $logo)
                    .onChange(of: logo) { store.refreshAllExports() }
            }
        }
    }

    private func icon(_ slot: StyleLibrary.Slot) -> String {
        switch slot {
        case .window: "macwindow"
        case .selection: "rectangle.dashed"
        case .plain: "crop"
        }
    }

    private func summary(_ slot: StyleLibrary.Slot, _ saved: CaptureFrame?) -> String {
        if let saved {
            if let preset = library.presets.first(where: { $0.frame == saved }) { return preset.name }
            let name = library.assets.first { $0.id == saved.wallpaper }?.name ?? saved.background.title
            let shape = saved.canvas ?? .original
            return shape == .original ? name : "\(name) · \(shape.rawValue)"
        }
        return "Automatic · " + slot.automatic.background.title
    }
}

struct DefaultStyleEditor: View {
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
        VStack(spacing: 16) {
            HStack(spacing: 18) {
                VStack(alignment: .leading, spacing: 12) {
                    VStack(alignment: .leading, spacing: 2) {
                        Text(slot.rawValue).font(.title2.bold())
                        Text(fallback ? "Wallpaper unavailable. Showing Adaptive instead." : "How new captures of this kind will look.")
                            .foregroundStyle(.secondary)
                    }
                    ZStack {
                        RoundedRectangle(cornerRadius: 14).fill(.background.secondary)
                        if let preview {
                            Image(decorative: preview, scale: 2).resizable().scaledToFit()
                                .asPrint()
                                .padding(22)
                        } else if ready {
                            Text("Check the canvas size and any imported images.").foregroundStyle(.secondary)
                        } else {
                            ProgressView()
                        }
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
            HStack {
                Spacer()
                Button("Cancel") { dismiss() }.keyboardShortcut(.cancelAction).buttonStyle(.quiet)
                Button("Set Default") {
                    StyleLibrary.shared.setDefault(frame, for: slot)
                    if StyleLibrary.shared.error == nil { dismiss() }
                }
                .buttonStyle(.brand).keyboardShortcut(.defaultAction)
                .disabled(!ready || preview == nil)
            }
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
