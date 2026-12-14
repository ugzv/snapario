import SnaparioCore
import SwiftUI

/// The picture as it will be shared, background and all, and where the original lies in it.
struct Stage {
    let id = UUID()
    let image: CGImage
    /// In shares of the image, from its top left.
    var place = CGRect(x: 0, y: 0, width: 1, height: 1)
    /// The hidden parts this already covers.
    let covered: [HiddenArea]
    var size: CGSize { CGSize(width: image.width, height: image.height) }
}

/// The picture in the editor, as it will be sent, with what is marked on it.
struct EditorPicture: View {
    let model: MarkupModel
    let stage: Stage?
    /// The note whose field has the keyboard.
    var focused: FocusState<UUID?>.Binding

    private static let corner: CGFloat = 10

    /// The box or arrow being drawn, in the picture's own points.
    @State private var draft: CGRect?
    @State private var drawn: Marker?
    /// What a click would do where the pointer is.
    @State private var click = MarkupModel.Click.nothing
    /// Where a mark was when it was picked up, so it does not jump to the pointer.
    @State private var grabbed: CGPoint?
    @Environment(\.accessibilityReduceMotion) private var calm
    /// Half a number's size, which the rest is measured from.
    private static let radius: CGFloat = 13
    private nonisolated static let margin: CGFloat = 5
    /// The colour and side of each note, chosen from the picture as they will be when sent.
    @State private var layout: NoteLayout?

    var body: some View {
        ZStack(alignment: .topLeading) {
            if let stage {
                Image(decorative: stage.image, scale: 1)
                    .resizable()
                    .interpolation(.high)
                    .clipShape(.rect(cornerRadius: Self.corner))
                    .shadow(color: .black.opacity(0.18), radius: 16, y: 6)
                    .id(stage.id)
                    // The new one fades in over the old, so the window never shows through.
                    .transition(.asymmetric(insertion: .opacity, removal: .opacity.animation(.linear(duration: 0.05).delay(0.25))))
                // Outside the clip, so a note near the edge is never cut off.
                GeometryReader { room in
                    let size = CGSize(width: stage.place.width * room.size.width, height: stage.place.height * room.size.height)
                    marks(in: size)
                        .frame(width: size.width, height: size.height)
                        .offset(x: stage.place.minX * room.size.width, y: stage.place.minY * room.size.height)
                }
            }
        }
        .task(id: LayoutKey(markers: model.markers, numbered: model.showsNumbers, ready: model.small != nil)) {
            guard let small = model.small else { return }
            let (current, numbered, item, options) = (model.markers, model.showsNumbers, model.item, ShelfExports.options)
            let made = await Task.detached(priority: .userInitiated) {
                Annotator.noteLayout(for: current, numbered: numbered, on: item, small: small, options)
            }.value
            if !Task.isCancelled { layout = made }
        }
    }

    private struct LayoutKey: Equatable {
        let markers: [Marker]
        let numbered: Bool
        let ready: Bool
    }

    /// Everything on top of the picture, which is `size` on screen.
    private func marks(in size: CGSize) -> some View {
        ZStack(alignment: .topLeading) {
            Color.clear
                .contentShape(.rect)
                .onTapGesture { point in
                    model.click(at: point, in: size)
                    forget()
                }
                .onContinuousHover { phase in
                    guard draft == nil, drawn == nil else { return }
                    if case .active(let point) = phase { click = model.meaning(of: point, in: size) } else { forget() }
                }
                .onChange(of: model.tool) { forget() }
            ForEach(model.hidden) { area in
                hiddenPart(area)
                    .frame(width: area.width * size.width, height: area.height * size.height)
                    .offset(x: area.x * size.width, y: area.y * size.height)
            }
            preview(in: size)
            ForEach(model.markers.filter { $0.width != nil }) { marker in
                let width = (marker.width ?? 0) * size.width
                let height = (marker.height ?? 0) * size.height
                let corner = marker.cornerRadius(in: CGSize(width: width, height: height)) ?? 4
                MarkShape(rect: CGRect(x: marker.x * size.width, y: marker.y * size.height, width: width, height: height),
                          bounds: CGRect(origin: .zero, size: size), style: marker.style ?? .outline,
                          color: noteColor, unit: Self.radius, corner: corner)
            }
            // Numbers and notes answer to both marking tools, so any mark can get a note, be moved
            // or be removed. Hiding leaves them alone, so a cover can start anywhere.
            Group {
                ForEach(Array(model.markers.enumerated()), id: \.element.id) { index, marker in
                    if marker.arrowTail != nil { shaft(marker, in: size, color: noteColor) }
                    number(index + 1, of: marker, in: size)
                }
                // On top of every mark, so no arrow crosses the words.
                ForEach(model.markers) { marker in
                    note(marker, in: size).zIndex(model.editing == marker.id ? 1 : 0)
                }
                if let open = model.markers.first(where: { $0.id == model.editing }), open.arrowTail != nil { tip(of: open, in: size) }
            }
            .allowsHitTesting(model.tool.marks)
            .animation(calm ? nil : .snappy(duration: 0.2), value: model.editing)
        }
        // On the whole layer, so a box can start anywhere, also on a part that is already
        // hidden. Numbers and notes keep their own drags.
        .gesture(DragGesture(minimumDistance: 6)
            .onChanged { drag in
                switch model.tool {
                case .arrow: drawn = .pointing(to: drag.location, from: drag.startLocation, in: size)
                case .mark, .crop: draft = fitted(drag, in: size)
                // Never fitted to what is there: a cover must reach as far as it was drawn.
                case .hide: draft = CGRect(from: drag.startLocation, to: drag.location)
                case .background: break
                }
            }
            .onEnded { drag in
                switch model.tool {
                case .arrow: model.addArrow(to: drag.location, from: drag.startLocation, in: size)
                case .mark:
                    if let draft {
                        let matched = model.things(in: size).first { $0.rect.insetBy(dx: -2, dy: -2).contains(draft)
                            && draft.insetBy(dx: -2, dy: -2).contains($0.rect) }
                        model.addBox(draft, corner: matched?.cornerRadius, in: size)
                    }
                case .crop: if let draft { model.keep(draft, in: size) }
                case .hide: if let draft { model.cover(draft, in: size) }
                case .background: break
                }
                forget()
            })
        .allowsHitTesting(model.tool != .background)
        .coordinateSpace(.named("picture"))
        .pointerStyle(pointer)
    }

    private var pointer: PointerStyle {
        switch click {
        case .write: .link
        case .finish: .default
        default: model.tool == .background ? .default : .rectSelection
        }
    }

    private func forget() {
        (draft, drawn, click) = (nil, nil, .nothing)
    }

    /// What was meant by a drag: the thing it went round, unless ⌘ is held.
    private func fitted(_ drag: DragGesture.Value, in size: CGSize) -> CGRect {
        guard !NSEvent.modifierFlags.contains(.command) else { return CGRect(from: drag.startLocation, to: drag.location) }
        return SmartSelect.crop(from: drag.startLocation, to: drag.location, in: model.things(in: size),
                                window: CGRect(origin: .zero, size: size)).rect
    }

    /// What a click or the drag under way would leave behind.
    @ViewBuilder private func preview(in size: CGSize) -> some View {
        let frame = CGRect(origin: .zero, size: size)
        let hover: ScreenBox? = switch click {
        case .box(let box), .hide(let box), .keep(let box): box
        default: nil
        }
        let rect = draft ?? hover?.rect
        let corner = draft == nil ? hover?.cornerRadius ?? 4 : 4
        switch model.tool {
        case .mark:
            if let rect {
                MarkShape(rect: rect, bounds: frame, style: model.boxStyle, color: Brand.orange, unit: Self.radius, corner: corner)
                ghostNumber(of: Marker(rect, on: frame), in: size)
            }
        case .arrow:
            if let arrow = drawn ?? pointed {
                shaft(arrow, in: size, color: Brand.orange)
                ghostNumber(of: arrow, in: size)
            }
        case .hide:
            if let rect {
                RoundedRectangle(cornerRadius: 4)
                    .fill(Brand.orange.opacity(draft == nil ? 0.16 : 0.24))
                    .strokeBorder(Brand.orange, lineWidth: 1.5)
                    .frame(width: rect.width, height: rect.height)
                    .offset(x: rect.minX, y: rect.minY)
                    .allowsHitTesting(false)
            }
        case .crop:
            let kept = draft ?? model.crop?.applying(CGAffineTransform(scaleX: size.width, y: size.height))
            if let kept {
                Dim(cutout: kept, radius: 0).fill(.black.opacity(0.55), style: FillStyle(eoFill: true))
                    .clipShape(.rect(cornerRadius: Self.corner))
                    .allowsHitTesting(false)
            }
            if let rect = rect ?? kept {
                Rectangle().strokeBorder(Brand.orange, lineWidth: 2)
                    .frame(width: rect.width, height: rect.height)
                    .offset(x: rect.minX, y: rect.minY)
                    .allowsHitTesting(false)
            }
        case .background:
            EmptyView()
        }
    }

    private var pointed: Marker? {
        if case .arrow(let marker) = click { marker } else { nil }
    }

    /// The number the next mark would get.
    @ViewBuilder private func ghostNumber(of marker: Marker, in size: CGSize) -> some View {
        let count = model.markers.count + 1
        if Numbering.shows(model.numbering, markers: count) {
            badge(count, color: Brand.orange)
                .position(NoteSpot(marker, in: size, radius: Self.radius, numbered: true).center)
                .allowsHitTesting(false)
        }
    }

    @ViewBuilder private func hiddenPart(_ area: HiddenArea) -> some View {
        if area.off == true {
            // Private details found but not hidden: one click away while hiding, and no
            // business of any other tool.
            if model.tool == .hide {
                RoundedRectangle(cornerRadius: 3)
                    .strokeBorder(Brand.orange.opacity(0.7), style: StrokeStyle(lineWidth: 1, dash: [3, 2]))
                    .allowsHitTesting(false)
            }
        } else {
            // Grey until the picture with this part hidden is ready, so a new box never
            // looks as if it did nothing.
            (stage?.covered.contains(area) == true ? Color.clear : Color.gray.opacity(0.55))
                .clipShape(.rect(cornerRadius: 3))
                .contentShape(.rect)
                .onTapGesture { model.show(area) }
                .pointerStyle(.link)
                .help("Click to show this again")
                .allowsHitTesting(model.tool == .hide)
        }
    }

    @ViewBuilder private func shaft(_ marker: Marker, in size: CGSize, color: Color) -> some View {
        if let path = marker.arrowPath(in: size, unit: Self.radius) {
            Path(path).fill(color).overlay { Path(path).stroke(.white, lineWidth: 1.5) }
                .allowsHitTesting(false)
        }
    }

    private func badge(_ number: Int, color: Color) -> some View {
        Text("\(number)")
            .font(.system(size: 26 * 0.55, weight: .bold))
            .foregroundStyle(.white)
            .frame(width: 26, height: 26)
            .background(color, in: .circle)
            .overlay { Circle().strokeBorder(.white, lineWidth: 26 * 0.08) }
            .shadow(color: .black.opacity(0.4), radius: 3, y: 1)
    }

    private func spot(of marker: Marker, in size: CGSize) -> NoteSpot {
        NoteSpot(marker, in: size, radius: Self.radius, numbered: model.showsNumbers)
    }

    /// A marker's number. Without numbers it is a small handle in the same place, to click or drag.
    private func number(_ number: Int, of marker: Marker, in size: CGSize) -> some View {
        (model.showsNumbers ? AnyView(badge(number, color: noteColor)) : AnyView(handle(of: marker)))
            .gesture(carry(marker, in: size, start: 2))
            .onTapGesture { model.editing = marker.id }
            .help(marker.note.isEmpty ? "Click to add a note. Drag to move." : "Drag to move.")
            .position(spot(of: marker, in: size).center)
    }

    /// Moves a mark by as much as the pointer moves.
    private func carry(_ marker: Marker, in size: CGSize, start: CGFloat) -> some Gesture {
        DragGesture(minimumDistance: start, coordinateSpace: .named("picture"))
            .onChanged { drag in
                let from = grabbed ?? CGPoint(x: marker.anchor.x * size.width, y: marker.anchor.y * size.height)
                grabbed = from
                model.move(marker.id, to: CGPoint(x: from.x + drag.translation.width, y: from.y + drag.translation.height), in: size)
            }
            .onEnded { _ in
                grabbed = nil
                model.save()
            }
    }

    /// What stands in for a number: a solid pin where the picture sent has one, and a faint
    /// dot on an arrow or a box without a note, which the picture sent leaves bare, so there is
    /// still something to grab. A note is its own handle.
    private func handle(of marker: Marker) -> some View {
        let pin = marker.width == nil && marker.arrowTail == nil
        let bare = marker.note.isEmpty && model.editing != marker.id
        return Circle()
            .fill(noteColor)
            .frame(width: Self.radius, height: Self.radius)
            .overlay { Circle().strokeBorder(.white, lineWidth: 2) }
            .shadow(color: .black.opacity(pin ? 0.35 : 0), radius: 2, y: 1)
            .opacity(pin ? 1 : bare ? 0.6 : 0)
            .frame(width: 26, height: 26)
            .contentShape(.circle)
    }

    /// The end of an arrow whose note is open, to point it at something else.
    private func tip(of marker: Marker, in size: CGSize) -> some View {
        Circle().fill(.white)
            .strokeBorder(noteColor, lineWidth: 2.5)
            .frame(width: 11, height: 11)
            .shadow(color: .black.opacity(0.3), radius: 2, y: 1)
            .frame(width: 24, height: 24)
            .contentShape(.circle)
            .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .named("picture"))
                .onChanged { model.aim(marker.id, at: $0.location, in: size) }
                .onEnded { _ in model.save() })
            .pointerStyle(.grabIdle)
            .help("Drag to point at something else")
            .position(x: marker.x * size.width, y: marker.y * size.height)
    }

    /// A marker's note, where the picture sent has it. It is typed in the very label it will be,
    /// so nothing moves when it opens, grows or is done.
    @ViewBuilder private func note(_ marker: Marker, in size: CGSize) -> some View {
        let typing = model.editing == marker.id
        if typing || !marker.note.isEmpty {
            let spot = spot(of: marker, in: size), side = side(of: marker)
            let place = { @Sendable (bubble: ViewDimensions) -> CGRect in
                let bubble = CGSize(width: bubble.width, height: bubble.height)
                return spot.place(bubble, on: side ?? spot.side(for: bubble, margin: Self.margin), margin: Self.margin)
            }
            Color.clear.overlay(alignment: .topLeading) {
                Hug(width: layout.map { $0.widest / $0.radius * Self.radius } ?? 240) {
                    Text(marker.note.isEmpty ? MarkupModel.prompt : marker.note)
                        .opacity(typing ? 0 : 1)
                        .padding(.trailing, 3)
                        .overlay(alignment: .topLeading) { if typing { field(marker) } }
                }
                .noteBubble(noteColor)
                .contentShape(.rect)
                .onTapGesture { model.editing = marker.id }
                .gesture(drag(noteOf: marker, at: spot, in: size))
                .help(typing ? "" : marker.arrowTail != nil ? "Click to edit. Drag to move." : "Click to edit. Drag to another side.")
                .alignmentGuide(.leading) { -place($0).minX }
                .alignmentGuide(.top) { -place($0).minY }
            }
            .transition(.opacity)
        }
    }

    private func field(_ marker: Marker) -> some View {
        TextField("", text: model.text(of: marker.id), prompt: Text(MarkupModel.prompt).foregroundStyle(.white.opacity(0.65)), axis: .vertical)
            .textFieldStyle(.plain)
            .focused(focused, equals: marker.id)
            .onSubmit { model.editing = nil }
    }

    /// An arrow's note takes the tail with it. Any other goes to the side it is dragged to.
    private func drag(noteOf marker: Marker, at spot: NoteSpot, in size: CGSize) -> AnyGesture<Void> {
        if marker.arrowTail != nil { return AnyGesture(carry(marker, in: size, start: 4).map { _ in }) }
        return AnyGesture(DragGesture(minimumDistance: 4, coordinateSpace: .named("picture"))
            .onChanged { model.pull(marker.id, to: spot.side(toward: $0.location)) }
            .onEnded { _ in model.save() }
            .map { _ in })
    }

    /// The side it was typed on or dragged to, or else the one the picture sent uses. Nil for an
    /// arrow being typed or moved, whose note goes wherever the arrow leaves it room.
    private func side(of marker: Marker) -> Marker.Side? {
        if let side = marker.side ?? (model.editing == marker.id ? model.openSide : nil) { return side }
        if marker.arrowTail != nil, model.editing == marker.id || grabbed != nil { return nil }
        guard let index = model.markers.firstIndex(where: { $0.id == marker.id }),
              let note = layout?.notes[safe: index], note.label != nil else { return nil }
        return note.side
    }

    private var noteColor: Color { Color(nsColor: layout?.color ?? Annotator.markerColor) }
}

/// As wide as its words, up to a width where they wrap.
private struct Hug: Layout {
    let width: CGFloat

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let free = subviews.first?.sizeThatFits(.unspecified) ?? .zero
        return free.width <= width ? free : subviews.first?.sizeThatFits(ProposedViewSize(width: width, height: nil)) ?? .zero
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        subviews.first?.place(at: bounds.origin, proposal: ProposedViewSize(bounds.size))
    }
}

extension View {
    /// The red label a note is shown in, on the picture, while marking and in the editor.
    func noteBubble(_ color: Color) -> some View {
        font(.callout.weight(.semibold))
            .foregroundStyle(.white)
            .tint(.white)
            .padding(.horizontal, 10)
            .padding(.vertical, 6)
            .background(color, in: .rect(cornerRadius: 10))
            .overlay { RoundedRectangle(cornerRadius: 10).strokeBorder(.white, lineWidth: 1.5) }
            .shadow(color: .black.opacity(0.3), radius: 4, y: 1)
    }
}

private extension Array {
    subscript(safe index: Int) -> Element? { indices.contains(index) ? self[index] : nil }
}
