import SnaparioCore
import SwiftUI

/// The picture as it will be shared, background and all, and where the original lies in it.
struct Stage {
    var background: CaptureFrame.Background?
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
    @State private var pencil = PencilLine()
    /// The box being drawn, and its wait for the hand to stop.
    @State private var box: SmartSelect.BoxDrag?
    @State private var resting: Task<Void, Never>?
    @State private var feel = Feel()
    /// The mark taken hold of by its line, as it was, and by what.
    @State private var held: (marker: Marker, grip: Marker.Grip)?
    /// What a click would do where the pointer is.
    @State private var click = MarkupModel.Click.nothing
    /// Where the pointer is, while it is over the picture.
    @State private var pointer: CGPoint?
    /// Where a mark was when it was picked up, so it does not jump to the pointer.
    @State private var grabbed: CGPoint?
    @Environment(\.accessibilityReduceMotion) private var calm
    private static let radius = MarkupModel.radius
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
                    .id(stage.background)
                    // The new one fades in over the old, so the window never shows through.
                    .transition(.asymmetric(insertion: .opacity, removal: .opacity.animation(calm ? nil : .linear(duration: 0.05).delay(0.22))))
                // Outside the clip, so a note near the edge is never cut off.
                GeometryReader { room in
                    let place = stage.place.scaled(to: room.size)
                    marks(in: place.size)
                        .frame(width: place.width, height: place.height)
                        .offset(x: place.minX, y: place.minY)
                }
            }
        }
        .task(id: LayoutKey(markers: model.markers, numbered: model.showsNumbers, ready: model.small != nil)) {
            guard !model.markers.isEmpty, let small = model.small else { layout = nil; return }
            let (current, numbered, item, options) = (model.markers, model.showsNumbers, model.item, ShelfExports.options)
            let made = await Task.detached(priority: .userInitiated) {
                Annotator.noteLayout(for: current, numbered: numbered, on: item, small: small, options)
            }.value
            guard !Task.isCancelled else { return }
            layout = made
            if let color = made?.color { model.clearest = color }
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
                // One gesture for both, so a click with an unsteady hand is still a click.
                .gesture(DragGesture(minimumDistance: 0)
                    .onChanged { if $0.isDrag || isDrawing { draw($0, in: size) } }
                    .onEnded { drag in
                        if drag.isDrag || isDrawing { finish(drag, in: size) } else { model.click(at: drag.startLocation, in: size) }
                        forget()
                    })
                .onContinuousHover { phase in
                    pointer = if case .active(let point) = phase { point } else { nil }
                    guard draft == nil, drawn == nil else { return }
                    if let point = pointer {
                        let next = model.meaning(of: point, in: size)
                        if next != click { click = next }
                    } else { forget() }
                }
                .onChange(of: model.tool) { forget() }
                .onChange(of: model.looked) {
                    if let pointer, !isDrawing { click = model.meaning(of: pointer, in: size) }
                }
            ForEach(model.hidden) { area in
                let box = area.rect.scaled(to: size)
                hiddenPart(area)
                    .frame(width: box.width, height: box.height)
                    .offset(x: box.minX, y: box.minY)
            }
            VanishLayer(hidden: model.hidden, covered: stage?.covered ?? [], picture: stage?.image, place: stage?.place ?? .zero, hand: model.hand, thing: model.went)
            preview(in: size)
            ForEach(model.markers) { marker in
                if let drawn = marker.strokePath(in: size) {
                    PencilShape(path: drawn, color: noteColor(marker), unit: Self.radius)
                } else if let box = marker.box?.scaled(to: size) {
                    MarkShape(rect: box, bounds: CGRect(origin: .zero, size: size), style: marker.style ?? .outline,
                              color: noteColor(marker), unit: Self.radius, corner: marker.cornerRadius(in: box.size) ?? 4)
                }
            }
            // Numbers and notes answer to both marking tools, so any mark can get a note, be moved
            // or be removed. Hiding leaves them alone, so a cover can start anywhere.
            Group {
                ForEach(Array(model.markers.enumerated()), id: \.element.id) { index, marker in
                    if marker.arrowTail != nil { shaft(marker, in: size, color: noteColor(marker)) }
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
        .gesture(DragGesture(minimumDistance: MarkupModel.shortestDrag)
            .onChanged { draw($0, in: size) }
            .onEnded { drag in
                finish(drag, in: size)
                forget()
            })
        .allowsHitTesting(model.tool != .background)
        .coordinateSpace(.named("picture"))
        .pointerStyle(pointerStyle)
    }

    private var pointerStyle: PointerStyle {
        switch click {
        case .write: .link
        default: model.tool == .background ? .default : .rectSelection
        }
    }

    private var isDrawing: Bool { draft != nil || drawn != nil || held != nil }

    /// Shows what the drag under way would leave, or moves the mark it started on.
    private func draw(_ drag: DragGesture.Value, in size: CGSize) {
        if held == nil, !isDrawing { held = model.grip(at: drag.startLocation, in: size) }
        if let held { return model.drag(held.marker, by: held.grip, from: drag.startLocation, to: drag.location, in: size) }
        switch model.tool {
        case .arrow: drawn = model.arrow(from: drag.startLocation, to: drag.location, in: size)
        case .pencil:
            let frame = CGRect(origin: .zero, size: size)
            let show = { drawn = pencil.isLine ? Marker(stroke: pencil.line, on: frame) : nil }
            if drawn == nil { pencil.begin(at: drag.startLocation) }
            pencil.move(to: drag.location, in: frame, tidying: !NSEvent.modifierFlags.contains(.command)) {
                show()
                Trackpad.tap(on: Pencil.bounds(of: pencil.line), for: .found, by: &feel)
            }
            show()
        case .mark, .crop: fit(drag, in: size)
        // Never fitted to what is there: a cover must reach as far as it was drawn.
        case .hide: draft = CGRect(from: drag.startLocation, to: drag.location)
        case .background: break
        }
    }

    private func finish(_ drag: DragGesture.Value, in size: CGSize) {
        if held != nil { return model.save() }
        if model.tool == .mark || model.tool == .crop { settle(at: drag.location, in: size) }
        switch model.tool {
        case .arrow: model.addArrow(to: drag.location, from: drag.startLocation, in: size)
        case .pencil: if pencil.isLine { model.addLine(pencil.line, in: size) } else { model.click(at: drag.startLocation, in: size) }
        case .mark:
            // Too thin to be a box: the click it started as.
            guard let draft, draft.width > 4, draft.height > 4 else { return model.click(at: drag.startLocation, in: size) }
            model.addBox(draft, corner: model.targets(in: size).boxes.first { $0.rect.isClose(to: draft, within: 2) }?.cornerRadius, in: size)
        case .crop: if let draft { model.keep(draft, in: size) }
        case .hide:
            model.hand = drag.location.shares(of: size)
            if let draft { model.hide(drawn: draft, in: size) }
        case .background: break
        }
    }

    private func forget() {
        resting?.cancel()
        pencil.stop()
        (draft, drawn, click, box, held) = (nil, nil, .nothing, nil, nil)
        feel.startAgain()
    }

    /// The box under the hand, which goes to the thing it is drawn round once the hand slows
    /// down there or stops. ⌘ leaves it as drawn.
    private func fit(_ drag: DragGesture.Value, in size: CGSize) {
        var next = box ?? SmartSelect.BoxDrag(from: drag.startLocation, time: drag.time.timeIntervalSinceReferenceDate)
        next.move(to: drag.location, time: drag.time.timeIntervalSinceReferenceDate, in: model.targets(in: size),
                  window: CGRect(origin: .zero, size: size), snapping: !NSEvent.modifierFlags.contains(.command))
        show(next)
        resting?.cancel()
        resting = Task {
            try? await Task.sleep(for: .milliseconds(140))
            if !Task.isCancelled { settle(at: drag.location, in: size) }
        }
    }

    private func settle(at point: CGPoint, in size: CGSize) {
        resting?.cancel()
        guard var next = box else { return }
        next.rest(at: point, in: model.targets(in: size), window: CGRect(origin: .zero, size: size), snapping: !NSEvent.modifierFlags.contains(.command))
        show(next)
    }

    private func show(_ next: SmartSelect.BoxDrag) {
        // One too thin to be a box is a click.
        if let now = next.held, now != box?.held, next.rect.width > 4, next.rect.height > 4 {
            Trackpad.tap(on: now, for: .found, by: &feel)
        }
        withAnimation(calm || next.held == box?.held ? nil : .snappy(duration: 0.16)) { (box, draft) = (next, next.rect) }
    }

    /// What a click or the drag under way would leave behind.
    @ViewBuilder private func preview(in size: CGSize) -> some View {
        let frame = CGRect(origin: .zero, size: size)
        let hover: ScreenBox? = switch click {
        case .box(let box), .keep(let box): box
        default: nil
        }
        let color = model.color.map { Color(nsColor: NoteLayout.color($0)) } ?? Brand.orange
        let rect = draft ?? hover?.rect
        let corner = draft == nil ? hover?.cornerRadius ?? 4 : 4
        switch model.tool {
        case .mark:
            if let rect {
                MarkShape(rect: rect, bounds: frame, style: model.boxStyle, color: color, unit: Self.radius, corner: corner)
                ghostNumber(of: Marker(rect, on: frame), in: size)
            }
        case .arrow:
            if let arrow = drawn ?? pointed {
                shaft(arrow, in: size, color: color)
                ghostNumber(of: arrow, in: size)
            }
        case .pencil:
            if let line = drawn ?? pointed, let path = line.strokePath(in: size) {
                PencilShape(path: path, color: color, unit: Self.radius).opacity(drawn == nil ? 0.55 : 1)
            }
        case .hide:
            if let draft {
                HideOutline(thing: HideAim.Thing(spot: HideSpot.Spot(draft.shares(of: size)), drawn: true), size: size)
            } else if case .hide(let thing) = click {
                HideOutline(thing: thing, size: size)
            }
        case .crop:
            let kept = draft ?? model.crop?.scaled(to: size)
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
        switch click {
        case .arrow(let marker), .line(let marker): marker
        default: nil
        }
    }

    /// The number the next mark would get.
    @ViewBuilder private func ghostNumber(of marker: Marker, in size: CGSize) -> some View {
        let count = model.markers.count + 1
        if Numbering.shows(model.numbering, markers: count) {
            NumberBadge(number: count, color: model.color.map { Color(nsColor: NoteLayout.color($0)) } ?? Brand.orange, radius: Self.radius)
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
            // Nothing is left to see of what was erased, so while hiding it says where it was.
            let shows = area.erased == true && model.tool == .hide && stage?.covered.contains(area) == true
            RoundedRectangle(cornerRadius: 3)
                .strokeBorder(.secondary.opacity(shows ? 0.5 : 0), style: StrokeStyle(lineWidth: 1, dash: [2, 3]))
                .animation(shows && !calm ? .easeOut(duration: 0.3).delay(0.7) : nil, value: shows)
                .contentShape(.rect)
                .onTapGesture { model.show(area) }
                .pointerStyle(.link)
                .help("Click to show this again")
                .allowsHitTesting(model.tool == .hide)
        }
    }

    @ViewBuilder private func shaft(_ marker: Marker, in size: CGSize, color: Color) -> some View {
        if let path = marker.arrowPath(in: size, unit: Self.radius) {
            ArrowShape(path: path, color: color)
        }
    }

    private func spot(of marker: Marker, in size: CGSize) -> NoteSpot {
        NoteSpot(marker, in: size, radius: Self.radius, numbered: model.showsNumbers)
    }

    /// A marker's number. Without numbers it is a small handle in the same place, to click or drag.
    private func number(_ number: Int, of marker: Marker, in size: CGSize) -> some View {
        (model.showsNumbers ? AnyView(NumberBadge(number: number, color: noteColor(marker), radius: Self.radius)) : AnyView(handle(of: marker)))
            .gesture(carry(marker, in: size, start: 2))
            .onTapGesture { model.editing = marker.id }
            .help(marker.note.isEmpty ? "Click to add a note. Drag to move." : "Drag to move.")
            .position(spot(of: marker, in: size).center)
    }

    /// Moves a mark by as much as the pointer moves.
    private func carry(_ marker: Marker, in size: CGSize, start: CGFloat) -> some Gesture {
        DragGesture(minimumDistance: start, coordinateSpace: .named("picture"))
            .onChanged { drag in
                let from = grabbed ?? marker.anchor.scaled(to: size)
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
            .fill(noteColor(marker))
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
            .strokeBorder(noteColor(marker), lineWidth: 2.5)
            .frame(width: 11, height: 11)
            .shadow(color: .black.opacity(0.3), radius: 2, y: 1)
            .frame(width: 24, height: 24)
            .contentShape(.circle)
            .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .named("picture"))
                .onChanged { model.aim(marker.id, at: $0.location, in: size) }
                .onEnded { _ in model.save() })
            .pointerStyle(.grabIdle)
            .help("Drag to point at something else")
            .position(marker.tip.scaled(to: size))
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
                .noteBubble(noteColor(marker))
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

    private func noteColor(_ marker: Marker) -> Color { Color(nsColor: marker.color.map(NoteLayout.color) ?? layout?.color ?? Annotator.markerColor) }
}

private extension DragGesture.Value {
    var isDrag: Bool { hypot(translation.width, translation.height) >= MarkupModel.shortestDrag }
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

private extension Array {
    subscript(safe index: Int) -> Element? { indices.contains(index) ? self[index] : nil }
}
