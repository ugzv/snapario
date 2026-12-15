import SwiftUI

// The button looks of Snapario's own windows. Orange belongs to the one action that finishes the
// job and to whatever is selected; every other button stays neutral and quiet.

/// Tells a button's look whether the pointer is over it, and fades one that cannot be used.
/// The look eases in and out, and a pressed button gives a little under the click.
private struct Hovering<Look: View>: View {
    var pressed = false
    @ViewBuilder let look: (Bool) -> Look
    @Environment(\.isEnabled) private var enabled
    @State private var hovering = false

    var body: some View {
        look(hovering)
            .opacity(enabled ? 1 : 0.4)
            .scaleEffect(pressed ? 0.97 : 1)
            .animation(.easeOut(duration: 0.12), value: hovering)
            .animation(.easeOut(duration: 0.1), value: pressed)
            .onHover { hovering = $0 }
    }
}

struct QuietButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        Hovering(pressed: configuration.isPressed) { hovering in
            configuration.label
                .font(.body.weight(.medium))
                .foregroundStyle(.primary)
                .padding(.horizontal, 11)
                .frame(minWidth: 30, minHeight: 28)
                .background(.primary.opacity(configuration.isPressed ? 0.15 : hovering ? 0.1 : 0.06), in: .rect(cornerRadius: 8))
                .contentShape(.rect(cornerRadius: 8))
        }
    }
}

/// The single main action of a window: Done, Apply, Save.
struct BrandButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        Hovering(pressed: configuration.isPressed) { hovering in
            configuration.label
                .font(.body.weight(.semibold))
                .foregroundStyle(.white)
                .padding(.horizontal, 14)
                .frame(minHeight: 28)
                .background(Brand.orange.opacity(configuration.isPressed ? 0.8 : hovering ? 0.92 : 1), in: .rect(cornerRadius: 8))
                .contentShape(.rect(cornerRadius: 8))
        }
    }
}

/// The small round-ended button. The main one, or the one that is on, is orange. Where something
/// else on screen is already solid orange, one that is on is only tinted.
struct PillButtonStyle: ButtonStyle {
    var lit = false
    var tinted = false

    static let height: CGFloat = 22

    func makeBody(configuration: Configuration) -> some View {
        Hovering(pressed: configuration.isPressed) { hovering in
            configuration.label
                .font(.caption.weight(lit || tinted ? .semibold : .medium))
                .lineLimit(1)
                .foregroundStyle(lit ? AnyShapeStyle(.white) : tinted ? AnyShapeStyle(Brand.orange) : hovering ? AnyShapeStyle(.primary) : AnyShapeStyle(.secondary))
                .padding(.horizontal, 9)
                .frame(height: Self.height)
                .background(fill(pressed: configuration.isPressed, hovering: hovering), in: .capsule)
                .contentShape(.capsule)
        }
    }

    private func fill(pressed: Bool, hovering: Bool) -> Color {
        if lit { return Brand.orange.opacity(pressed ? 0.8 : hovering ? 0.92 : 1) }
        if tinted { return Brand.orange.opacity(pressed ? 0.26 : hovering ? 0.2 : 0.14) }
        return .primary.opacity(pressed ? 0.2 : hovering ? 0.16 : 0.07)
    }
}

/// A text-only action that sits beside a heading: grey until the pointer is over it.
struct SubtleButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        Hovering { hovering in
            configuration.label
                .foregroundStyle(hovering || configuration.isPressed ? Color.primary : Color.secondary)
                .contentShape(.rect)
        }
    }
}

extension View {
    /// How a finished picture is shown in Snapario's own windows: on the window's quiet grey,
    /// with a small corner and a soft shadow, like a print lying on a table.
    func asPrint() -> some View {
        clipShape(.rect(cornerRadius: 8)).shadow(color: .black.opacity(0.16), radius: 10, y: 4)
    }
}

extension ButtonStyle where Self == QuietButtonStyle {
    static var quiet: QuietButtonStyle { QuietButtonStyle() }
}

extension ButtonStyle where Self == BrandButtonStyle {
    static var brand: BrandButtonStyle { BrandButtonStyle() }
}

extension ButtonStyle where Self == PillButtonStyle {
    static var pill: PillButtonStyle { PillButtonStyle() }
    static func pill(lit: Bool) -> PillButtonStyle { PillButtonStyle(lit: lit) }
    static func pill(tinted: Bool) -> PillButtonStyle { PillButtonStyle(tinted: tinted) }
}

extension ButtonStyle where Self == SubtleButtonStyle {
    static var subtle: SubtleButtonStyle { SubtleButtonStyle() }
}
