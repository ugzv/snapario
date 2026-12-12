import SwiftUI

struct SharingSettings: View {
    let store: ShelfStore
    @AppStorage(Setting.frameWindowCaptures) private var wallpaper = true
    @AppStorage(Setting.smartFrames) private var smartFrames = true
    @AppStorage(Setting.contextStrip) private var strip = true
    @AppStorage(Setting.branding) private var logo = true
    @AppStorage(Setting.shrinkCaptures) private var shrink = true

    var body: some View {
        Section("Copy and drag") {
            HStack(spacing: 24) {
                example(.window) {
                    HStack(spacing: 12) {
                        Image(systemName: "cloud.sun.fill")
                            .symbolRenderingMode(.multicolor).font(.system(size: 28))
                        VStack(alignment: .leading) {
                            Text("Ljubljana").font(.headline)
                            Text("Partly cloudy").font(.caption)
                        }
                        Spacer()
                        Text("21°").font(.title)
                    }
                    .foregroundStyle(.white)
                    .padding(12)
                    .frame(width: 212)
                    .background(.linearGradient(colors: [.indigo, .blue], startPoint: .topLeading, endPoint: .bottomTrailing))
                    .clipShape(.rect(cornerRadius: 8))
                }
                example(.control) {
                    Label("Add City", systemImage: "plus")
                        .font(.headline)
                        .padding(.horizontal, 18)
                        .padding(.vertical, 8)
                        .foregroundStyle(.white)
                        .background(.blue, in: .capsule)
                }
            }
            .padding(.vertical, 5)
            Toggle(isOn: $wallpaper) {
                Text("Wallpaper behind windows")
                Text("Frame new window captures with your desktop wallpaper.")
            }
            Toggle(isOn: $smartFrames) {
                Text("Frame smart selections")
                Text("Use wallpaper for cards and a matching gradient for small controls. Hand-drawn areas stay plain.")
            }
            Toggle(isOn: $strip) {
                Text("Show info strip")
                Text("Include the title, page, project and time below the picture when there’s room.")
            }
            .onChange(of: strip) { store.refreshAllExports() }
            Toggle("Show Snapario logo in the strip", isOn: Binding(
                get: { strip && logo }, set: { logo = $0 }
            ))
                .disabled(!strip)
                .onChange(of: logo) { store.refreshAllExports() }
        }

        Section("Agent copies") {
            Toggle(isOn: $shrink) {
                Text("Shrink large screenshots")
                Text("Limit the longer side to \(Annotator.maxLongSide) pixels when an agent reads the shelf or you choose Copy for Agent. Notes and privacy covers stay. Frames and the info strip are left out.")
            }
        }
    }

    private enum Sample: String { case window = "Window", control = "Small control" }

    /// Illustrate both defaults without reading a capture or the user's desktop.
    private func example(_ sample: Sample, @ViewBuilder picture: () -> some View) -> some View {
        let framed = sample == .window ? wallpaper : smartFrames
        return VStack(spacing: 6) {
            VStack(spacing: 0) {
                picture()
                    .shadow(color: .black.opacity(framed ? 0.28 : 0), radius: 5, y: 3)
                    .padding(framed ? 14 : 0)
                    .background {
                        if framed {
                            LinearGradient(colors: sample == .window ? [.orange, .pink, .indigo] : [.cyan, .indigo],
                                           startPoint: .topLeading, endPoint: .bottomTrailing)
                        }
                    }
                if sample == .window && strip {
                    HStack {
                        Text("Weather · Ljubljana").font(.caption2.weight(.medium))
                        Spacer()
                        if logo { Image("Lockup").resizable().scaledToFit().frame(height: 11) }
                    }
                    .foregroundStyle(.white)
                    .padding(.horizontal, 8)
                    .frame(height: 23)
                    .background(Color(white: 0.12))
                }
            }
            .fixedSize(horizontal: true, vertical: false)
            .clipShape(.rect(cornerRadius: 8))
            .frame(maxWidth: .infinity, minHeight: 116)
            .accessibilityHidden(true)
            Text(sample.rawValue).font(.caption).foregroundStyle(.secondary)
        }
    }
}
