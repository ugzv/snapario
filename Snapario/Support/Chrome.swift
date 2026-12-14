import SwiftUI

/// Two button looks for Snapario's own windows. Orange belongs to the one action that finishes
/// the job and to whatever is selected; every other button stays neutral and quiet.
struct QuietButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        Quiet(configuration: configuration)
    }

    private struct Quiet: View {
        let configuration: ButtonStyleConfiguration
        @Environment(\.isEnabled) private var enabled
        @State private var hovering = false

        var body: some View {
            configuration.label
                .font(.body.weight(.medium))
                .foregroundStyle(.primary)
                .padding(.horizontal, 11)
                .frame(minWidth: 30, minHeight: 28)
                .background(.primary.opacity(configuration.isPressed ? 0.15 : hovering ? 0.1 : 0.06), in: .rect(cornerRadius: 8))
                .opacity(enabled ? 1 : 0.4)
                .contentShape(.rect(cornerRadius: 8))
                .onHover { hovering = $0 }
        }
    }
}

/// The single main action of a window: Done, Apply, Save.
struct BrandButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        Brandy(configuration: configuration)
    }

    private struct Brandy: View {
        let configuration: ButtonStyleConfiguration
        @Environment(\.isEnabled) private var enabled
        @State private var hovering = false

        var body: some View {
            configuration.label
                .font(.body.weight(.semibold))
                .foregroundStyle(.white)
                .padding(.horizontal, 14)
                .frame(minHeight: 28)
                .background(Brand.orange.opacity(configuration.isPressed ? 0.8 : hovering ? 0.92 : 1), in: .rect(cornerRadius: 8))
                .opacity(enabled ? 1 : 0.4)
                .contentShape(.rect(cornerRadius: 8))
                .onHover { hovering = $0 }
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
        Pill(configuration: configuration, lit: lit, tinted: tinted)
    }

    private struct Pill: View {
        let configuration: ButtonStyleConfiguration
        let lit: Bool
        let tinted: Bool
        @State private var hovering = false

        var body: some View {
            configuration.label
                .font(.caption.weight(lit || tinted ? .semibold : .medium))
                .lineLimit(1)
                .foregroundStyle(lit ? AnyShapeStyle(.white) : tinted ? AnyShapeStyle(Brand.orange) : hovering ? AnyShapeStyle(.primary) : AnyShapeStyle(.secondary))
                .padding(.horizontal, 9)
                .frame(height: PillButtonStyle.height)
                .background(fill, in: .capsule)
                .contentShape(.capsule)
                .onHover { hovering = $0 }
        }

        private var fill: Color {
            if lit { return Brand.orange.opacity(configuration.isPressed ? 0.8 : hovering ? 0.92 : 1) }
            if tinted { return Brand.orange.opacity(configuration.isPressed ? 0.26 : hovering ? 0.2 : 0.14) }
            return .primary.opacity(configuration.isPressed ? 0.2 : hovering ? 0.16 : 0.07)
        }
    }
}

/// A text-only action that sits beside a heading: grey until the pointer is over it.
struct SubtleButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        Subtle(configuration: configuration)
    }

    private struct Subtle: View {
        let configuration: ButtonStyleConfiguration
        @Environment(\.isEnabled) private var enabled
        @State private var hovering = false

        var body: some View {
            configuration.label
                .foregroundStyle(hovering || configuration.isPressed ? Color.primary : Color.secondary)
                .opacity(enabled ? 1 : 0.4)
                .contentShape(.rect)
                .onHover { hovering = $0 }
        }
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
