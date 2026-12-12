import AppKit
import Observation
import SnaparioCore
import SwiftUI

/// Draws the selection: the dimmed screen with a clear cut-out, the highlight that glides to
/// whatever is under the pointer, the frame of a drag, and small glass labels. It takes no
/// input; the AppKit view beneath it does.
struct SelectionOverlay: View {
    let state: SelectionState
    let still: CGImage?
    let picture: (CGWindowID) async -> Shot?
    @State private var preview: (target: SelectionState.Target, shot: Shot)?

    @Environment(\.accessibilityReduceMotion) private var calm
    @AppStorage(Setting.magnifier) private var magnifier = true
    @State private var shown = false

    private static let windowRadius: CGFloat = 12
    private static let thingRadius: CGFloat = 7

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
        let cutout = target?.rect ?? state.area
        let requested = target?.source == nil ? nil : target
        let shot = requested == preview?.target ? preview?.shot : nil
        let radius = shot?.cornerRadius ?? target.map {
            $0.cornerRadius ?? ($0.window == nil ? Self.thingRadius : Self.windowRadius)
        } ?? 0
        let focus = !state.recording && target != nil

        return ZStack(alignment: .topLeading) {
            ZStack(alignment: .topLeading) {
                Dim(cutout: shot == nil ? (cutout ?? .zero) : .zero, radius: radius)
                    .fill(.black.opacity(focus ? (target?.window == nil ? 0.48 : 0.66) : 0.3), style: FillStyle(eoFill: true))
                    .animation(calm ? nil : .easeOut(duration: 0.14), value: focus)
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

            // Keep the drag guides off the content once an element is in focus.
            if !state.windowMode, !state.overBar, state.area == nil,
               target == nil || (state.recording && target?.window != nil), let pointer = state.pointer {
                guides(at: pointer, in: bounds, labelled: target == nil)
            }
            if let area = state.area, area.width > 0, area.height > 0 {
                areaFrame(area, in: bounds)
                if let end = state.suggestion {
                    suggestedCorner(end, area: area)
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
            SnapLines(guides: state.guides)
            if magnifier, let area = state.area, !area.isEmpty, let pointer = state.pointer, !state.recording, let still {
                loupe(still, area: area, pointer: pointer, in: bounds)
            }
        }
        .task(id: requested) {
            preview = nil
            guard let requested, let source = requested.source, let window = requested.sourceRect else { return }
            // Don't fetch a window for every control crossed on the way.
            if !state.windowMode {
                do { try await Task.sleep(for: .milliseconds(110)) } catch { return }
            }
            guard let shot = await picture(source.id), !Task.isCancelled,
                  let portion = shot.portion(requested.rect, of: window) else { return }
            preview = (requested, requested.window == nil ? portion.isolated(requested.frame) : portion)
        }
    }

    // MARK: What a click takes

    private func highlight(_ target: SelectionState.Target, radius: CGFloat, in bounds: CGRect) -> some View {
        let rect = target.rect
        let frame = rect.insetBy(dx: -2, dy: -2).intersection(bounds)
        // Below it, or above where the screen ends, or else inside.
        let below = rect.maxY + 38 < bounds.maxY
        let above = rect.minY - 38 > bounds.minY
        let y = below ? rect.maxY + 24 : above ? rect.minY - 24 : rect.maxY - 22
        let margin: CGFloat = (target.window == nil ? 62 : 110) + (state.recording ? 52 : 0)

        return ZStack(alignment: .topLeading) {
            let outline = RoundedRectangle(cornerRadius: radius + 2, style: .circular)
            outline
                .stroke(.white.opacity(0.85), lineWidth: 1.5)
                .shadow(color: .black.opacity(0.35), radius: 2, y: 1)
                .overlay { outline.strokeBorder(Brand.orange, lineWidth: 2) }
                .overlay { FocusPulse(radius: radius + 2, color: Brand.orange, haptic: target.window == nil || state.windowMode).id(rect) }
                .frame(width: frame.width, height: frame.height)
                .offset(x: frame.minX, y: frame.minY)

            HStack(spacing: 7) {
                if let window = target.window {
                    if let icon = NSRunningApplication(processIdentifier: window.pid)?.icon {
                        Image(nsImage: icon).resizable().frame(width: 18, height: 18)
                    }
                    Text(window.name ?? "Window").fontWeight(.semibold)
                }
                Text("\(Int(rect.width)) × \(Int(rect.height))")
                    .monospacedDigit()
                    .contentTransition(.numericText())
                if state.recording {
                    Text("Click or ↩ to select")
                        .fontWeight(.semibold)
                }
                if target.learned { Image(systemName: "scope").foregroundStyle(Brand.orange) }
                if target.hasLevels {
                    Image(systemName: "chevron.up.chevron.down")
                        .imageScale(.small)
                        .foregroundStyle(.secondary)
                }
            }
            .font(.caption.weight(.medium))
            .foregroundStyle(.white)
            .padding(.horizontal, 11)
            .padding(.vertical, 6)
            .background(.black.opacity(0.65), in: .capsule)
            .glassEffect(.regular, in: .capsule)
            .environment(\.colorScheme, .dark)
            .fixedSize()
            .position(x: min(max(rect.midX, margin), bounds.maxX - margin), y: y)
        }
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

    private func areaFrame(_ area: CGRect, in bounds: CGRect) -> some View {
        ZStack(alignment: .topLeading) {
            Rectangle()
                .strokeBorder(.white.opacity(0.9), lineWidth: 1)
                .shadow(color: .black.opacity(0.45), radius: 1.5)
                .frame(width: area.width, height: area.height)
                .offset(x: area.minX, y: area.minY)
            let corners = Corners(length: min(14, area.width / 3, area.height / 3))
            let stroke = StrokeStyle(lineWidth: 3, lineCap: .round, lineJoin: .round)
            corners.stroke(.white, style: stroke)
                .shadow(color: .black.opacity(0.35), radius: 2)
                .overlay {
                    if !calm, state.guides.count(where: { $0.spacing?.snapped == true }) == 2 {
                        CornerSettle(corners: corners, stroke: stroke)
                    }
                }
                .frame(width: area.width, height: area.height)
                .offset(x: area.minX, y: area.minY)

            let below = area.maxY + 34 < bounds.maxY
            badge("\(Int(area.width)) × \(Int(area.height))")
                .fixedSize()
                .frame(width: area.width, alignment: .center)
                .offset(x: area.minX, y: below ? area.maxY + 10 : area.maxY - 34)
        }
    }

    /// Only the small patch around the moving corner is resampled. The saved
    /// screenshot still comes directly from the frozen screen.
    @ViewBuilder private func loupe(_ image: CGImage, area: CGRect, pointer: CGPoint, in bounds: CGRect) -> some View {
        let pixels = CGSize(width: image.width, height: image.height)
        let radius: CGFloat = 12, zoom: CGFloat = 4
        let diameter = 2 * radius * zoom
        if let sample = SmartSelect.loupe(area, pointer: pointer, screen: bounds.size, pixels: pixels, radius: radius),
           let crop = image.cropping(to: sample.crop) {
            let right = pointer.x < bounds.midX
            let down = pointer.y < diameter + 36
            ZStack(alignment: .topLeading) {
                Color.black.opacity(0.75)
                Image(decorative: crop, scale: 1)
                    .resizable().interpolation(.none)
                    .frame(width: sample.crop.width * zoom * bounds.width / pixels.width,
                           height: sample.crop.height * zoom * bounds.height / pixels.height)
                    .offset(x: sample.offset.x * zoom, y: sample.offset.y * zoom)
            }
            .frame(width: diameter, height: diameter)
            .overlay {
                ZStack {
                    Rectangle().frame(width: 1)
                    Rectangle().frame(height: 1)
                }
                .foregroundStyle(Brand.orange)
                .shadow(color: .black, radius: 1)
            }
            .clipShape(Circle())
            .overlay(Circle().strokeBorder(.white, lineWidth: 2))
            .shadow(color: .black.opacity(0.35), radius: 5, y: 2)
            .position(x: pointer.x + (right ? 66 : -66), y: pointer.y + (down ? 74 : -74))
        }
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
                badge(state.recording ? "Drag an area" : "\(Int(pointer.x)), \(Int(pointer.y))")
                    .fixedSize()
                    .offset(x: right ? pointer.x + 14 : pointer.x - 96, y: down ? pointer.y + 14 : pointer.y - 38)
            }
        }
    }

    private func badge(_ text: String) -> some View {
        Text(text)
            .font(.caption.weight(.medium).monospacedDigit())
            .padding(.horizontal, 9)
            .padding(.vertical, 4)
            .glassEffect(.regular, in: .capsule)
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
    var haptic = true
    private static var lastTick: ContinuousClock.Instant?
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
                let now = ContinuousClock.now
                if haptic, UserDefaults.standard.on(Setting.haptics), Self.lastTick.map({ now - $0 > .milliseconds(300) }) ?? true {
                    Self.lastTick = now
                    NSHapticFeedbackManager.defaultPerformer.perform(.alignment, performanceTime: .now)
                }
            }
            .transition(.identity)
        }
    }
}

/// A dashed line previews a match. Both gaps stay marked once the edge catches.
struct SnapLines: View {
    let guides: [SmartSelect.Guide]

    var body: some View {
        if !guides.isEmpty {
            Canvas { context, _ in
                for guide in guides {
                    func point(_ along: CGFloat, _ across: CGFloat) -> CGPoint {
                        guide.vertical ? CGPoint(x: along, y: across) : CGPoint(x: across, y: along)
                    }
                    let preview = guide.spacing?.snapped == false
                    var line = Path()
                    line.move(to: point(guide.at, guide.from - 18))
                    line.addLine(to: point(guide.at, guide.to + 18))
                    context.stroke(line, with: .color(Brand.orange),
                                   style: StrokeStyle(lineWidth: 1.5, dash: preview ? [5, 4] : []))

                    guard let spacing = guide.spacing else { continue }
                    let mid = (guide.from + guide.to) / 2
                    for end in [spacing.opposite, guide.at] {
                        let inner = end + (end == min(spacing.opposite, guide.at) ? spacing.gap : -spacing.gap)
                        var ruler = Path()
                        ruler.move(to: point(end, mid))
                        ruler.addLine(to: point(inner, mid))
                        for tick in [end, inner] {
                            ruler.move(to: point(tick, mid - 4))
                            ruler.addLine(to: point(tick, mid + 4))
                        }
                        context.stroke(ruler, with: .color(.white.opacity(0.9)), lineWidth: 3)
                        context.stroke(ruler, with: .color(Brand.orange), lineWidth: 1.5)
                    }
                }
            }
        }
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

/// The orange tips close in once. The actual capture frame stays still.
private struct CornerSettle: View {
    let corners: Corners
    let stroke: StrokeStyle
    @State private var settled = false

    var body: some View {
        corners.stroke(Brand.orange, style: stroke)
            .padding(settled ? 0 : -5)
            .opacity(settled ? 0 : 1)
            .onAppear { withAnimation(.easeOut(duration: 0.26)) { settled = true } }
            .transition(.identity)
    }
}

/// Short strokes at the four corners of a rect, the handles of a selection.
private struct Corners: Shape {
    var length: CGFloat

    nonisolated func path(in rect: CGRect) -> Path {
        var path = Path()
        let corners: [(CGPoint, CGFloat, CGFloat)] = [
            (CGPoint(x: rect.minX, y: rect.minY), 1, 1), (CGPoint(x: rect.maxX, y: rect.minY), -1, 1),
            (CGPoint(x: rect.maxX, y: rect.maxY), -1, -1), (CGPoint(x: rect.minX, y: rect.maxY), 1, -1),
        ]
        for (corner, dx, dy) in corners {
            path.move(to: CGPoint(x: corner.x + dx * length, y: corner.y))
            path.addLine(to: corner)
            path.addLine(to: CGPoint(x: corner.x, y: corner.y + dy * length))
        }
        return path
    }
}
