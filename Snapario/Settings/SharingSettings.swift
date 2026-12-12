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
    @AppStorage(Setting.recommendStyles) private var recommend = true

    var body: some View {
        Section {
            ForEach(StyleLibrary.Slot.allCases) { slot in
                let saved = library.defaultFrame(for: slot)
                HStack(spacing: 12) {
                    Image(systemName: icon(slot)).foregroundStyle(Brand.orange)
                        .font(.title3).frame(width: 26)
                    VStack(alignment: .leading, spacing: 3) {
                        Text(slot.rawValue)
                        Text(summary(slot, saved)).font(.caption).foregroundStyle(.secondary)
                    }
                    Spacer()
                    Menu {
                        Button("Automatic") { reset(slot) }
                        Button("Adaptive") { library.setDefault(CaptureFrame(.adaptive), for: slot) }
                        Button("Clean") { library.setDefault(CaptureFrame(), for: slot) }
                        Divider()
                        ForEach(CaptureFrame.Preset.allCases, id: \.self) { preset in
                            Button(preset.rawValue.capitalized) { library.setDefault(preset.frame, for: slot) }
                        }
                        if !library.presets.isEmpty {
                            Section("My presets") {
                                ForEach(library.presets) { preset in
                                    Button(preset.name) { library.setDefault(preset.frame, for: slot) }
                                }
                            }
                        }
                    } label: { Image(systemName: "chevron.down.circle") }
                    .menuIndicator(.hidden).fixedSize().help("Choose a preset or restore automatic styling")
                    Button("Customize…") { editing = slot }
                }
            }
        } header: {
            Text("Styles for new captures")
        } footer: {
            Text("Adaptive builds a gradient from the colors in each picture. Desktop saves a local copy of the wallpaper. Customize to import backgrounds and logos or save a preset.")
        }
        .sheet(item: $editing) { slot in
            DefaultStyleEditor(slot: slot, initial: library.defaultFrame(for: slot) ?? automatic(slot))
        }

        Section("Presentation") {
            Toggle(isOn: $strip) {
                Text("Show info strip")
                Text("Include the title, page, project and time when there’s room.")
            }
            .onChange(of: strip) { store.refreshAllExports() }
            Toggle(isOn: $blendStrip) {
                Text("Blend info strip into background")
                Text("Match the text and logo to the frame. Clean and transparent pictures keep a separate strip.")
            }
            .onChange(of: blendStrip) { store.refreshAllExports() }
            Toggle("Show Snapario logo in the strip", isOn: Binding(
                get: { strip && logo }, set: { logo = $0 }
            ))
            .disabled(!strip)
            .onChange(of: logo) { store.refreshAllExports() }
            Toggle(isOn: $recommend) {
                Text("Suggest styles from visible text")
                Text("When available, Apple’s on-device model suggests a look in the editor. Protected pictures are skipped.")
            }
        }
        Section("Agent copies") {
            Toggle(isOn: $shrink) {
                Text("Shrink large screenshots")
                Text("Limit the longer side to \(Annotator.maxLongSide) pixels when an agent reads the shelf or you choose Copy for Agent. Keep notes and covers. Omit backgrounds, watermarks and the info strip.")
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
            if let preset = CaptureFrame.Preset.allCases.first(where: { $0.frame == saved }) { return preset.rawValue.capitalized }
            let name = library.assets.first { $0.id == saved.wallpaper }?.name ?? saved.background.rawValue.capitalized
            return name + " · " + (saved.canvas ?? .original).rawValue
        }
        return "Automatic · " + automatic(slot).background.rawValue.capitalized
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
                Text(fallback ? "Desktop unavailable · Showing Studio" : "Preview with a sample capture")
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
            StyleControls(frame: $frame)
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
