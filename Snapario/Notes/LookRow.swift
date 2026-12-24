import SnaparioCore
import SwiftUI
import UniformTypeIdentifiers

/// The backgrounds to pick from, each in this picture's own colours. A click applies one.
struct LookRow: View {
    @Binding var frame: CaptureFrame
    let thumbnail: CGImage?
    @State private var adjusting = false

    var body: some View {
        let tiles = HStack(spacing: 8) { LookTiles(frame: $frame, thumbnail: thumbnail) }.padding(4)
        HStack(spacing: 10) {
            ViewThatFits(in: .horizontal) {
                tiles
                ScrollView(.horizontal) { tiles }.scrollIndicators(.never)
            }
            Divider().frame(height: 42)
            TileButton(title: "Adjust", symbol: "slider.horizontal.3") { adjusting = true }
                .popover(isPresented: $adjusting) {
                    StyleControls(frame: $frame).padding(16).frame(width: 290)
                }
                .help("Shape, padding, caption and watermark")
        }
        .fixedSize(horizontal: false, vertical: true)
    }
}

/// One tile for each background on offer: Snapario's own, then saved presets and imported
/// pictures, then a way to add more. Laid out by whatever holds them.
struct LookTiles: View {
    @Binding var frame: CaptureFrame
    let thumbnail: CGImage?
    private let library = StyleLibrary.shared
    @State private var importing = false

    var body: some View {
        ForEach(offered, id: \.self) { look in
            let dressed = look == frame.background ? frame : frame.on(look)
            LookTile(title: look.title, frame: dressed, thumbnail: thumbnail, selected: frame.background == look && preset == nil) {
                frame = frame.on(look)
            }
        }
        ForEach(library.presets) { saved in
            let dressed = saved.frame.applying(to: frame)
            LookTile(title: saved.name, frame: dressed, thumbnail: thumbnail, selected: preset?.id == saved.id) { frame = dressed }
                .contextMenu { Button("Remove Preset") { library.removePreset(saved.id) } }
        }
        ForEach(library.assets.filter { !$0.logo }) { asset in
            let dressed = frame.on(.custom, image: asset.id)
            LookTile(title: asset.name, frame: dressed, thumbnail: thumbnail,
                     selected: frame.background == .custom && frame.wallpaper == asset.id && preset == nil) { frame = dressed }
                .contextMenu { Button("Remove Background") { library.removeAsset(asset) } }
        }
        Menu {
            Button("Import Picture…", systemImage: "photo") { importing = true }
            Button("Solid Color", systemImage: "paintpalette") { frame = frame.on(.solid) }
            Button("Transparent", systemImage: "checkerboard.rectangle") {
                frame = frame.on(.transparent)
                frame.footer = false
            }
        } label: { TileLabel(title: "More", symbol: "plus") }
        .menuStyle(.button).buttonStyle(.plain).menuIndicator(.hidden).fixedSize()
        .help("Your own picture, a color or nothing")
        .fileImporter(isPresented: $importing, allowedContentTypes: [.image]) { result in
            guard case .success(let url) = result else { return }
            Task {
                if let id = await library.load(url, logo: false) { frame = frame.on(.custom, image: id) }
            }
        }
        .alert("Backgrounds", isPresented: Binding(get: { library.error != nil }, set: { if !$0 { library.error = nil } })) {
            Button("OK") {}
        } message: { Text(library.error ?? "") }
    }

    /// The short list, and the one in use when that is not on it.
    private var offered: [CaptureFrame.Background] {
        let current = frame.background
        return CaptureFrame.looks + (CaptureFrame.looks.contains(current) || current == .custom ? [] : [current])
    }

    private var preset: StyleLibrary.Preset? {
        library.presets.first { $0.frame.applying(to: frame) == frame }
    }
}

/// A tile that does something else than pick a background.
private struct TileLabel: View {
    let title: String
    let symbol: String
    @State private var hovering = false

    var body: some View {
        VStack(spacing: 5) {
            Image(systemName: symbol).font(.system(size: 15, weight: .medium))
                .frame(width: 46, height: LookTile.size.height)
                .background(.primary.opacity(hovering ? 0.1 : 0.05), in: .rect(cornerRadius: 9))
                .animation(.easeOut(duration: 0.12), value: hovering)
            Text(title).font(.caption)
        }
        .foregroundStyle(.secondary)
        .contentShape(.rect)
        .onHover { hovering = $0 }
    }
}

private struct TileButton: View {
    let title: String
    let symbol: String
    let action: () -> Void

    var body: some View {
        Button(action: action) { TileLabel(title: title, symbol: symbol) }.buttonStyle(.plain)
    }
}

private struct LookTile: View {
    static let size = CGSize(width: 62, height: 42)
    let title: String
    let frame: CaptureFrame
    let thumbnail: CGImage?
    let selected: Bool
    let choose: () -> Void
    @State private var hovering = false

    var body: some View {
        Button(action: choose) {
            VStack(spacing: 5) {
                LookSwatch(frame: frame, thumbnail: thumbnail, showsPicture: true)
                    .frame(width: Self.size.width, height: Self.size.height)
                    .clipShape(.rect(cornerRadius: 9))
                    .overlay { RoundedRectangle(cornerRadius: 9).strokeBorder(.primary.opacity(0.1)) }
                    .overlay { if selected { RoundedRectangle(cornerRadius: 11.5).inset(by: -2.5).stroke(Brand.orange, lineWidth: 2) } }
                    .scaleEffect(hovering && !selected ? 1.05 : 1)
                    .animation(.snappy(duration: 0.15), value: hovering)
                Text(title).font(.caption).lineLimit(1)
                    .fontWeight(selected ? .semibold : .regular)
                    .foregroundStyle(selected ? Color.primary : Color.secondary)
                    .frame(maxWidth: Self.size.width + 6)
            }
            .contentShape(.rect)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0 }
        .accessibilityLabel(title)
        .accessibilityAddTraits(selected ? .isSelected : [])
    }
}

/// A background in miniature, in the picture's own colours, with the picture on it.
struct LookSwatch: View {
    let frame: CaptureFrame
    let thumbnail: CGImage?
    var showsPicture = false
    @State private var backdrop: CGImage?

    private struct Key: Equatable {
        let background: CaptureFrame.Background
        let color: UInt32?
        let image: UUID?
        let flow: CGFloat?
        let ready: Bool
    }

    var body: some View {
        Color.primary.opacity(0.07)
            .overlay {
                if frame.background == .transparent {
                    Image(systemName: "checkerboard.rectangle").resizable().opacity(0.15)
                } else if let backdrop {
                    Image(decorative: backdrop, scale: 2).resizable().scaledToFill()
                }
            }
            .overlay {
                if showsPicture, let thumbnail {
                    Image(decorative: thumbnail, scale: 2).resizable().scaledToFit()
                        .clipShape(.rect(cornerRadius: 2.5))
                        .shadow(color: .black.opacity(0.25), radius: 2, y: 1)
                        .padding(.horizontal, 10).padding(.vertical, 7)
                }
            }
            .task(id: Key(background: frame.background, color: frame.color, image: frame.wallpaper, flow: frame.patternStrength, ready: thumbnail != nil)) {
                guard frame.background != .clean, frame.background != .transparent else { backdrop = nil; return }
                let (frame, subject) = (frame, thumbnail)
                let file: URL? = switch frame.background {
                case .custom: frame.wallpaper.map(StyleLibrary.shared.url)
                case .desktop: NSScreen.main.flatMap(NSWorkspace.shared.desktopImageURL)
                default: nil
                }
                let made = await Task.detached(priority: .userInitiated) { () -> CGImage? in
                    guard let context = CGContext.rgba(192, 130) else { return nil }
                    let wallpaper = file.flatMap { Upright.image(at: $0, limit: 240) }
                    FramedPicture.background(frame, in: context, canvas: CGRect(x: 0, y: 0, width: 192, height: 130),
                                             wallpaper: wallpaper, subject: subject, swatch: true)
                    return context.makeImage()
                }.value
                if !Task.isCancelled { backdrop = made }
            }
    }
}

extension CaptureFrame.Background {
    var title: String {
        switch self {
        case .clean: "None"
        case .adaptive: "Auto"
        case .desktop: "Wallpaper"
        case .solid: "Color"
        case .custom: "Imported"
        default: rawValue.capitalized
        }
    }
}
