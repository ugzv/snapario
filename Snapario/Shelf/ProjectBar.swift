import SwiftUI

/// One button for each project on the shelf, the latest first. Choosing one shows only what
/// is from it; choosing it again shows everything. The one a capture just joined turns orange
/// for a moment, and its count goes up as it is watched.
struct ProjectBar: View {
    let projects: [(name: String, count: Int)]
    @Binding var chosen: String?
    /// A narrow shelf has room for the names and not the counts.
    let narrow: Bool
    /// The project a capture just joined.
    let joined: String?

    var body: some View {
        ScrollViewReader { scroll in
            ScrollView(.horizontal) {
                HStack(spacing: 4) {
                    ForEach(projects, id: \.name) { chip($0.name, count: $0.count) }
                }
                .animation(.snappy(duration: 0.3), value: projects.map(\.name))
            }
            // A margin and not padding, so what is scrolled to stops short of the shelf's edge.
            .contentMargins(.horizontal, ShelfLayout.inset, for: .scrollContent)
            .scrollIndicators(.never)
            .onChange(of: chosen) { if let chosen { scroll.scrollTo(chosen) } }
            .onChange(of: joined) { if let joined { withAnimation(.snappy) { scroll.scrollTo(joined) } } }
        }
        .frame(height: 24)
        .padding(.bottom, 6)
    }

    private func chip(_ name: String, count: Int) -> some View {
        let on = chosen == name, lit = joined == name && !on
        return Button {
            chosen = on ? nil : name
        } label: {
            label(name, count: count, on: on)
        }
        .buttonStyle(.pill(lit: on))
        // The lit face lies over the plain one, so only it fades and the words stay still.
        .overlay {
            label(name, count: count, on: false)
                .font(.caption.weight(.medium))
                .foregroundStyle(.white)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Brand.orange, in: .capsule)
                .animation(lit ? .easeOut(duration: 0.1) : .easeInOut(duration: 0.5)) { $0.opacity(lit ? 1 : 0) }
                .allowsHitTesting(false)
                .accessibilityHidden(true)
        }
        // Both faces move as one, above the other projects, on the way to the front.
        .geometryGroup()
        .zIndex(lit ? 1 : 0)
        .help(on ? "Show all projects" : "Show only \(name)")
        .accessibilityAddTraits(on ? .isSelected : [])
        .checkpoint("project \(name)")
        .id(name)
    }

    private func label(_ name: String, count: Int, on: Bool) -> some View {
        HStack(spacing: 4) {
            Text(name)
                .lineLimit(1)
                .truncationMode(.middle)
                .frame(maxWidth: 130)
                .fixedSize()
            if on {
                // Says that choosing it again lets everything back.
                Image(systemName: "xmark").font(.system(size: 8, weight: .bold))
            } else if !narrow {
                Text("\(count)").monospacedDigit().opacity(0.7)
                    .contentTransition(.numericText(value: Double(count)))
                    .animation(.snappy(duration: 0.3), value: count)
            }
        }
    }
}
