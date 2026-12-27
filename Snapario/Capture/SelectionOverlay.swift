import AppKit
import Observation
import SnaparioCore
import SwiftUI

/// Draws the selection: the dimmed screen with a clear cut-out, the highlight that glides to
/// whatever is under the pointer, the frame of a drag, and small dark labels. It takes no
/// input; the AppKit view beneath it does.
struct SelectionOverlay: View {
    let state: SelectionState
    let still: CGImage?
    let picture: (CGWindowID) async -> Shot?
    @State private var preview: (request: Request, shot: Shot)?

    /// A window's picture is asked for again when something has vanished from it.
    private struct Request: Equatable {
        var target: SelectionState.Target
        var gone: [HiddenArea]
    }

    @Environment(\.accessibilityReduceMotion) private var calm
    @AppStorage(Setting.magnifier) private var magnifier = true
    @State private var shown = false


    var body: some View {
        GeometryReader { proxy in
            let bounds = CGRect(origin: .zero, size: proxy.size)
            if let marking = state.marking {
                MarkingOverlay(marking: marking)
            } else {
                picking(in: bounds)
            }
        }
        .ignoresSafeArea()
        .fontDesign(.rounded)
        // The screen dims in as the selection opens, so the freeze is felt and not a jolt.
        .opacity(shown || calm ? 1 : 0)
        .onAppear { withAnimation(calm ? nil : .easeOut(duration: 0.12)) { shown = true } }
    }

    private func picking(in bounds: CGRect) -> some View {
        let target = state.target
        let requested = target.flatMap { $0.source == nil ? nil : Request(target: $0, gone: state.vanishing.hidden) }
        let shot = requested == preview?.request ? preview?.shot : nil
        let radius = shot?.cornerRadius ?? target.map {
            $0.outlineRadius
        } ?? 0
        let focus = !state.recording && target != nil

        return ZStack(alignment: .topLeading) {
            if let covered = state.vanishing.covered?.picture, !state.recording {
                Image(decorative: covered, scale: 1).resizable().frame(width: bounds.width, height: bounds.height)
            }
            // Under the dark, as it is still a part of the screen.
            VanishLayer(hidden: state.vanishing.hidden, covered: state.vanishing.covered?.areas ?? [],
                        picture: state.vanishing.covered?.picture ?? still, hand: state.vanishing.hand, thing: state.vanishing.went)
                .frame(width: bounds.width, height: bounds.height)
                .opacity(state.recording ? 0 : 1)
            ZStack(alignment: .topLeading) {
                // A drag keeps the dark of what was pointed at before it, with a hole of its own.
                Dim(cutout: shot == nil ? (target?.rect ?? .zero) : .zero, radius: radius)
                    .fill(.black.opacity(focus ? (target?.window == nil ? 0.48 : 0.66) : 0.3), style: FillStyle(eoFill: true))
                    .animation(calm ? nil : .easeOut(duration: 0.14), value: focus)
                    .opacity(state.area == nil ? 1 : 0)
                if let shot, let target {
                    let rect = target.rect
                    Image(decorative: shot.image, scale: shot.scale)
                        .resizable()
                        .frame(width: rect.width, height: rect.height)
                        .shadow(color: .black.opacity(0.35), radius: 12, y: 4)
                        .offset(x: rect.minX, y: rect.minY)
                        .transition(.opacity.animation(calm ? nil : .easeOut(duration: 0.12)))
                }
                if let target {
                    highlight(target, radius: radius, in: bounds)
                }
            }
            .modifier(FocusMotion(rect: target?.rect, stepped: target?.stepped == true))
            if let thing = state.vanishing.aim, target != nil { HideOutline(thing: thing, size: bounds.size) }

            // Keep the drag guides off the content once an element is in focus.
            if !state.windowMode, !state.overBar, state.area == nil,
               target == nil || (state.recording && target?.window != nil), let pointer = state.pointer {
                guides(at: pointer, in: bounds, labelled: target == nil)
            }
            if let area = state.area {
                DragFrame(area: area, fit: state.fit, glide: state.glide, turn: Double(state.glide.turn))
                    .animation(calm ? nil : .smooth(duration: 0.16), value: state.glide.turn)
                if let end = state.suggestion {
                    suggestedCorner(end, area: area).id(end)
                        .transition(.opacity.animation(calm ? nil : .easeOut(duration: 0.14)))
                }
            }
            ForEach(Array(state.batch.picks.items.enumerated()), id: \.offset) { index, pick in
                if pick.screen == state.display {
                    RoundedRectangle(cornerRadius: pick.radius ?? 0, style: .circular)
                        .fill(Brand.orange.opacity(0.13))
                        .strokeBorder(Brand.orange, lineWidth: 2)
                        .frame(width: pick.rect.width, height: pick.rect.height)
                        .overlay(alignment: .topLeading) {
                            Text("\(index + 1)").font(.caption.bold()).foregroundStyle(.white)
                                .frame(width: 22, height: 22).background(Brand.orange, in: .circle)
                                .shadow(radius: 2)
                        }
                        .offset(x: pick.rect.minX, y: pick.rect.minY)
                }
            }
            if state.scrollChosen, state.area == nil, let bar = state.bar {
                ScrollSteps()
                    .position(x: bar.midX, y: bar.minY > bounds.midY ? bar.minY - 44 : bar.maxY + 44)
                    .transition(.opacity.combined(with: .offset(y: calm ? 0 : 10)).animation(.smooth(duration: 0.22)))
            }
            if let area = state.area, !area.isEmpty, let pointer = state.pointer {
                callout(for: area, pointer: pointer, in: bounds)
            }
        }
        .task(id: requested) {
            preview = nil
            guard let requested, let source = requested.target.source, let window = requested.target.sourceRect else { return }
            // Don't fetch a window for every control crossed on the way.
            if !state.windowMode {
                do { try await Task.sleep(for: .milliseconds(110)) } catch { return }
            }
            guard let shot = await picture(source.id), !Task.isCancelled,
                  let portion = shot.portion(requested.target.rect, of: window) else { return }
            preview = (requested, requested.target.window == nil ? portion.isolated(requested.target.frame) : portion)
        }
    }

    // MARK: What a click takes

    private func highlight(_ target: SelectionState.Target, radius: CGFloat, in bounds: CGRect) -> some View {
        let rect = target.rect
        let frame = rect.insetBy(dx: -2, dy: -2).intersection(bounds)
        let margin: CGFloat = (target.window == nil ? 62 : 90) + (state.recording || state.vanishNext ? 66 : state.scrollChosen ? 100 : 0)

        return ZStack(alignment: .topLeading) {
            FocusOutline(radius: radius + 2)
                .overlay { FocusPulse(radius: radius + 2, color: Brand.orange).id(rect) }
                .frame(width: frame.width, height: frame.height)
                .offset(x: frame.minX, y: frame.minY)
            if let part = target.points {
                FocusOutline(radius: part.cornerRadius ?? 7)
                    .frame(width: part.rect.width, height: part.rect.height)
                    .offset(x: part.rect.minX, y: part.rect.minY)
            }

            HStack(spacing: 7) {
                if let window = target.window {
                    if let icon = NSRunningApplication(processIdentifier: window.pid)?.icon {
                        Image(nsImage: icon).resizable().frame(width: 18, height: 18)
                    }
                    Text(window.name ?? "Window").fontWeight(.semibold)
                } else {
                    Image(systemName: state.thing.symbol).frame(width: 16)
                    Text(state.thing.rawValue).fontWeight(.semibold)
                }
                if state.recording { Text("Click or ↩ to select") }
                if state.vanishNext { Text("Click to make it vanish") }
                if state.scrollChosen { Text(target.isColumn ? "Click to capture from here down" : "Click to capture its whole page") }
                if target.learned { Image(systemName: "scope").foregroundStyle(Brand.orange) }
                if state.hasLevels {
                    Image(systemName: "chevron.up.chevron.down")
                        .imageScale(.small)
                        .foregroundStyle(.secondary)
                }
            }
            .modifier(DarkLabel())
            .position(labelSpot(of: rect, in: bounds, margin: margin))
        }
    }

    /// Below it, or above where the screen ends or the choices are, or else inside.
    private func labelSpot(of rect: CGRect, in bounds: CGRect, margin: CGFloat) -> CGPoint {
        let x = min(max(rect.midX, margin), bounds.maxX - margin)
        let below = rect.maxY + 38 < bounds.maxY
            && state.bar?.intersects(CGRect(x: x - margin, y: rect.maxY, width: margin * 2, height: 38)) != true
        return CGPoint(x: x, y: below ? rect.maxY + 24 : rect.minY - 38 > bounds.minY ? rect.minY - 24 : rect.maxY - 22)
    }

    // MARK: A drag

    /// One quiet corner on the dimmed screen, without a second selection outline.
    private func suggestedCorner(_ end: CGPoint, area: CGRect) -> some View {
        let dx: CGFloat = end.x > area.midX ? -1 : 1
        let dy: CGFloat = end.y > area.midY ? -1 : 1
        let corner = Path { path in
            path.move(to: CGPoint(x: end.x + 23 * dx, y: end.y))
            path.addLine(to: end)
            path.addLine(to: CGPoint(x: end.x, y: end.y + 23 * dy))
        }
        return corner.stroke(.white.opacity(0.85), style: StrokeStyle(lineWidth: 4, lineCap: .round))
            .overlay { corner.stroke(Brand.orange, style: StrokeStyle(lineWidth: 2, lineCap: .round)) }
            .shadow(color: .black.opacity(0.35), radius: 2, y: 1)
    }

    /// The size, and the corner up close. Both stay beside the hand and off what is being taken,
    /// unless the screen ends there. Once it has caught, the size goes where it is for a click.
    @ViewBuilder private func callout(for area: CGRect, pointer: CGPoint, in bounds: CGRect) -> some View {
        let label = Text("\(Int(area.width)) × \(Int(area.height))").monospacedDigit().modifier(DarkLabel())
        if state.fit != nil {
            label.position(labelSpot(of: area, in: bounds, margin: 62)).transition(.opacity.animation(.easeOut(duration: 0.12)))
        } else {
            let right = pointer.x >= area.midX, down = pointer.y >= area.midY
            let sample = magnifier && !state.recording ? (state.vanishing.covered?.picture ?? still).flatMap { loupe($0, area: area, pointer: pointer, in: bounds) } : nil
            let size = sample == nil ? CGSize(width: 76, height: 26) : CGSize(width: Self.loupeSize, height: Self.loupeSize + 34)
            let edge = CGPoint(x: right ? max(pointer.x, area.maxX) : min(pointer.x, area.minX),
                               y: down ? max(pointer.y, area.maxY) : min(pointer.y, area.minY))
            let spot = [(true, true), (true, false), (false, true), (false, false)].lazy.map { outX, outY in
                CGRect(x: right == outX ? edge.x + 12 : edge.x - 12 - size.width,
                       y: down == outY ? edge.y + 12 : edge.y - 12 - size.height, width: size.width, height: size.height)
            }
            let best = spot.first { bounds.insetBy(dx: 8, dy: 8).contains($0) } ?? spot[3]
            VStack(spacing: 8) {
                sample
                label
            }
            .position(x: best.midX, y: best.midY)
            .transition(.opacity.animation(.easeOut(duration: 0.12)))
        }
    }

    private static let loupeSize: CGFloat = 96

    /// The moving corner of the frame, four times as large, as it lies on the picture.
    /// Only the small patch around it is resampled. The saved screenshot still comes
    /// directly from the frozen screen.
    private func loupe(_ image: CGImage, area: CGRect, pointer: CGPoint, in bounds: CGRect) -> AnyView? {
        let pixels = CGSize(width: image.width, height: image.height)
        let zoom: CGFloat = 4, middle = Self.loupeSize / 2
        guard let sample = SmartSelect.loupe(area, pointer: pointer, screen: bounds.size, pixels: pixels, radius: middle / zoom),
              let crop = image.cropping(to: sample.crop) else { return nil }
        let inside = CGRect(x: pointer.x >= area.midX ? -middle : middle, y: pointer.y >= area.midY ? -middle : middle,
                            width: Self.loupeSize, height: Self.loupeSize)
        return AnyView(ZStack(alignment: .topLeading) {
            Color.black
            Image(decorative: crop, scale: 1)
                .resizable().interpolation(.none)
                .frame(width: sample.crop.width * zoom * bounds.width / pixels.width,
                       height: sample.crop.height * zoom * bounds.height / pixels.height)
                .offset(x: sample.offset.x * zoom, y: sample.offset.y * zoom)
            Dim(cutout: inside, radius: 0).fill(.black.opacity(0.48), style: FillStyle(eoFill: true))
            Rectangle().stroke(.white, lineWidth: 1.5).shadow(color: .black.opacity(0.6), radius: 1)
                .frame(width: inside.width, height: inside.height).offset(x: inside.minX, y: inside.minY)
        }
        .frame(width: Self.loupeSize, height: Self.loupeSize)
        .clipShape(Circle())
        .overlay(Circle().strokeBorder(.white, lineWidth: 2))
        .shadow(color: .black.opacity(0.35), radius: 6, y: 2))
    }

    // MARK: Before a drag

    private func guides(at pointer: CGPoint, in bounds: CGRect, labelled: Bool) -> some View {
        ZStack(alignment: .topLeading) {
            Rectangle().fill(.white.opacity(labelled ? 0.45 : 0.22))
                .frame(width: bounds.width, height: 1)
                .offset(y: pointer.y.rounded())
            Rectangle().fill(.white.opacity(labelled ? 0.45 : 0.22))
                .frame(width: 1, height: bounds.height)
                .offset(x: pointer.x.rounded())
            if labelled {
                let right = pointer.x + 110 < bounds.maxX
                let down = pointer.y + 44 < bounds.maxY
                Text("Drag an area")
                    .modifier(DarkLabel())
                    .offset(x: right ? pointer.x + 14 : pointer.x - 96, y: down ? pointer.y + 14 : pointer.y - 38)
            }
        }
    }
}

/// What to do with the Scroll button on, from the pick to the finished picture.
struct ScrollSteps: View {
    var itself = AutoScroll.isReady

    var body: some View {
        HStack(spacing: 12) {
            step(1, "Click the page", "or drag over part of it")
            next
            step(2, itself ? "Snapario scrolls it" : "Scroll down", itself ? "keep the pointer on the page" : "not too fast")
            next
            step(3, itself ? "Saved at the end" : "Press ↩", itself ? "↩ stops sooner" : "when it has it all")
        }
        .foregroundStyle(.white)
        .padding(.horizontal, 16)
        .padding(.vertical, 11)
        .background(.black.opacity(0.6), in: .rect(cornerRadius: 18))
        .glassEffect(.regular, in: .rect(cornerRadius: 18))
        .environment(\.colorScheme, .dark)
        .fixedSize()
        .accessibilityElement(children: .combine)
    }

    private var next: some View {
        Image(systemName: "chevron.right").font(.caption.weight(.semibold)).foregroundStyle(.white.opacity(0.4))
    }

    private func step(_ number: Int, _ what: String, _ more: String) -> some View {
        HStack(spacing: 9) {
            Text("\(number)").font(.callout.weight(.bold))
                .frame(width: 24, height: 24).background(Brand.orange, in: .circle)
            VStack(alignment: .leading, spacing: 1) {
                Text(what).font(.callout.weight(.semibold))
                Text(more).font(.caption).foregroundStyle(.white.opacity(0.65))
            }
        }
    }
}

/// The orange outline of what a click or a release takes.
private struct FocusOutline: View {
    let radius: CGFloat

    var body: some View {
        let outline = RoundedRectangle(cornerRadius: radius, style: .circular)
        outline
            .stroke(.white.opacity(0.85), lineWidth: 1.5)
            .shadow(color: .black.opacity(0.35), radius: 2, y: 1)
            .overlay { outline.strokeBorder(Brand.orange, lineWidth: 2) }
    }
}

private extension Thing {
    var symbol: String {
        switch self {
        case .text: "text.alignleft"
        case .icon: "star"
        case .image: "photo"
        case .button: "button.horizontal"
        case .bar: "menubar.rectangle"
        case .card: "text.below.photo"
        case .group: "rectangle.3.group"
        }
    }
}

private struct DarkLabel: ViewModifier {
    func body(content: Content) -> some View {
        content
            .font(.caption.weight(.medium))
            .foregroundStyle(.white)
            .padding(.horizontal, 11)
            .padding(.vertical, 6)
            .background(.black.opacity(0.65), in: .capsule)
            .glassEffect(.regular, in: .capsule)
            .environment(\.colorScheme, .dark)
            .fixedSize()
    }
}

/// The frame of a drag: a plain white line under the hand, and the orange outline once it has
/// caught on a clean fit, with the even room it leaves lightly tinted.
private struct DragFrame: View, Animatable {
    let area: CGRect
    let fit: SelectionState.Fit?
    let glide: SelectionState.Glide
    /// Runs up to the glide's own turn while the frame is on its way.
    var turn: Double

    nonisolated var animatableData: Double {
        get { turn }
        set { turn = newValue }
    }

    var body: some View {
        let left = min(1, max(0, Double(glide.turn) - turn))
        let shown = CGRect(x: area.minX + glide.origin.x * left, y: area.minY + glide.origin.y * left,
                           width: max(0, area.width + glide.size.width * left), height: max(0, area.height + glide.size.height * left))
        let radius = fit?.cornerRadius ?? 0
        return ZStack(alignment: .topLeading) {
            Dim(cutout: shown, radius: radius).fill(.black.opacity(0.48), style: FillStyle(eoFill: true))
            if let fit {
                EvenRoom(held: fit.held.intersection(shown), in: shown).id(area)
                FocusOutline(radius: radius + 2)
                    .overlay { FocusPulse(radius: radius + 2, color: Brand.orange).id(area) }
                    .frame(width: shown.width + 4, height: shown.height + 4)
                    .offset(x: shown.minX - 2, y: shown.minY - 2)
            } else {
                Rectangle().strokeBorder(.white, lineWidth: 1.5)
                    .shadow(color: .black.opacity(0.5), radius: 2)
                    .frame(width: shown.width + 3, height: shown.height + 3)
                    .offset(x: shown.minX - 1.5, y: shown.minY - 1.5)
            }
        }
    }
}

/// The cut-out, outline and label travel together. Only a deliberate step can glide across a large gap.
struct FocusMotion: ViewModifier {
    let rect: CGRect?
    let stepped: Bool
    @State private var previous: CGRect?
    @Environment(\.accessibilityReduceMotion) private var calm

    func body(content: Content) -> some View {
        let glide = if !calm, let previous, let rect {
            stepped || SmartSelect.canGlide(from: previous, to: rect)
        } else { false }
        content
            .animation(glide ? .smooth(duration: stepped ? 0.18 : 0.14) : nil, value: rect)
            .onChange(of: rect, initial: true) { previous = rect }
    }
}

/// One outward ripple after the pointer rests. A new rect removes this view and
/// cancels the wait, so passing over a row of controls never queues up flashes.
struct FocusPulse: View {
    let radius: CGFloat
    let color: Color
    @Environment(\.accessibilityReduceMotion) private var calm
    @State private var ready = false

    var body: some View {
        if !calm {
            KeyframeAnimator(initialValue: 0.0, trigger: ready) { progress in
                if progress > 0, progress < 1 {
                    let spread = 9 * progress
                    RoundedRectangle(cornerRadius: radius + spread, style: .circular)
                        .stroke(color, lineWidth: 2 - progress)
                        .shadow(color: color, radius: 3)
                        .padding(-spread)
                        .opacity(min(progress * 6, 1 - progress) * 0.85)
                }
            } keyframes: { _ in
                CubicKeyframe(1, duration: 0.36, startVelocity: 5, endVelocity: 0)
            }
            .task {
                do { try await Task.sleep(for: .milliseconds(120)) } catch { return }
                ready = true
            }
            .transition(.identity)
        }
    }
}

/// Tints the room left round what is held for a moment, to show that it is even. It clears
/// before long, so the frame shows what will be taken.
private struct EvenRoom: View {
    let held: CGRect
    let shown: CGRect
    @State private var cleared = false
    @Environment(\.accessibilityReduceMotion) private var calm

    init(held: CGRect, in shown: CGRect) {
        self.held = held
        self.shown = shown
    }

    var body: some View {
        Path { path in
            path.addRect(shown)
            path.addRect(held)
        }
        .fill(Brand.orange.opacity(cleared || calm ? 0 : 0.16), style: FillStyle(eoFill: true))
        .onAppear { withAnimation(.easeOut(duration: 0.4).delay(0.3)) { cleared = true } }
        .transition(.identity)
    }
}

/// The dimmed screen with one clear hole. The hole animates as its rect changes.
struct Dim: Shape {
    var cutout: CGRect
    var radius: CGFloat

    var animatableData: AnimatablePair<CGRect.AnimatableData, CGFloat> {
        get { AnimatablePair(cutout.animatableData, radius) }
        set {
            cutout.animatableData = newValue.first
            radius = newValue.second
        }
    }

    nonisolated func path(in rect: CGRect) -> Path {
        var path = Path(rect)
        path.addRoundedRect(in: cutout, cornerSize: CGSize(width: radius, height: radius), style: .circular)
        return path
    }
}
