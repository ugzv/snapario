import SnaparioCore
import SwiftUI

/// The controls for one item, drawn on it while it is pointed at: remove in its top corner,
/// and along its bottom what is most often done to a picture before sending it. A picture
/// too narrow for those gets one button that opens its menu.
struct ItemControls: View {
    let item: ShelfItem
    let store: ShelfStore
    /// The size of the item on the shelf.
    let size: CGSize
    /// True for a file's line, where there is only removal, at the line's end.
    let isLine: Bool
    let offersActions: Bool
    /// The room to the left and right of the item, for a button's name to reach into.
    let room: (left: CGFloat, right: CGFloat)
    @State private var named: String?
    @State private var nameWidth: CGFloat = 0

    private struct Action: Identifiable {
        let title: String
        let symbol: String
        var dimmed = false
        var width = ControlButton.width
        let run: () -> Void
        var id: String { title }
    }

    /// Shorter than this, the corner button would sit on the bottom ones.
    private static let cornerHeight: CGFloat = 56
    private static let again = "Take Again"

    var body: some View {
        let cornered = !offersActions || size.height >= Self.cornerHeight
        ZStack {
            if cornered {
                ControlBar { button(remove) }
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: isLine ? .trailing : .topTrailing)
            }
            if offersActions {
                ControlBar { ForEach(fitting(cornered ? actions : actions + [remove])) { button($0) } }
                    .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .bottom)
            }
        }
        .padding(isLine ? 6 : 3)
        .frame(width: size.width, height: size.height)
        .overlay(alignment: .bottom) {
            if let named {
                // Above the buttons, and no further out than the row goes.
                let over = max(0, (nameWidth - size.width) / 2)
                let shift = max(0, over - room.left) - max(0, over - room.right)
                CornerMark { Text(named).font(.system(size: 11, weight: .medium)).padding(.horizontal, 3).padding(.vertical, 2) }
                    .fixedSize()
                    .onGeometryChange(for: CGFloat.self, of: \.size.width) { nameWidth = $0 }
                    .offset(x: shift, y: isLine ? 0 : -(ControlButton.height + 8))
                    .allowsHitTesting(false)
            }
        }
    }

    private var remove: Action {
        Action(title: "Remove from Shelf", symbol: "xmark", width: ControlButton.height) { store.clear([item.id]) }
    }

    private var actions: [Action] {
        if item.kind == .video {
            return [
                Action(title: "Play", symbol: "play.fill") { store.onPreview?(item) },
                Action(title: "Copy as Pictures", symbol: "photo.stack") { store.copyKeyFrames(of: item.id) },
            ]
        }
        let privacy = PrivacyToggle(hiding: item.privacyStep() == .show)
        var list = [
            Action(title: "Edit", symbol: "pencil") { MarkerEditor.open(store.item(item.id) ?? item, store: store) },
            Action(title: privacy.title, symbol: privacy.symbol, dimmed: item.privacyStep() == .nothing) {
                store.togglePrivateDetails(in: item.id)
            },
        ]
        if item.isReadyPicture {
            list.insert(Action(title: "Next Background", symbol: "paintpalette") { store.nextBackground([item.id]) }, at: 0)
        }
        // Only captures that remember where they were taken can be taken again.
        if item.capturedArea != nil {
            list.append(Action(title: Self.again, symbol: "arrow.clockwise") { store.onCaptureAgain?(item) })
        }
        return list
    }

    /// As many of the buttons as fit across the picture. Failing all, the last one that is
    /// least needed goes first, and then they all give way to the menu.
    private func fitting(_ wanted: [Action]) -> [Action] {
        let room = Int((size.width - 10) / ControlButton.width)
        if wanted.count <= room { return wanted }
        let main = wanted.filter { $0.title != Self.again }
        if main.count <= room { return main }
        let more = Action(title: "More", symbol: "ellipsis") {
            ItemMenu.of([item], store: store).popUp(positioning: nil, at: NSEvent.mouseLocation, in: nil)
        }
        return Array(main.prefix(max(0, room - 1))) + [more]
    }

    private func button(_ action: Action) -> some View {
        ControlButton(title: action.title, symbol: action.symbol, dimmed: action.dimmed, width: action.width, run: action.run) { inside in
            if inside { named = action.title } else if named == action.title { named = nil }
        }
    }
}

private struct ControlButton: View {
    static let width: CGFloat = 26
    static let height: CGFloat = 20
    let title: String
    let symbol: String
    var dimmed = false
    var width = ControlButton.width
    let run: () -> Void
    /// Told as the pointer comes and goes, to show the name at once: a hint of the system's comes late.
    let onPoint: (Bool) -> Void

    @State private var hovering = false

    var body: some View {
        Button(action: run) {
            Image(systemName: symbol)
                .font(.system(size: 11, weight: .semibold))
                .foregroundStyle(.white.opacity(dimmed ? 0.45 : 1))
                .contentTransition(.symbolEffect(.replace))
                .frame(width: width, height: Self.height)
                .background(.white.opacity(hovering ? 0.24 : 0), in: .capsule)
                .contentShape(.rect)
                .animation(.easeOut(duration: 0.12), value: hovering)
        }
        .buttonStyle(.plain)
        .onHover { hovering = $0; onPoint($0) }
        .accessibilityLabel(title)
    }
}

// MARK: Dark chips, for what sits on a picture

/// The dark bar that buttons on a picture sit in, so they read on any picture.
private struct ControlBar<Content: View>: View {
    @ViewBuilder let content: Content

    var body: some View {
        HStack(spacing: 0) { content }
            .padding(1.5)
            // A flat dark, not a material: on the shelf's glass that takes the desktop's colour.
            .background(.black.opacity(0.66), in: .capsule)
            .overlay { Capsule().strokeBorder(.white.opacity(0.16), lineWidth: 0.5) }
            .shadow(color: .black.opacity(0.3), radius: 4, y: 1)
            .environment(\.colorScheme, .dark)
    }
}

/// Says a picture was used, and where it went when a drop or a paste told.
struct UsedMark: View {
    /// The app it went to, by bundle identifier.
    let app: String?

    var body: some View {
        let name = app.flatMap(SourceIcon.name), icon = app.flatMap(SourceIcon.icon)
        // The word goes on a picture too small to spare the room.
        ViewThatFits(in: .horizontal) {
            CornerMark {
                Image(systemName: "checkmark")
                if let icon { Image(nsImage: icon).resizable().frame(width: 11, height: 11) }
                Text(name ?? "Used")
                    .lineLimit(1)
            }
            .frame(minWidth: 110, alignment: .trailing)
            CornerMark(round: true) {
                if let icon { Image(nsImage: icon).resizable().frame(width: 11, height: 11) } else { Image(systemName: "checkmark") }
            }
        }
        .help(name.map { "Used in \($0)" } ?? "Already used")
    }
}

/// Says a picture is on the clipboard, until something else is.
struct CopiedMark: View {
    let store: ShelfStore

    var body: some View {
        ViewThatFits(in: .horizontal) {
            CornerMark {
                sheets(7.5)
                Text("Copied")
            }
            .frame(minWidth: 110, alignment: .trailing)
            CornerMark(round: true) { sheets(7) }
        }
        .task {
            while store.clipboard.holds, (try? await Task.sleep(for: .seconds(1))) != nil {}
            if !Task.isCancelled { store.copied = nil }
        }
    }

    /// A little smaller than the word, so both look the same height. A clipboard is a white blob at this size.
    private func sheets(_ size: CGFloat) -> some View {
        Image(systemName: "square.on.square").font(.system(size: size, weight: .bold))
    }
}

/// What is so about a picture, said in its corner. Dark like the controls that take its
/// place on hover, so it reads on any picture.
struct CornerMark<Content: View>: View {
    /// A lone symbol sits in a circle.
    var round = false
    @ViewBuilder let content: Content

    var body: some View {
        ControlBar {
            HStack(spacing: 3) { content }
                .font(.system(size: round ? 8 : 9, weight: round ? .bold : .semibold))
                .foregroundStyle(.white)
                .padding(.horizontal, round ? 0 : 4)
                .frame(minWidth: 13, minHeight: 13)
        }
        .padding(3)
    }
}
