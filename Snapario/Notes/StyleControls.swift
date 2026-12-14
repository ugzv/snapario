import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// The finer choices behind a background. Each one starts on what Snapario works out for the
/// picture, and goes back to that with one click.
struct StyleControls: View {
    @Binding var frame: CaptureFrame
    /// Whether this is for captures to come, and not one picture.
    var isDefault = false
    private let library = StyleLibrary.shared
    @State private var name = ""
    @State private var naming = false
    @State private var importing = false
    @AppStorage(Setting.contextStrip) private var stripByDefault = true

    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            row("Shape") {
                Picker("Shape", selection: value($frame.canvas, default: .original)) {
                    ForEach(CaptureFrame.Canvas.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }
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
                .help("Each side can be \(CaptureFrame.minimumSide) to \(CaptureFrame.maximumSide) pixels")
            }
            // On for new captures leaves Snapario to drop the strip where it has no room.
            row("Info strip") {
                Toggle("Info strip", isOn: Binding(
                    get: { frame.footer ?? stripByDefault },
                    set: { frame.footer = $0 ? (isDefault && stripByDefault ? nil : true) : false }
                ))
            }
            if frame.background != .clean {
                Divider()
                if frame.background == .solid {
                    row("Color") { ColorPicker("Color", selection: solidColor, supportsOpacity: false) }
                }
                slider("Padding", $frame.insetShare, fallback: 0.1, range: 0...0.5)
                slider("Corners", $frame.rounding, fallback: frame.radius(shortSide: 1), range: 0...0.5)
                slider("Shadow", shadow, fallback: CaptureFrame.defaultShadowStrength, range: 0...1)
                if frame.background == .adaptive || frame.background == .studio {
                    slider("Flow", $frame.patternStrength, fallback: CaptureFrame.defaultPatternStrength, range: 0...1)
                }
                if frame.background == .desktop || frame.background == .custom {
                    slider("Blur", $frame.blur, fallback: 0, range: 0...0.065)
                }
            }
            Divider()
            watermark
            Divider()
            Button("Save as Preset…") { name = ""; naming = true }
                .buttonStyle(.subtle)
                .disabled(frame.canvas == .custom && frame.layout(for: CGSize(width: 1, height: 1)) == nil)
        }
        .toggleStyle(.switch)
        .controlSize(.small)
        .tint(Brand.orange)
        .alert("Save as Preset", isPresented: $naming) {
            TextField("Name", text: $name)
            Button("Cancel", role: .cancel) {}
            Button("Save") { library.save(frame, named: name) }
                .disabled(name.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty)
        } message: { Text("It joins the backgrounds you can pick for any picture.") }
        .fileImporter(isPresented: $importing, allowedContentTypes: [.image]) { result in
            guard case .success(let url) = result else { return }
            Task {
                if let id = await library.load(url, logo: true) { frame.watermark = id }
            }
        }
    }

    /// No strength is no shadow, so one slider says both.
    private var shadow: Binding<CGFloat?> {
        Binding(get: { frame.shadow ? frame.shadowStrength : 0 }, set: { value in
            frame.shadow = value.map { $0 > 0.01 } ?? true
            frame.shadowStrength = value
            frame.softness = nil
        })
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

    private func dimension(_ key: WritableKeyPath<CGSize, CGFloat>) -> some View {
        TextField(key == \.width ? "Width" : "Height", value: Binding<Int>(
            get: { Int((frame.customSize ?? .zero)[keyPath: key]) },
            set: { value in frame.customSize?[keyPath: key] = CGFloat(max(0, min(value, 9999))) }
        ), format: .number.grouping(.never)).textFieldStyle(.roundedBorder)
    }

    @ViewBuilder private var watermark: some View {
        let logos = library.assets.filter(\.logo)
        row("Watermark") {
            Menu {
                Button("None") { frame.watermark = nil }
                ForEach(logos) { logo in Button(logo.name) { frame.watermark = logo.id } }
                Divider()
                Button("Import Logo…") { importing = true }
                if let logo = logos.first(where: { $0.id == frame.watermark }) {
                    Button("Remove “\(logo.name)”") { frame.watermark = nil; library.removeAsset(logo) }
                }
            } label: {
                Text(frame.watermark.map { id in logos.first { $0.id == id }?.name ?? "Saved with this picture" } ?? "None")
            }
        }
        if frame.watermark != nil {
            row("Position") {
                Picker("Position", selection: value($frame.position, default: .bottomRight)) {
                    ForEach(CaptureFrame.Position.allCases, id: \.self) { Text($0.rawValue).tag($0) }
                }
            }
        }
    }

    /// A name on the left and its control on the right, so the controls line up.
    private func row(_ label: String, @ViewBuilder control: () -> some View) -> some View {
        HStack {
            Text(label).accessibilityHidden(true)
            Spacer()
            control().labelsHidden().fixedSize()
        }
    }

    private func value<T>(_ binding: Binding<T?>, default initial: T) -> Binding<T> {
        Binding(get: { binding.wrappedValue ?? initial }, set: { binding.wrappedValue = $0 })
    }

    private func slider(_ label: String, _ binding: Binding<CGFloat?>, fallback: CGFloat, range: ClosedRange<CGFloat>) -> some View {
        HStack(spacing: 10) {
            Text(label).frame(width: 58, alignment: .leading)
            Slider(value: value(binding, default: fallback), in: range).accessibilityLabel(label)
            Button("Reset \(label)", systemImage: "arrow.counterclockwise") { binding.wrappedValue = nil }
                .labelStyle(.iconOnly).buttonStyle(.subtle)
                .opacity(binding.wrappedValue == nil ? 0 : 1)
                .disabled(binding.wrappedValue == nil)
                .help("Let Snapario choose")
        }
    }
}
