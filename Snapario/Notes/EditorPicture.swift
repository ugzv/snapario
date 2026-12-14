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

    /// The box being drawn, in the picture's own points.
    @State private var draft: CGRect?
    @State private var hover: ScreenBox?
    /// Whether the pointer is on a mark that a click would write a note for.
    @State private var overMark = false
    @State private var arrow: Marker?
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
        .task(id: LayoutKey(markers: model.markers, numbered: model.showsNumbers)) {
            let (current, numbered, item, options) = (model.markers, model.showsNumbers, model.item, ShelfExports.options)
            let made = await Task.detached(priority: .userInitiated) {
                Annotator.noteLayout(for: current, numbered: numbered, on: item, options)
            }.value
            if !Task.isCancelled { layout = made }
        }
    }

    private struct LayoutKey: Equatable {
        let markers: [Marker]
        let numbered: Bool
    }

    /// Everything on top of the picture, which is `size` on screen.
    private func marks(in size: CGSize) -> some View {
        ZStack(alignment: .topLeading) {
            Color.clear
                .contentShape(.rect)
                .onTapGesture { point in
                    model.click(at: point, in: size, target: model.target(at: point, in: size))
                    forget()
                }
                .onContinuousHover { phase in
                    if case .active(let point) = phase, draft == nil {
                        arrow = model.tool == .arrow ? .pointing(to: point, in: size) : nil
                        let target = model.target(at: point, in: size)
                        overMark = model.tool == .mark && model.marked(at: point, in: size, target: target) != nil
                        hover = overMark ? nil : target
                    } else if draft == nil {
                        forget()
                    }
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
                          color: noteColor, unit: 13, corner: corner)
            }
            ForEach(Array(model.markers.enumerated()), id: \.element.id) { index, marker in
                if marker.arrowTail != nil { shaft(marker, in: size, color: noteColor) }
                // Numbers answer to both marking tools, so any mark can get a note, be moved or be
                // removed. Hiding leaves them alone, so a cover can start anywhere.
                number(index + 1, of: marker, in: size)
                    .allowsHitTesting(model.tool.marks)
            }
        }
        // On the whole layer, so a box can start anywhere, also on a part that is already
        // hidden. Numbers and notes keep their own drags.
        .gesture(DragGesture(minimumDistance: 6)
            .onChanged { drag in
                switch model.tool {
                case .arrow: arrow = .pointing(to: drag.location, from: drag.startLocation, in: size)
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
        .pointerStyle(overMark ? .link : model.tool == .background ? .default : .rectSelection)
    }

    private func forget() {
        (hover, arrow, draft, overMark) = (nil, nil, nil, false)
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
        let rect = draft ?? hover?.rect
        let corner = draft == nil ? hover?.cornerRadius ?? 4 : 4
        let numbered = Numbering.shows(model.numbering, markers: model.markers.count + 1)
        switch model.tool {
        case .mark:
            if let rect {
                MarkShape(rect: rect, bounds: frame, style: model.boxStyle, color: Brand.orange, unit: 13, corner: corner)
                if numbered {
                    badge(model.markers.count + 1, color: Brand.orange)
                        .position(x: rect.minX - 13 * NoteLayout.numberOffset, y: rect.minY - 13 * NoteLayout.numberOffset)
                        .allowsHitTesting(false)
                }
            }
        case .arrow:
            if let arrow {
                shaft(arrow, in: size, color: Brand.orange)
                if numbered {
                    badge(model.markers.count + 1, color: Brand.orange)
                        .position(x: arrow.anchor.x * size.width, y: arrow.anchor.y * size.height)
                        .allowsHitTesting(false)
                }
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
        if let path = marker.arrowPath(in: size, unit: 13) {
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

    /// A marker's number, with its note beside it. Without numbers it is a small handle in
    /// the same place, to click or drag.
    private func number(_ number: Int, of marker: Marker, in size: CGSize) -> some View {
        // A box's number sits off its corner, as in the picture sent.
        let off = marker.width == nil ? 0 : 13 * NoteLayout.numberOffset
        let numbered = model.showsNumbers
        let alignment: Alignment = switch side(of: marker, in: size) {
        case .right: .leading
        case .left: .trailing
        case .below: .top
        case .above: .bottom
        }
        let gap = numbered ? Self.numberedGap : Self.handleGap
        return (numbered ? AnyView(badge(number, color: noteColor)) : AnyView(handle(of: marker)))
            .gesture(DragGesture(minimumDistance: 2, coordinateSpace: .named("picture"))
                .onChanged { model.move(marker.id, to: CGPoint(x: $0.location.x + off, y: $0.location.y + off), in: size) }
                .onEnded { _ in model.save() })
            .onTapGesture { model.editing = marker.id }
            // The note sits beside its number, as it will in the picture that gets sent,
            // and is typed right there.
            .overlay(alignment: alignment) {
                note(marker, in: size)
                    .fixedSize()
                    .alignmentGuide(.leading) { $0[.leading] - gap }
                    .alignmentGuide(.trailing) { $0[.trailing] + gap }
                    .alignmentGuide(.top) { $0[.top] - gap }
                    .alignmentGuide(.bottom) { $0[.bottom] + gap }
            }
            .animation(.snappy(duration: 0.2), value: alignment)
            .position(x: marker.anchor.x * size.width - off, y: marker.anchor.y * size.height - off)
            .zIndex(model.editing == marker.id ? 1 : 0)
    }

    /// What stands in for a number: a solid pin where the picture sent has one, and a faint
    /// dot on an arrow or a box, which the picture sent leaves bare, so there is still
    /// something to grab.
    private func handle(of marker: Marker) -> some View {
        let spot = marker.width == nil && marker.arrowTail == nil
        return Circle()
            .fill(noteColor)
            .frame(width: 13, height: 13)
            .overlay { Circle().strokeBorder(.white, lineWidth: 2) }
            .shadow(color: .black.opacity(spot ? 0.35 : 0), radius: 2, y: 1)
            .opacity(spot ? 1 : 0.6)
            .frame(width: 26, height: 26)
            .contentShape(.circle)
    }

    /// A marker's note: a field while it is being typed, a label after.
    @ViewBuilder private func note(_ marker: Marker, in size: CGSize) -> some View {
        if model.editing == marker.id {
            HStack(spacing: 6) {
                TextField("", text: model.text(of: marker.id), prompt: Text("Add a note").foregroundStyle(.white.opacity(0.65)), axis: .vertical)
                    .textFieldStyle(.plain)
                    .lineLimit(1...4)
                    .frame(width: 210)
                    .focused(focused, equals: marker.id)
                    .onSubmit { model.editing = nil }
                Group {
                    if marker.width != nil {
                        let lit = marker.style == .highlight
                        Button("Highlight", systemImage: "highlighter") { model.toggleHighlight(marker.id) }
                            .padding(3)
                            .background(.white.opacity(lit ? 0.28 : 0), in: .rect(cornerRadius: 5))
                            .help(lit ? "Draw as an outline" : "Draw as a highlight")
                            .accessibilityAddTraits(lit ? .isSelected : [])
                    }
                    Button("Remove Mark", systemImage: "trash") { model.remove(marker) }
                        .help("Remove this mark and its note")
                }
                .labelStyle(.iconOnly)
                .buttonStyle(.plain)
            }
            .noteBubble(noteColor)
        } else if !marker.note.isEmpty {
            Text(marker.note)
                .lineLimit(4)
                .frame(maxWidth: 260, alignment: .leading)
                .fixedSize(horizontal: false, vertical: true)
                .noteBubble(noteColor)
                .onTapGesture { model.editing = marker.id }
                // Drag the note around its number to put it on another side.
                .gesture(DragGesture(minimumDistance: 4, coordinateSpace: .named("picture"))
                    .onChanged { model.pull(marker.id, toward: $0.location, in: size) }
                    .onEnded { _ in model.save() })
                .help("Click to edit. Drag to reposition the note.")
        } else if model.tool.marks {
            // A number alone says nothing, so it offers its note. Seen here, never in the
            // picture that is sent.
            Button { model.editing = marker.id } label: {
                Label(model.fresh == marker.id ? "Type a note" : "Add Note", systemImage: model.fresh == marker.id ? "keyboard" : "plus")
                    .font(.caption.weight(.semibold))
                    .foregroundStyle(noteColor)
                    .padding(.horizontal, 8).padding(.vertical, 4)
                    .background(.white.opacity(0.92), in: .capsule)
                    .overlay { Capsule().strokeBorder(noteColor.opacity(0.55), style: StrokeStyle(lineWidth: 1, dash: [3, 2])) }
                    .shadow(color: .black.opacity(0.18), radius: 3, y: 1)
            }
            .buttonStyle(.plain)
        }
    }

    private var noteColor: Color { Color(nsColor: layout?.color ?? Annotator.markerColor) }

    /// Which side of its number a note sits on. A side the user dragged it to stays. Otherwise
    /// the side the picture sent uses, or, until the picture has been looked at, right, or left
    /// near the right edge. Either gives way to a side where the note, as large as it is on
    /// screen, stays inside the picture instead of running off it.
    private func side(of marker: Marker, in size: CGSize) -> NoteLayout.Side {
        if let chosen = marker.side { return chosen }
        var preferred: NoteLayout.Side = marker.anchor.x > 0.62 ? .left : .right
        if let index = model.markers.firstIndex(where: { $0.id == marker.id }), let note = layout?.notes[safe: index], note.label != nil {
            preferred = note.side
        }
        let off = marker.width == nil ? 0 : 13 * NoteLayout.numberOffset
        let center = CGPoint(x: marker.anchor.x * size.width - off, y: marker.anchor.y * size.height - off)
        // The note starts `gap` from the middle of a 26-point number or handle, less its radius.
        let reach = (model.showsNumbers ? Self.numberedGap : Self.handleGap) - 13
        return Marker.Side.fitting(bubbleSize(of: marker), beside: center, reach: reach, in: size, preferring: preferred)
    }

    private static let numberedGap: CGFloat = 32
    private static let handleGap: CGFloat = 17

    /// How much room a marker's note takes on screen: the field while it is typed, the words
    /// once written, or the Add Note chip.
    private func bubbleSize(of marker: Marker) -> CGSize {
        if model.editing == marker.id { return CGSize(width: marker.width == nil ? 256 : 284, height: 40) }
        let words = marker.note.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !words.isEmpty else { return CGSize(width: 120, height: 26) }
        let measured = Annotator.size(Annotator.text(words, .systemFont(ofSize: 12, weight: .semibold), .white), width: 240)
        return CGSize(width: measured.width + 20, height: measured.height + 12)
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
