import SwiftUI

/// One button for each project on the shelf, the latest first. Choosing one shows only what
/// is from it; choosing it again shows everything.
struct ProjectBar: View {
    let projects: [(name: String, count: Int)]
    @Binding var chosen: String?
    /// A narrow shelf has room for the names and not the counts.
    let narrow: Bool

    var body: some View {
        ScrollViewReader { scroll in
            ScrollView(.horizontal) {
                HStack(spacing: 4) {
                    ForEach(projects, id: \.name) { chip($0.name, count: $0.count) }
                }
                .padding(.horizontal, 10)
            }
            .scrollIndicators(.never)
            .onChange(of: chosen) { if let chosen { scroll.scrollTo(chosen) } }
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
                }
            }
            .font(.caption.weight(.medium))
            .foregroundStyle(on ? AnyShapeStyle(.white) : AnyShapeStyle(.secondary))
            .padding(.horizontal, 9)
            .frame(height: 22)
            .background(on ? AnyShapeStyle(.tint) : AnyShapeStyle(.primary.opacity(0.07)), in: .capsule)
            .contentShape(.capsule)
        }
        .buttonStyle(.plain)
        .help(on ? "Show everything again" : "Show only what is from \(name)")
        .accessibilityAddTraits(on ? .isSelected : [])
        .checkpoint("project \(name)")
        .id(name)
    }
}
