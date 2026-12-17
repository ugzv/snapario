import SwiftUI

/// One button for each project on the shelf, the latest first. Choosing one shows only what
/// is from it; choosing it again shows everything. The one a capture just joined lights up,
/// and its count goes up as it is watched.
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
                .padding(.horizontal, ShelfLayout.inset)
            }
            .scrollIndicators(.never)
            .onChange(of: chosen) { if let chosen { scroll.scrollTo(chosen) } }
            .onChange(of: joined) { if let joined { withAnimation(.snappy) { scroll.scrollTo(joined) } } }
        }
        .frame(height: 24)
        .padding(.bottom, 6)
    }

    private func chip(_ name: String, count: Int) -> some View {
        let on = chosen == name
        return Button {
            chosen = on ? nil : name
        } label: {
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
                    Text("\(count)").monospacedDigit().foregroundStyle(.tertiary)
                        .contentTransition(.numericText(value: Double(count)))
                        .animation(.snappy(duration: 0.3), value: count)
                }
            }
        }
        .buttonStyle(.pill(lit: on))
        .background(Capsule().fill(Brand.orange.opacity(joined == name ? 0.22 : 0)))
        .overlay(Capsule().strokeBorder(Brand.orange.opacity(joined == name ? 0.9 : 0), lineWidth: 1.5))
        .scaleEffect(joined == name ? 1.06 : 1)
        .animation(.spring(duration: 0.35, bounce: 0.4), value: joined == name)
        .help(on ? "Show all projects" : "Show only \(name)")
        .accessibilityAddTraits(on ? .isSelected : [])
        .checkpoint("project \(name)")
        .id(name)
    }
}
