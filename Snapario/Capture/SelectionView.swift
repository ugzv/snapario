import AppKit
import SnaparioCore
import SwiftUI

/// Takes the pointer and keyboard for the selection and records it in `state`; the SwiftUI
/// overlay draws from that.
final class SelectionView: NSView {
    let state = SelectionState()
    var events: SelectionEvents?
    /// Other apps' windows, menus and popovers, front to back.
    var windows: [WindowProbe.AppWindow] = []
    /// The ones that have not vanished.
    private var open: [WindowProbe.AppWindow] {
        guard let closed = vanish?.closed, !closed.isEmpty else { return windows }
        return windows.filter { !closed.contains($0.id) }
    }
    /// What was seen on this screen's frozen picture, in the overlay's points. It arrives a
    /// moment after the overlay opens.
    var boxes: [ScreenBox] = [] {
        didSet { see() }
    }
    /// The ones that have not vanished.
    private var targets = SmartSelect.Targets([])

    private func see() {
        targets = SmartSelect.Targets(vanish.map { vanish in boxes.filter { !vanish.isGone($0.rect) } } ?? boxes)
        if state.area != nil { updateDrag() } else { updateHover() }
    }
    /// The boxes have the true edges of what they are round.
    var knowsEdges = false
    var bar: NSView?
    /// How far above the bottom of the screen the bar goes, clear of the Dock.
    var barBottom: CGFloat = 16
    var still: NSView?
    var frozenImage: CGImage? {
        didSet { card = nil }
    }
    /// This screen's frame in AppKit's global space.
    var screenFrame: NSRect = .zero

    private struct Drag {
        let press: CGPoint
        /// The first corner, which Space moves.
        var anchor: CGPoint
        /// Where the pointer last was.
        var corner: CGPoint
        var snapping: Bool
    }
    private var drag: Drag?
    private var pace = SmartSelect.Pace(at: .zero, time: 0)
    /// Where the hand has stopped during a drag, so the frame shows what a release would take.
    private var restedAt: CGPoint?
    private var waiting: Task<Void, Never>?
    private var feel = Feel()
    /// Waits for the hand to stop on the thing it points at.
    private var resting: (on: CGRect, wait: Task<Void, Never>)? {
        didSet { if oldValue?.wait != resting?.wait { oldValue?.wait.cancel() } }
    }
    /// What is pointed at was clearly seen, so a click on it is confirmed.
    private var sure = false
    /// The button is up and the frame is on its way to what is taken. Only Escape counts now.
    private var settling: Bool { finished || state.area != nil && drag == nil }
    private var finished = false
    /// The frame shows what a release would take, not just where the hand is.
    private var shownSettled = false
    /// The card last looked for, as looking again at every move is slow.
    private var card: (near: CGRect, size: CGSize, found: (rect: CGRect, radius: CGFloat)?)?
    /// While Space moves a drag, where the pointer last was.
    private var movingFrom: CGPoint?
    /// The window a click would take part of, or all of.
    private var hovered: WindowProbe.AppWindow?
    private var looked = Set<CGWindowID>()
    private var cursor = SmartSelect.Cursor()
    private var requestedScopes = Set<pid_t>()
    private var scopes: [pid_t: String] = [:]
    var acceptedCorrection: PickHistory.Choice?
    private var scrolled: CGFloat = 0
    /// The pick being marked, once made, and what is marked on it.
    private var picked: AreaCapture.Pick?
    private(set) var marking: SelectionMarking?
    /// Once something has vanished.
    private(set) var vanish: SelectionVanish?
    /// Finds things in photos.
    private let aim = HideAim()

    /// A drag smaller than this is a slip of the hand: a click, and a mark on one spot.
    static let minSide: CGFloat = 4

    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: marking?.cursor ?? .crosshair)
    }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        trackingAreas.forEach(removeTrackingArea)
        // Always active: only one screen's panel is key, but each must follow the pointer.
        addTrackingArea(NSTrackingArea(
            rect: .zero, options: [.mouseMoved, .mouseEnteredAndExited, .activeAlways, .inVisibleRect], owner: self))
    }

    /// The overlay draws from the top left; AppKit counts from the bottom left.
    private func flipped(_ point: NSPoint) -> CGPoint {
        CGPoint(x: point.x, y: bounds.height - point.y)
    }

    private func flipped(_ rect: NSRect) -> CGRect {
        CGRect(x: rect.minX, y: bounds.height - rect.maxY, width: rect.width, height: rect.height)
    }

    /// An event's place in the overlay's points.
    private func place(of event: NSEvent) -> CGPoint {
        flipped(convert(event.locationInWindow, from: nil))
    }

    /// Puts a bar in the middle, along the bottom or the top, in place of the one there.
    func add<Bar: View>(bar host: SelectionBarHost<Bar>, atTop: Bool) {
        bar?.removeFromSuperview()
        host.frame = place(ofBar: host.fittingSize, atTop: atTop)
        addSubview(host)
        bar = host
    }

    private func place(ofBar size: CGSize, atTop: Bool) -> NSRect {
        NSRect(x: (bounds.width - size.width) / 2, y: atTop ? bounds.height - size.height - 40 : barBottom,
               width: size.width, height: size.height)
    }

    /// Moves the bar to the other end of the screen when it lies on `mark`, if it is clear there.
    private func keepBar(off mark: CGRect) {
        guard let bar, bar.frame.intersects(flipped(mark)) else { return }
        let other = place(ofBar: bar.frame.size, atTop: bar.frame.midY < bounds.midY)
        guard !other.intersects(flipped(mark)) else { return }
        NSAnimationContext.runAnimationGroup { context in
            context.duration = NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? 0 : 0.2
            bar.animator().frame = other
        }
    }

    /// A video has to see the screen live, so the frozen one is put aside for it.
    func setRecording(_ recording: Bool) {
        state.recording = recording
        if recording { seesLive() }
        still?.isHidden = recording
        updateHover()
        placeBar()
    }

    // MARK: Pointing

    /// What vanished is still there on the live screen.
    func seesLive() {
        state.vanishNext = false
        vanish?.clear()
    }

    func setWindowMode(_ on: Bool) {
        guard state.marking == nil else { return }
        state.windowMode = on
        endDrag()
        updateHover()
        placeBar()
    }

    /// The bar is on the screen the pointer is on, and out of the way of a drag.
    func placeBar() {
        guard state.marking == nil else { return }
        // Tracking can exit while the shelf disappears under the live picker.
        let here = state.pointer != nil || (state.recording && NSMouseInRect(NSEvent.mouseLocation, screenFrame, false))
        let hidden = !here || state.area != nil
        if bar?.isHidden != hidden { bar?.isHidden = hidden }
        state.bar = bar.flatMap { $0.isHidden ? nil : flipped($0.frame) }
    }

    /// The pointer is at `point`, in the overlay's points, or on another screen.
    func pointerMoved(to point: CGPoint?) {
        guard state.marking == nil, !settling else { return }
        state.pointer = point
        state.overBar = point.map { bar?.frame.contains(CGPoint(x: $0.x, y: bounds.height - $0.y)) == true } ?? false
        updateHover()
        placeBar()
    }

    /// A window's bounds, in global top-left-origin points, in this screen's own.
    func local(_ bounds: CGRect) -> CGRect {
        bounds.offsetBy(dx: -screenFrame.minX, dy: -(NSScreen.primaryHeight - screenFrame.maxY))
    }

    /// The other way round.
    private func global(_ rect: CGRect) -> CGRect {
        rect.offsetBy(dx: screenFrame.minX, dy: NSScreen.primaryHeight - screenFrame.maxY)
    }

    /// Works out what a click would take where the pointer is.
    private func updateHover(step: Int = 0) {
        let before = state.target?.thing
        defer {
            if let before, before != state.target?.thing { feel.leaves(before, at: ProcessInfo.processInfo.systemUptime) }
            if state.target == nil { resting = nil }
        }
        guard state.marking == nil, drag == nil, !state.overBar, let point = state.pointer else {
            state.target = nil
            return
        }
        hovered = open.first { $0.shows(at: global(CGRect(origin: point, size: .zero)).origin) }
        if let hovered, !hovered.isKnown, looked.insert(hovered.id).inserted {
            Task { [weak self] in
                await self?.events?.look(hovered)
                if let self, !settling { updateHover() }
            }
        }
        let window = hovered.map { local($0.bounds).intersection(bounds) }
        let levels = state.windowMode
            ? window.map { [ScreenBox($0, .surface)] } ?? []
            : SmartSelect.levels(at: point, in: targets.boxes, window: window)
        var preference: Int?
        var learned = false
        let scrolls = state.scrollChosen && !state.recording && window != nil
        if scrolls, state.scrollsWhole {
            // The wheel still goes to a part of it.
            preference = levels.count - 1
        } else if !state.recording, !state.windowMode, let hovered, hovered.isOrdinary,
           open.first(where: { $0.pid == hovered.pid && $0.isOrdinary && !$0.isSeeThrough })?.id == hovered.id {
            let pid = hovered.pid
            if requestedScopes.insert(pid).inserted {
                Task { [weak self] in
                    guard let self, let key = await SelectionLearning.scope(for: pid) else { return }
                    scopes[pid] = key
                    if !cursor.adjusted { updateHover() }
                }
            }
            preference = SelectionLearning.preferred(levels, source: scopes[pid])
            learned = true
        }
        guard var index = cursor.index(in: levels, step: step, preferred: preference) else {
            state.target = nil
            return
        }
        var column: CGRect?
        if scrolls {
            var found = SmartSelect.column(from: index, of: levels, in: targets.boxes)
            // Levels too small to follow all show the same one, so a step goes past them.
            while step != 0, let before, found.rect.isClose(to: before, within: 1), let next = cursor.index(in: levels, step: step, preferred: preference), next != index {
                index = next
                found = SmartSelect.column(from: index, of: levels, in: targets.boxes)
            }
            index = found.level
            if index < levels.count - 1 { column = found.rect }
        }
        let whole = window != nil && index == levels.count - 1
        let shown = (column ?? SmartSelect.cut(index, of: levels)).intersection(bounds), kind = levels[index].kind
        let candidate = levels[index].isExact ? shown : shown.integral
        let card = !whole && column == nil && !levels[index].isExact && (kind == .picture || kind == .surface) ? cardBounds(near: candidate, within: window) : nil
        let rect = card?.rect ?? candidate
        var source: FrozenPicks.Source?
        if let hovered, !state.recording {
            if whole {
                source = .window(hovered.id)
            } else if !hovered.isOrdinary || open.prefix(while: { $0.id != hovered.id }).contains(where: {
                $0.share(of: global(rect)) > 0
            }) {
                // Keep the frozen screen for unobstructed content, including transient hover states.
                source = .element(hovered.id)
            }
        }
        state.target = SelectionState.Target(
            rect: rect,
            cornerRadius: column == nil ? card?.radius ?? levels[index].cornerRadius : 0,
            window: whole ? hovered.map { .init(id: $0.id, name: $0.ownerName, pid: $0.pid) } : nil,
            source: source, sourceRect: source == nil ? nil : hovered.map { local($0.bounds) },
            frame: column == nil ? .selection(levels[index]) : nil,
            correction: cursor.adjusted && window != nil ? PickHistory.Choice(levels, selected: index) : nil,
            learned: learned && preference == index, stepped: step != 0, isColumn: column != nil)
        // What is lit is what a click takes, so with ⌥ that is the window round it.
        if state.pointsNext, !whole, let hovered, let window {
            state.target = SelectionState.Target(
                rect: window, window: .init(id: hovered.id, name: hovered.ownerName, pid: hovered.pid), source: .window(hovered.id),
                sourceRect: local(hovered.bounds), stepped: step != 0, points: .init(rect: rect, cornerRadius: state.target?.cornerRadius))
        }
        (state.thing, state.hasLevels) = (Thing(levels[index]), levels.count > 1)
        sure = whole || SmartSelect.isSure(levels[index])
        state.vanishing.aim = state.vanishNext ? pictured(at: point) : nil
        // At the last level a step changes nothing, and is not felt.
        if step != 0, rect != before { tap(on: rect, for: .stepped) }
        if state.windowMode || !whole && sure {
            if resting?.on != rect { resting = (rect, rest(on: rect)) }
        } else {
            resting = nil
        }
    }

    /// Taps once the hand is all but still on `rect`. A hand on its way over it is not.
    private func rest(on rect: CGRect) -> Task<Void, Never> {
        Task { [weak self] in
            var from = self?.state.pointer
            while true {
                do { try await Task.sleep(for: .milliseconds(140)) } catch { return }
                guard let self, !settling, state.target?.thing == rect, let now = state.pointer else { return }
                if let from, hypot(now.x - from.x, now.y - from.y) <= 6 { return tap(on: rect, for: .found) }
                from = now
            }
        }
    }

    /// Says through the trackpad that the selection has come to something.
    private func tap(on rect: CGRect, for moment: Feel.Moment) {
        Trackpad.tap(on: rect, for: moment, by: &feel)
    }

    private func cardBounds(near rect: CGRect, within window: CGRect?) -> (rect: CGRect, radius: CGFloat)? {
        guard !state.recording, let frozenImage else { return nil }
        // The pixels stay still. Remember misses too, and check the current window separately.
        if card?.near != rect || card?.size != bounds.size {
            card = (rect, bounds.size, SmartSelect.card(near: rect, in: frozenImage, screen: bounds.size))
        }
        guard let found = card?.found, (window ?? bounds).contains(found.rect) else { return nil }
        return found
    }

    /// One level larger, or smaller.
    private func step(_ by: Int) {
        if let marking {
            marking.step(by)
        } else if !state.windowMode {
            updateHover(step: by)
        }
    }

    override func mouseMoved(with event: NSEvent) {
        if state.marking != nil {
            marking?.moved(to: place(of: event), snapping: snaps(event))
        } else {
            pointerMoved(to: place(of: event))
        }
    }

    override func mouseEntered(with event: NSEvent) {
        mouseMoved(with: event)
    }

    override func mouseExited(with event: NSEvent) {
        pointerMoved(to: nil)
    }

    override func scrollWheel(with event: NSEvent) {
        // Fingers up, or the wheel rolled away, is larger, whichever way scrolling is set.
        let delta = event.isDirectionInvertedFromDevice ? -event.scrollingDeltaY : event.scrollingDeltaY
        guard event.momentumPhase == [] else { return }
        // A trackpad sends many small steps, a wheel one for each notch.
        guard event.hasPreciseScrollingDeltas else {
            if delta != 0 { step(delta > 0 ? 1 : -1) }
            return
        }
        scrolled += delta
        if abs(scrolled) >= 24 {
            step(scrolled > 0 ? 1 : -1)
            scrolled = 0
        }
    }

    // MARK: Picking

    /// Hands the pick over, or holds it to be marked first, starting with `thing` if given.
    func take(_ pick: AreaCapture.Pick, pointingAt thing: SelectionState.Mark? = nil) {
        guard state.marksNext else {
            events?.done(pick, [])
            return
        }
        switch pick {
        case .area(let rect, _, _):
            mark(pick, in: flipped(rect), clearOf: thing?.rect)
        case .window(let id, let bounds):
            mark(pick, in: local(bounds), clearOf: thing?.rect)
            Task {
                guard let picture = await events?.picture(id)?.image, let rect = state.marking?.rect else { return }
                state.marking?.picture = picture
                marking?.look = PictureView(picture)
                marking?.image = picture
                // What was hidden meanwhile is covered in this picture too.
                marking?.cover()
                // Its own things, without whatever was in front of it.
                let size = rect.size
                let found = await Task.detached(priority: .userInitiated) { ScreenBoxes.find(in: picture, size: size) }.value
                let read = await ScreenBoxes.read(found, in: picture, size: size)
                let sharp = await Task.detached(priority: .userInitiated) { ThingShape.sharpen(read, in: picture, size: size) }.value
                marking?.targets = SmartSelect.Targets(sharp.map { $0.offsetBy(dx: rect.minX, dy: rect.minY) })
            }
        }
        if let thing { marking?.add(thing) }
    }

    private func mark(_ pick: AreaCapture.Pick, in rect: CGRect, clearOf thing: CGRect? = nil) {
        picked = pick
        state.target = nil
        state.drag(to: nil)
        let defaults = UserDefaults.standard
        state.marking = SelectionState.Marking(
            rect: rect, scale: window?.backingScaleFactor ?? 2, style: defaults.string(forKey: Setting.markStyle).flatMap(Marker.Style.init) ?? .arrow,
            numbers: Setting.numbersMarks, color: defaults.object(forKey: Setting.markColor) as? Int)
        marking = SelectionMarking(
            state: state, view: self, boxes: targets.boxes.filter { rect.insetBy(dx: -3, dy: -3).contains($0.rect) },
            onCopy: { [weak self] in self?.copyMarked() }, onOpen: { [weak self] in self?.keepBar(off: $0) })
        marking?.onFound = { [weak self] in self?.tap(on: $0, for: .found) }
        if let frozenImage {
            let across = CGFloat(frozenImage.width) / bounds.width
            if let part = frozenImage.cropping(to: rect.applying(.init(scaleX: across, y: across))) {
                marking?.look = PictureView(part)
                marking?.image = part
                sharpen(in: part)
            }
        }
        if let vanish {
            // Shown as it was until the marking has made its own.
            let (id, whole): (CGWindowID?, Bool) = switch pick { case .window(let id, _): (id, true); case .area(_, _, let id): (id, false) }
            marking?.keep(hidden: vanish.hidden(in: rect, window: id, whole: whole), shown: state.vanishing.covered.flatMap { covered in
                covered.picture.cropping(to: rect.shares(of: bounds.size).scaled(to: CGSize(width: covered.picture.width, height: covered.picture.height)).integral)
            })
        }
        events?.marking(self)
        let bar = SelectionBarHost(rootView: MarkingBar(
            state: state, onTool: { [weak self] in self?.marking?.choose($0) }, onHighlight: { [weak self] in self?.marking?.toggleHighlight() },
            onColor: { [weak self] in self?.marking?.choose(color: $0) }, onNumbers: { [weak self] in self?.marking?.toggleNumbers() },
            onErase: { [weak self] in self?.marking?.toggleErase() }, onUndo: { [weak self] in self?.marking?.undo() }, onDone: { [weak self] in self?.copyMarked() },
            onCancel: { [weak self] in self?.events?.done(nil, []) }))
        // Along the far side from what is pointed at, or else along the bottom unless the
        // pick reaches down there.
        add(bar: bar, atTop: thing.map { $0.midY > bounds.height / 2 } ?? (rect.maxY > bounds.height - barBottom - bar.fittingSize.height))
        window?.makeFirstResponder(self)
    }

    /// Gives the things that can be marked their true edges, a moment later.
    private func sharpen(in part: CGImage) {
        guard let marking, let rect = state.marking?.rect else { return }
        let boxes = marking.targets.boxes.map { $0.offsetBy(dx: -rect.minX, dy: -rect.minY) }
        Task {
            let sharp = await Task.detached(priority: .userInitiated) { ThingShape.sharpen(boxes, in: part, size: rect.size) }.value
            // The picture of a picked window has things of its own.
            guard marking.image === part else { return }
            marking.targets = SmartSelect.Targets(sharp.map { $0.offsetBy(dx: rect.minX, dy: rect.minY) })
        }
    }

    private func copyMarked() {
        guard let picked, let marking = state.marking else { return }
        self.marking?.finish()
        events?.done(picked, marking.marks.map { $0.marker(on: marking.rect) })
    }

    /// A click without a drag takes what is highlighted. With ⌥ it points at it: the window
    /// around it is taken, with the thing marked and its note ready to type.
    private func click() {
        guard let target = state.target else {
            if !state.batch.collecting && !state.recording { events?.done(nil, []) }
            return
        }
        if state.vanishNext { return vanishLit() }
        if sure { tap(on: target.thing, for: .taken) }
        if state.batch.collecting {
            state.batch.picks.toggle(screen: state.display, rect: target.rect, radius: target.cornerRadius,
                                     frame: target.frame, source: target.source, correction: target.correction)
            if let id = target.source?.id, state.batch.picks.items.contains(where: { $0.source?.id == id }) {
                Task { [events] in _ = await events?.picture(id) }
            }
            return
        }
        if !state.marksNext { acceptedCorrection = target.correction }
        if let id = target.window?.id, let hovered, hovered.id == id, hovered.isOrdinary || !state.recording {
            take(.window(id, hovered.bounds), pointingAt: target.points.map { .init(rect: $0.rect, cornerRadius: $0.cornerRadius) })
        } else {
            take(.area(flipped(edges(of: target)), target.frame, target.source?.id))
        }
    }

    /// Follows what is lit at once. With nothing lit it is chosen next, as after the button, which
    /// is itself in the way of what was pointed at.
    private func scrollLit() {
        let lit = state.target != nil
        if !lit || !state.scrollChosen { events?.toggleScrolling() }
        if lit, state.scrollChosen, state.target != nil { click() }
    }

    /// The true edges of what is clicked, also when the click came before they were all known.
    private func edges(of target: SelectionState.Target) -> CGRect {
        guard !knowsEdges, target.window == nil, !target.isColumn, let frozenImage else { return target.rect }
        let pixels = CGSize(width: frozenImage.width, height: frozenImage.height)
        guard let shape = ThingShape.whole(near: target.rect.shares(of: bounds.size).scaled(to: pixels), within: 3 * pixels.width / max(bounds.width, 1), in: frozenImage) else { return target.rect }
        return shape.rect.shares(of: pixels).scaled(to: bounds.size)
    }

    // MARK: Vanishing

    /// The thing in a photo at `point`, when a photo is what is pointed at and not made larger or smaller.
    private func pictured(at point: CGPoint, now: Bool = false) -> HideAim.Thing? {
        guard let target = state.target, let frozenImage, !cursor.adjusted, !state.windowMode, target.window != nil || state.thing == .image else { return nil }
        if aim.image !== frozenImage {
            aim.image = frozenImage
            aim.onFound = { [weak self] in self?.updateHover() }
        }
        // Asked for a whole window it can be anything in it, and else only a thing with an outline.
        return aim.thing(at: point, in: targets.boxes, size: bounds.size, now: now).flatMap { now && target.window != nil || $0.mask != nil ? $0 : nil }
    }

    /// Makes what is lit vanish. A window goes when another can be seen behind it, or else what is
    /// at the pointer in it.
    func vanishLit() {
        guard canVanish, let target = state.target, let point = state.pointer else { return NSSound.beep() }
        state.vanishNext = false
        let found = pictured(at: point, now: true)
        if let found, found.mask != nil { return vanish(.init(spot: found, window: hovered?.id), from: point) }
        let isWindow = target.window != nil && target.points == nil
        func thing(_ rect: CGRect, _ radius: CGFloat?) -> HideAim.Thing {
            HideAim.Thing(spot: HideSpot.Spot(rect.shares(of: bounds.size), corner: radius.map { $0 / bounds.width }))
        }
        if isWindow, let hovered {
            let next = open.drop { $0.id != hovered.id }.dropFirst().first { local($0.bounds).contains(target.rect) && !$0.isSeeThrough }
            if next != nil || !hovered.isOrdinary {
                return vanish(.init(spot: thing(target.rect, target.cornerRadius), closes: hovered.id, behind: next.map { ($0.id, local($0.bounds)) }), from: point)
            }
            guard let found else { return NSSound.beep() }
            return vanish(.init(spot: found, window: hovered.id), from: point)
        }
        let part = target.points.map { SelectionState.Target(rect: $0.rect, cornerRadius: $0.cornerRadius) } ?? target
        vanish(.init(spot: thing(edges(of: part), part.cornerRadius), window: hovered?.id,
                     behind: hovered.flatMap { $0.isOrdinary ? ($0.id, local($0.bounds)) : nil }), from: point)
    }

    /// Only from a screen that stands still, and one picture at a time.
    private var canVanish: Bool {
        frozenImage != nil && drag == nil && state.marking == nil && !state.recording && !state.scrollChosen && !state.batch.collecting
    }

    private func vanish(_ thing: SelectionVanish.Thing, from hand: CGPoint) {
        guard let frozenImage else { return }
        HideAim.warmUp()
        if vanish == nil {
            vanish = SelectionVanish(state: state, size: bounds.size, frozen: frozenImage, picture: { [weak self] in await self?.events?.picture($0) }) { [weak self] in
                guard let self, let vanish, state.marking == nil, !finished else { return }
                if self.frozenImage !== vanish.image { self.frozenImage = vanish.image }
                see()
            }
        }
        cursor = SmartSelect.Cursor()
        vanish?.add(thing, from: hand)
    }

    /// A window's own picture, without what vanished from it.
    func seen(_ id: CGWindowID) async -> Shot? {
        guard var shot = await events?.picture(id) else { return nil }
        guard let window = windows.first(where: { $0.id == id }), let hidden = vanish?.hidden(in: local(window.bounds), window: id, whole: true), !hidden.isEmpty else { return shot }
        let whole = shot.image
        if let without = await Task.detached(priority: .userInitiated, operation: { Redactor.hiding(hidden, in: whole) }).value { shot.image = without }
        return shot
    }

    #if DEBUG
    func markWindow(_ window: WindowProbe.AppWindow) {
        state.markChosen = true
        take(.window(window.id, window.bounds))
    }
    #endif

    // MARK: Input

    /// ⌘ held lets an edge go anywhere.
    private func snaps(_ event: NSEvent) -> Bool {
        UserDefaults.standard.on(Setting.snapEdges) && !event.modifierFlags.contains(.command)
    }

    /// It is over. What is on screen stays until the picture has lifted off it, and takes no
    /// more input.
    func finish(_ area: CGRect) -> Release {
        finished = true
        window?.ignoresMouseEvents = true
        bar?.isHidden = true
        let rect = local(area), hand = state.pointer ?? CGPoint(x: rect.maxX, y: rect.maxY)
        return Release(hand: CGPoint(x: hand.x - rect.minX, y: hand.y - rect.minY),
                       things: SmartSelect.things(in: rect, of: targets.boxes),
                       corner: state.fit?.cornerRadius ?? state.target?.outlineRadius ?? 0,
                       lines: SmartSelect.lines(in: rect, of: targets.boxes),
                       photo: SmartSelect.photoShare(in: rect, of: targets.boxes))
    }

    private func endDrag() {
        waiting?.cancel()
        drag = nil
        movingFrom = nil
        restedAt = nil
        shownSettled = false
        feel.startAgain()
        state.drag(to: nil)
    }

    override func mouseDown(with event: NSEvent) {
        state.optionHeld = event.modifierFlags.contains(.option)
        if state.marking != nil {
            // A second box round the same thing is felt like the first.
            feel.startAgain()
            marking?.pressed(at: place(of: event), time: event.timestamp, snapping: snaps(event))
            return
        }
        guard !settling else { return }
        if event.modifierFlags.contains(.shift), !state.recording, !state.batch.collecting {
            events?.collect(true)
            guard state.batch.collecting else { return }
        }
        if state.batch.collecting && still == nil { NSSound.beep(); return }
        // A script's click has had no move before it.
        pointerMoved(to: place(of: event))
        if state.windowMode {
            if state.target != nil { click() }
            return
        }
        let point = place(of: event)
        drag = Drag(press: point, anchor: point, corner: point, snapping: snaps(event))
        pace = SmartSelect.Pace(at: point, time: event.timestamp)
        resting = nil
    }

    override func mouseDragged(with event: NSEvent) {
        if state.marking != nil {
            marking?.dragged(to: place(of: event), time: event.timestamp, snapping: snaps(event))
            return
        }
        guard var drag else { return }
        let point = place(of: event)
        if state.area == nil {
            if hypot(point.x - drag.press.x, point.y - drag.press.y) < Self.minSide { return }
            feel.startAgain()
        }
        if let last = movingFrom {
            drag.anchor = CGPoint(x: drag.anchor.x + point.x - last.x, y: drag.anchor.y + point.y - last.y)
            movingFrom = point
        }
        pace.move(to: point, time: event.timestamp)
        drag.corner = point
        drag.snapping = snaps(event)
        self.drag = drag
        state.target = nil
        state.pointer = point
        if let restedAt, hypot(point.x - restedAt.x, point.y - restedAt.y) > 3 { self.restedAt = nil }
        updateDrag()
        placeBar()
        waiting?.cancel()
        waiting = Task { [weak self] in
            try? await Task.sleep(for: .milliseconds(140))
            guard !Task.isCancelled, let self, self.drag != nil, movingFrom == nil else { return }
            restedAt = point
            updateDrag()
        }
    }

    /// Keeps the frame under the hand, or on the clean fit it has caught on or come to rest near.
    private func updateDrag() {
        guard let drag else { return }
        let raw = CGRect(from: drag.anchor, to: drag.corner).intersection(bounds).integral
        let wasSettled = shownSettled
        shownSettled = false
        let before = state.fit?.held
        defer {
            if let before, before != state.fit?.held { feel.leaves(before, at: ProcessInfo.processInfo.systemUptime) }
        }
        guard movingFrom == nil, drag.snapping else {
            state.suggestion = nil
            return state.drag(to: raw, gliding: wasSettled)
        }
        let crop = crop(drag)
        let catches = (state.fit != nil || pace.isSlow)
            && SmartSelect.catches(crop, at: drag.corner, caught: state.fit != nil)
        state.suggestion = crop.suggestion
        if restedAt != nil || catches {
            let (rect, fit) = settled(crop, drag)
            shownSettled = true
            state.drag(to: rect, fit: fit, gliding: true)
            if let fit { tap(on: fit.held, for: .found) }
        } else {
            state.drag(to: raw, gliding: wasSettled)
        }
    }

    /// The part of a page that is followed when `area` is drawn, or `area` as it is for any other
    /// picture. ⌘ keeps it as it was drawn, as far as it can be followed.
    private func followed(_ area: CGRect, _ drag: Drag) -> CGRect {
        guard state.scrollChosen, !state.recording, area.width >= Self.minSide, area.height >= Self.minSide else { return area }
        let window = window(of: drag)?.intersection(bounds)
        return SmartSelect.followed(area, in: window ?? bounds, toEnd: drag.snapping && window != nil)
    }

    private func window(of drag: Drag) -> CGRect? {
        open.first { $0.shows(at: global(CGRect(origin: drag.press, size: .zero)).origin) }.map { local($0.bounds) }
    }

    private func crop(_ drag: Drag) -> SmartSelect.Crop {
        SmartSelect.crop(from: drag.anchor, to: drag.corner, in: targets, window: window(of: drag), bounds: bounds)
    }

    /// What a release would take, with the outline of the card that is, if it is one.
    private func settled(_ crop: SmartSelect.Crop, _ drag: Drag) -> (rect: CGRect, fit: SelectionState.Fit?) {
        let (rect, fit) = fitted(crop, drag), page = followed(rect, drag)
        return page == rect ? (rect, fit) : (page, .init(held: page))
    }

    private func fitted(_ crop: SmartSelect.Crop, _ drag: Drag) -> (rect: CGRect, fit: SelectionState.Fit?) {
        if let found = cardBounds(near: crop.rect, within: window(of: drag)) {
            return (found.rect, .init(held: found.rect, cornerRadius: found.radius))
        }
        let rect = crop.rect.intersection(bounds), exact = targets.boxes.contains { $0.isExact && $0.rect == crop.rect }
        return (exact ? rect : rect.integral, crop.held.map { .init(held: $0) })
    }

    override func mouseUp(with event: NSEvent) {
        if state.marking != nil {
            marking?.released(at: place(of: event), snapping: snaps(event))
            return
        }
        guard !state.windowMode, drag != nil else { return }
        state.optionHeld = event.modifierFlags.contains(.option)
        waiting?.cancel()
        guard let shown = state.area, let drag else {
            drag = nil
            updateHover()
            click()
            return
        }
        // A quick drag is let go before its frame has settled.
        if movingFrom == nil, drag.snapping {
            let (rect, fit) = settled(crop(drag), drag)
            state.drag(to: rect, fit: fit, gliding: true)
            if let fit, rect.width >= Self.minSide, rect.height >= Self.minSide { tap(on: fit.held, for: .taken) }
        } else if let area = state.area, case let page = followed(area, drag), page != area {
            state.drag(to: page, fit: .init(held: page), gliding: true)
        }
        let area = state.area ?? shown
        self.drag = nil
        movingFrom = nil
        restedAt = nil
        state.suggestion = nil
        if state.batch.collecting {
            if area.width >= Self.minSide, area.height >= Self.minSide {
                state.batch.picks.toggle(screen: state.display, rect: area)
            }
            endDrag()
            pointerMoved(to: place(of: event))
            return
        }
        if state.vanishNext {
            let point = place(of: event), window = open.first { local($0.bounds).contains(area) && !$0.isSeeThrough }
            endDrag()
            state.vanishNext = false
            if canVanish, let frozenImage, area.width >= Self.minSide, area.height >= Self.minSide {
                let whole = drag.snapping ? HideSpot.area(drawn: area.shares(of: bounds.size), in: frozenImage) : area.shares(of: bounds.size)
                vanish(.init(spot: HideAim.Thing(spot: HideSpot.Spot(whole), drawn: true), window: window?.id), from: point)
            }
            return pointerMoved(to: point)
        }
        // A drag back to almost nothing is no pick, and nothing to mark.
        if area.width >= Self.minSide, area.height >= Self.minSide {
            // What is taken is seen first, so a frame that still had some way to go gets there.
            guard !shown.isClose(to: area, within: 3), !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion else {
                return take(.area(flipped(area)))
            }
            waiting = Task { [weak self] in
                try? await Task.sleep(for: .milliseconds(170))
                guard !Task.isCancelled, let self else { return }
                take(.area(flipped(area)))
            }
        } else if state.recording {
            endDrag()
            pointerMoved(to: place(of: event))
        } else {
            events?.done(nil, [])
        }
    }

    override func rightMouseDown(with event: NSEvent) {
        // By then there is work to lose. Escape and Discard say what they do.
        guard state.marking == nil else { return }
        waiting?.cancel()
        events?.done(nil, [])
    }

    override func flagsChanged(with event: NSEvent) {
        // The next ⌘ shortcut is for the app below, which gets the keys back as this goes.
        if finished, event.modifierFlags.contains(.command) { window?.orderOut(nil) }
        guard !settling else { return }
        let option = event.modifierFlags.contains(.option)
        if state.optionHeld != option {
            state.optionHeld = option
            updateHover()
        }
        guard state.area != nil, let drag else { return }
        let snapping = snaps(event)
        guard drag.snapping != snapping else { return }
        self.drag?.snapping = snapping
        updateDrag()
    }

    /// ⌘↩ copies at once, also while a note is being typed.
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        guard state.marking != nil, Key.returns.contains(event.keyCode), event.modifierFlags.contains(.command)
        else { return super.performKeyEquivalent(with: event) }
        copyMarked()
        return true
    }

    override func keyDown(with event: NSEvent) {
        let isV = event.charactersIgnoringModifiers?.lowercased() == "v" && !event.isARepeat && event.modifierFlags.isDisjoint(with: [.command, .control])
        let undoes = event.keyCode == Key.backspace
            || event.modifierFlags.contains(.command) && event.charactersIgnoringModifiers == "z"
        if finished {
            window?.orderOut(nil)
        } else if event.keyCode == Key.escape {
            waiting?.cancel()
            events?.done(nil, [])
        } else if settling {
            return
        } else if state.recording, Key.returns.contains(event.keyCode), drag == nil {
            click()
        } else if state.batch.collecting && Key.returns.contains(event.keyCode) {
            events?.finishBatch()
        } else if state.batch.collecting && undoes {
            state.batch.picks.undo()
        } else if state.marking != nil {
            if Key.returns.contains(event.keyCode) { copyMarked() } else if undoes { marking?.undo() } else if event.keyCode == Key.tab {
                marking?.nextShape(back: event.modifierFlags.contains(.shift))
            } else if isV { marking?.vanishPointed() }
        } else if event.keyCode == Key.space {
            // Pressed during a drag it moves the area, as it does in macOS. Repeats count:
            // Space may have gone down before the screen was frozen.
            if state.area != nil {
                movingFrom = movingFrom ?? state.pointer
            } else if !state.windowMode {
                events?.windowMode(true)
            }
        } else if event.charactersIgnoringModifiers?.lowercased() == "s", !state.recording, !state.batch.collecting, drag == nil {
            if !event.isARepeat { scrollLit() }
        } else if isV {
            vanishLit()
        } else if undoes, drag == nil, vanish?.undo() == true {
            return
        } else if event.keyCode == Key.up {
            step(1)
        } else if event.keyCode == Key.down {
            step(-1)
        } else {
            super.keyDown(with: event)
        }
    }

    override func keyUp(with event: NSEvent) {
        guard event.keyCode == Key.space else { return super.keyUp(with: event) }
        if movingFrom != nil { movingFrom = nil } else { events?.windowMode(false) }
    }
}
