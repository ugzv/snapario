import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// The same inspector edits a single picture, a whole set or a default.
struct StyleControls: View {
    @Binding var frame: CaptureFrame
    var footer = true
    private let library = StyleLibrary.shared
    @State private var section = "Background"
    @State private var name = ""
    @State private var naming = false
    @State private var importing = false
    @State private var importingLogo = false
    @State private var loading = false
    @State private var favoritesOnly = false
    @State private var removing: StyleLibrary.Preset?

    var body: some View {
        VStack(spacing: 12) {
            HStack {
                Menu {
                    ForEach(CaptureFrame.Preset.allCases, id: \.self) { preset in
                        Button(preset.rawValue.capitalized) { frame = preset.frame.applying(to: frame) }
                    }
                    if !library.presets.isEmpty {
                        Section("My presets") {
                            ForEach(library.presets) { preset in
                                Button(preset.name) { frame = preset.frame.applying(to: frame) }
                            }
                        }
                        Menu("Remove Preset") {
                            ForEach(library.presets) { preset in Button(preset.name) { removing = preset } }
                        }
                    }
                }
                label: { MenuLabel(title: "Presets", symbol: "square.stack.3d.up") }
                .menuStyle(.button).menuIndicator(.hidden).buttonStyle(.quiet)
                .fixedSize()
                Spacer()
                Button("Save Preset…", systemImage: "plus") { name = ""; naming = true }
                    .buttonStyle(.subtle)
                    .disabled(frame.canvas == .custom && frame.layout(for: CGSize(width: 1, height: 1)) == nil)
            }
            Picker("Controls", selection: $section) {
                ForEach(["Background", "Frame", "Brand"], id: \.self) { Text($0) }
            }
            .labelsHidden().pickerStyle(.segmented)
            if section == "Background" && frame.agent != true {
                if frame.background == .solid {
                    ColorPicker("Color", selection: solidColor, supportsOpacity: false)
                }
                if frame.background == .adaptive {
                    slider("Pattern", $frame.patternStrength, fallback: CaptureFrame.defaultPatternStrength, range: 0...1)
                }
                if frame.background == .desktop || frame.background == .custom {
                    slider("Blur", $frame.blur, fallback: 0, range: 0...0.065)
                }
            }
            ScrollView {
                VStack(alignment: .leading, spacing: 14) {
                    if frame.agent == true {
                        Label("Change the size limit for agent copies in Settings → Sharing.", systemImage: "terminal")
                            .font(.callout).foregroundStyle(.secondary)
                        Button("Switch to Clean") { frame.agent = nil }.buttonStyle(.quiet)
                    }
                    if section == "Background" { gallery }
                    else if section == "Frame" { geometry.disabled(frame.agent == true) }
                    else { branding.disabled(frame.agent == true) }
                }
                .padding(3)
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .id(section)
        }
        .padding(15)
        .frame(width: 306)
        .background(.regularMaterial, in: .rect(cornerRadius: 16))
        .disabled(loading)
        .overlay { if loading { ProgressView() } }
        .fileImporter(isPresented: $importing, allowedContentTypes: [.image]) { result in
            guard case .success(let url) = result else { return }
            loading = true
            Task {
                defer { loading = false }
                guard let id = await library.load(url, logo: importingLogo) else { return }
                if importingLogo { frame.watermark = id } else { choose(.custom, id: id); favoritesOnly = false }
            }
        }
        .alert("Save preset", isPresented: $naming) {
            TextField("Name", text: $name)
            Button("Cancel", role: .cancel) {}
            Button("Save") { library.save(frame, named: name) }
                .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        }
        .alert("Remove preset?", isPresented: Binding(get: { removing != nil }, set: { if !$0 { removing = nil } })) {
            Button("Cancel", role: .cancel) {}
            Button("Remove", role: .destructive) { if let removing { library.removePreset(removing.id) } }
        } message: { Text("Existing pictures and defaults keep their style.") }
        .alert("Style library", isPresented: Binding(get: { library.error != nil }, set: { if !$0 { library.error = nil } })) {
            Button("OK") {}
        } message: { Text(library.error ?? "") }
    }

    private func choose(_ background: CaptureFrame.Background, id: UUID? = nil) {
        frame.background = background
        frame.wallpaper = id
        frame.agent = nil
        frame.variation = nil
        if background == .transparent { frame.footer = false }
    }

    private func pickFile(logo: Bool) {
        importingLogo = logo
        importing = true
    }

    @ViewBuilder private var gallery: some View {
        HStack {
            Text(favoritesOnly ? "Favorites" : "Backgrounds").font(.headline)
            Spacer()
            Button { favoritesOnly.toggle() } label: {
                Image(systemName: favoritesOnly ? "star.fill" : "star")
                    .foregroundStyle(favoritesOnly ? Brand.orange : Color.secondary)
            }
            .buttonStyle(.subtle)
            .help(favoritesOnly ? "Show all backgrounds" : "Show favorites")
            Button("Import…", systemImage: "plus") { pickFile(logo: false) }
                .buttonStyle(.subtle)
        }
        if favoritesOnly && library.favorites.isEmpty {
            Text("Click the star on a background to add it here.").foregroundStyle(.secondary)
        }
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 9), count: 3), spacing: 8) {
            ForEach(library.assets.filter { !$0.logo }) { asset in
                tile(.custom, asset: asset)
                    .contextMenu { Button("Remove from Gallery") { library.removeAsset(asset) } }
            }
            ForEach(CaptureFrame.Background.allCases.filter { $0 != .custom }, id: \.self) { style in
                tile(style)
            }
        }
    }

    @ViewBuilder private func tile(_ style: CaptureFrame.Background, asset: StyleLibrary.Asset? = nil) -> some View {
        let key = asset?.id.uuidString ?? style.rawValue
        let favorite = library.favorites.contains(key)
        if !favoritesOnly || favorite {
            StyleTile(
                title: asset?.name ?? style.rawValue.capitalized,
                help: style == .adaptive ? "Use colors from this picture for the gradient and pattern" : nil,
                selected: style == frame.background && asset?.id == frame.wallpaper && frame.agent != true,
                favorite: favorite,
                choose: { choose(style, id: asset?.id) },
                toggleFavorite: { library.favorite(key) }
            ) {
                BackgroundSwatch(style: style, asset: asset?.id, color: frame.color)
            }
        }
    }

    private var solidColor: Binding<Color> {
        Binding(get: {
            let c = frame.color ?? 0xff632d
            return Color(.sRGB, red: Double(c >> 16 & 255) / 255, green: Double(c >> 8 & 255) / 255, blue: Double(c & 255) / 255)
        }, set: { chosen in
            guard let c = NSColor(chosen).usingColorSpace(.sRGB) else { return }
            func byte(_ value: CGFloat) -> UInt32 { UInt32((max(0, min(1, value)) * 255).rounded()) }
            frame.color = byte(c.redComponent) << 16 | byte(c.greenComponent) << 8 | byte(c.blueComponent)
        })
    }

    @ViewBuilder private var geometry: some View {
        Picker("Canvas", selection: value($frame.canvas, default: .original)) {
            ForEach(CaptureFrame.Canvas.allCases, id: \.self) { Text($0.rawValue).tag($0) }
        }
        .onChange(of: frame.canvas) {
            if frame.canvas == .custom && frame.customSize == nil { frame.customSize = CGSize(width: 1200, height: 900) }
        }
        if frame.canvas == .custom {
            HStack {
                dimension(\.width)
                Text("×")
                dimension(\.height)
                Text("px")
            }
            Text("Each side can be \(CaptureFrame.minimumSide) to \(CaptureFrame.maximumSide) pixels.")
                .font(.caption).foregroundStyle(.secondary)
        }
        if frame.background != .transparent && frame.background != .clean {
            Picker("Tone", selection: value($frame.tone, default: .natural)) {
                ForEach(CaptureFrame.Tone.allCases, id: \.self) { Text($0.rawValue.capitalized).tag($0) }
            }.pickerStyle(.segmented)
        }
        if frame.background == .clean {
            Text("Switch from Clean to another background to adjust the frame.").foregroundStyle(.secondary)
        } else {
            Divider()
            slider("Padding", $frame.insetShare, fallback: 0.1, range: 0...0.5)
            slider("Corners", $frame.rounding, fallback: frame.radius(shortSide: 1), range: 0...0.5)
            slider("Border", $frame.border, fallback: 0, range: 0...8, pixels: true)
            Toggle("Device frame", isOn: value($frame.device, default: false))
            Toggle("Shadow", isOn: $frame.shadow)
            if frame.shadow {
                slider("Strength", $frame.shadowStrength, fallback: CaptureFrame.defaultShadowStrength, range: 0...1)
                slider("Softness", $frame.softness, fallback: CaptureFrame.defaultSoftness, range: 0...1.5)
            }
        }
    }

    private func dimension(_ key: WritableKeyPath<CGSize, CGFloat>) -> some View {
        TextField(key == \.width ? "Width" : "Height", value: Binding<Int>(
            get: { Int((frame.customSize ?? .zero)[keyPath: key]) },
            set: { value in frame.customSize?[keyPath: key] = CGFloat(max(0, min(value, 9999))) }
        ), format: .number.grouping(.never)).textFieldStyle(.roundedBorder)
    }

    @ViewBuilder private var branding: some View {
        if footer {
            Picker("Info strip", selection: $frame.footer) {
                Text("Automatic").tag(nil as Bool?)
                Text("Show").tag(true as Bool?)
                Text("Hide").tag(false as Bool?)
            }
            Picker("Snapario logo", selection: $frame.branding) {
                Text("Use default").tag(nil as Bool?)
                Text("Show").tag(true as Bool?)
                Text("Hide").tag(false as Bool?)
            }.disabled(frame.footer == false)
            Divider()
        }
        Text("Watermark").font(.headline)
        Picker("Logo", selection: $frame.watermark) {
            Text("None").tag(nil as UUID?)
            if let id = frame.watermark, !library.assets.contains(where: { $0.logo && $0.id == id }) {
                Text("Saved with style").tag(Optional(id))
            }
            ForEach(library.assets.filter(\.logo)) { logo in Text(logo.name).tag(Optional(logo.id)) }
        }
        HStack {
            Button("Import Logo…") { pickFile(logo: true) }
            if let logo = library.assets.first(where: { $0.logo && $0.id == frame.watermark }) {
                Button("Remove from Library") { frame.watermark = nil; library.removeAsset(logo) }
            }
        }
        .buttonStyle(.quiet)
        if frame.watermark != nil {
            Picker("Position", selection: value($frame.position, default: .bottomRight)) {
                ForEach(CaptureFrame.Position.allCases, id: \.self) { Text($0.rawValue).tag($0) }
            }
            slider("Opacity", $frame.opacity, fallback: 0.85, range: 0...1)
        }
    }

    private func value<T>(_ binding: Binding<T?>, default initial: T) -> Binding<T> {
        Binding(get: { binding.wrappedValue ?? initial }, set: { binding.wrappedValue = $0 })
    }

    private func slider(_ label: String, _ binding: Binding<CGFloat?>, fallback: CGFloat,
                        range: ClosedRange<CGFloat>, pixels: Bool = false) -> some View {
        VStack(spacing: 2) {
            HStack {
                Text(label)
                Spacer()
                if let number = binding.wrappedValue {
                    Text(pixels ? "\(Int(number.rounded())) px" : Double(number).formatted(.percent.precision(.fractionLength(1))))
                        .monospacedDigit().foregroundStyle(.secondary)
                    Button { binding.wrappedValue = nil } label: { Image(systemName: "arrow.counterclockwise") }
                        .buttonStyle(.borderless).help("Reset " + label)
                } else { Text("Auto").foregroundStyle(.secondary) }
            }
            Slider(value: value(binding, default: fallback), in: range).accessibilityLabel(label)
        }
    }
}

/// A background to pick. The favorite star shows only when the pointer is over the tile or the
/// background is already a favorite, so twelve stars do not compete with the pictures.
private struct StyleTile<Swatch: View>: View {
    let title: String
    let help: String?
    let selected: Bool
    let favorite: Bool
    let choose: () -> Void
    let toggleFavorite: () -> Void
    @ViewBuilder let swatch: Swatch
    @State private var hovering = false

    var body: some View {
        ZStack(alignment: .topTrailing) {
            Button(action: choose) {
                VStack(spacing: 5) {
                    swatch
                        .frame(maxWidth: .infinity).frame(height: 46)
                        .clipShape(.rect(cornerRadius: 9))
                        .overlay { RoundedRectangle(cornerRadius: 9).strokeBorder(.primary.opacity(0.1)) }
                        .overlay { if selected { RoundedRectangle(cornerRadius: 11).inset(by: -2.5).stroke(Brand.orange, lineWidth: 2) } }
                    Text(title).font(.caption).lineLimit(1)
                        .fontWeight(selected ? .semibold : .regular)
                        .foregroundStyle(selected ? Color.primary : Color.secondary)
                }
                .contentShape(.rect)
            }
            .buttonStyle(.plain)
            .accessibilityLabel(title)
            .help(help ?? title)
            .accessibilityAddTraits(selected ? .isSelected : [])
            if hovering || favorite {
                Button(action: toggleFavorite) {
                    Image(systemName: favorite ? "star.fill" : "star").font(.system(size: 10, weight: .semibold))
                        .foregroundStyle(favorite ? .yellow : .white).frame(width: 19, height: 19)
                        .background(.black.opacity(0.38), in: .circle)
                }
                .buttonStyle(.plain).padding(3)
                .help(favorite ? "Remove from favorites" : "Add to favorites")
            }
        }
        .onHover { hovering = $0 }
    }
}

private struct BackgroundSwatch: View {
    let style: CaptureFrame.Background
    let asset: UUID?
    let color: UInt32?
    @State private var picture: CGImage?

    var body: some View {
        Color.secondary.opacity(0.1).overlay {
            if style == .desktop || style == .clean || style == .transparent {
                Image(systemName: style == .desktop ? "desktopcomputer" : (style == .clean ? "rectangle" : "checkerboard.rectangle"))
                    .font(.title2).foregroundStyle(.secondary)
            } else if let picture {
                Image(decorative: picture, scale: 2).resizable().scaledToFill()
                if style == .adaptive { Image(systemName: "sparkles").foregroundStyle(.white).font(.title3) }
            }
        }
        .task(id: style == .solid ? color : nil) {
            let file = asset.map(StyleLibrary.shared.url)
            var swatch = CaptureFrame(style)
            swatch.color = color
            let current = swatch
            picture = await Task.detached {
                if let file { return StyleLibrary.thumbnail(file, limit: 240) }
                guard let context = CGContext.rgba(192, 120) else { return nil }
                WindowFrame.background(current, in: context, canvas: CGRect(x: 0, y: 0, width: 192, height: 120), wallpaper: nil, subject: nil)
                return context.makeImage()
            }.value
        }
    }
}
