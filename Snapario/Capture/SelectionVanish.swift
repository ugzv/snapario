import AppKit
import SnaparioCore

/// Makes things vanish from the frozen screen while picking what to capture. What was lying over a
/// window, such as a notification, gives way to what is really behind it. Anything else is erased as
/// in the editor, and goes along with the picture, so it can be brought back there.
final class SelectionVanish {
    /// Something to be gone from the screen.
    struct Thing {
        /// In shares of the screen.
        var spot: HideAim.Thing
        /// The window it is in, or nil for one that is itself to go.
        var window: CGWindowID?
        /// The window that goes, a whole one.
        var closes: CGWindowID?
        /// The window that can be behind it, and where that is, in the overlay's points.
        var behind: (id: CGWindowID, bounds: CGRect)?
    }

    private struct Gone {
        let area: HiddenArea
        let thing: Thing
        /// What is behind it, once that is known.
        var real: CGImage?
        var isLookedUp = false
    }

    private let state: SelectionState
    private let size: CGSize
    /// The screen as it was frozen, and with what is behind the things taken off its windows.
    private let frozen: CGImage
    private(set) var image: CGImage
    private let picture: (CGWindowID) async -> Shot?
    /// Told when `image` or what is gone from it has changed.
    private let onChange: () -> Void
    private var gone: [Gone] = []
    /// What was put in the place of each that is erased, and where, in pixels of the screen.
    private var painted: [UUID: (image: CGImage, at: CGRect)] = [:]
    /// The picture without what is gone is being made.
    private(set) var work: Task<Void, Never>?

    init(state: SelectionState, size: CGSize, frozen: CGImage, picture: @escaping (CGWindowID) async -> Shot?, onChange: @escaping () -> Void) {
        (self.state, self.size, self.frozen, image) = (state, size, frozen, frozen)
        self.picture = picture
        self.onChange = onChange
    }

    /// The windows that are gone.
    var closed: Set<CGWindowID> { Set(gone.compactMap(\.thing.closes)) }

    /// Whether what was seen at `rect`, in the overlay's points, is gone.
    func isGone(_ rect: CGRect) -> Bool {
        gone.contains { one in
            guard one.area.shape == nil else { return false }
            let shared = one.area.rect.scaled(to: size).intersection(rect)
            return !shared.isNull && shared.width * shared.height > rect.width * rect.height * 0.7
        }
    }

    func add(_ thing: Thing, from hand: CGPoint) {
        let erases = Setting.erases || thing.closes != nil
        let area = HiddenArea(thing.spot.spot.rect, erased: erases ? true : nil, shape: thing.spot.mask.flatMap(ShapeMask.init))
        (state.vanishing.hand, state.vanishing.went) = (hand.shares(of: size), thing.spot)
        gone.append(Gone(area: area, thing: thing, isLookedUp: thing.behind == nil))
        update()
    }

    /// Brings back what went last. False when nothing is gone.
    func undo() -> Bool {
        guard gone.popLast() != nil else { return false }
        update()
        return true
    }

    /// Brings everything back, for what is taken from the live screen.
    func clear() {
        guard !gone.isEmpty else { return }
        gone = []
        update()
    }

    private func update() {
        let areas = gone.map(\.area)
        state.vanishing.hidden = areas
        onChange()
        work = Task {
            for index in gone.indices where !gone[index].isLookedUp {
                let one = gone[index], real = await behind(one)
                guard state.vanishing.hidden == areas else { return }
                (gone[index].real, gone[index].isLookedUp) = (real, true)
            }
            let pixels = CGSize(width: frozen.width, height: frozen.height)
            let real = gone.compactMap { one in one.real.map { (image: $0, at: one.area.rect.scaled(to: pixels).integral) } }
            let rest = gone.filter { $0.real == nil }.map(\.area), frozen = frozen
            let made = await Task.detached(priority: .userInitiated) { () -> (CGImage, CGImage, [UUID: (image: CGImage, at: CGRect)])? in
                var painted: [UUID: (image: CGImage, at: CGRect)] = [:]
                guard let base = frozen.with(real), let covered = Redactor.hiding(rest, in: base, onPaint: { painted[$0.id] = ($1, $2) }) else { return nil }
                return (base, covered, painted)
            }.value
            guard state.vanishing.hidden == areas, let made else { return }
            (image, painted) = (made.0, made.2)
            state.vanishing.covered = areas.isEmpty ? nil : (made.1, areas)
            onChange()
        }
    }

    /// What the window behind something shows there, when it does lie over it.
    private func behind(_ one: Gone) async -> CGImage? {
        guard let (id, bounds) = one.thing.behind, let shot = await picture(id), shot.fits(bounds) else { return nil }
        let pixels = CGSize(width: frozen.width, height: frozen.height), across = pixels.width / size.width
        guard abs(across - shot.scale) < 0.01 else { return nil }
        let place = one.area.rect.scaled(to: pixels).integral, corner = CGPoint(x: (bounds.minX * across).rounded(), y: (bounds.minY * across).rounded())
        let window = CGRect(x: 0, y: 0, width: shot.image.width, height: shot.image.height), there = place.offsetBy(dx: -corner.x, dy: -corner.y)
        guard window.contains(there), let part = shot.image.cropping(to: there) else { return nil }
        // A whole window is known to be in front.
        if one.thing.closes != nil { return part }
        let room = max(10, min(place.width, place.height) * 0.2), wide = place.insetBy(dx: -room, dy: -room).integral
            .intersection(window.offsetBy(dx: corner.x, dy: corner.y)).intersection(CGRect(origin: .zero, size: pixels))
        guard let seen = frozen.cropping(to: wide), let own = shot.image.cropping(to: wide.offsetBy(dx: -corner.x, dy: -corner.y)) else { return nil }
        let box = place.offsetBy(dx: -wide.minX, dy: -wide.minY).shares(of: wide.size)
        return await Task.detached(priority: .userInitiated) { seen.isCovered(over: own, at: box) }.value ? part : nil
    }

    /// What is to be hidden in a picture of `place`, in the overlay's points. One that comes from a
    /// window's own picture has only that window's things in it. A part of the screen keeps what was
    /// painted there: it has less round it to make that from. A `whole` window has all of its own.
    func hidden(in place: CGRect, window: CGWindowID?, whole: Bool = false) -> [HiddenArea] {
        let across = CGFloat(frozen.width) / size.width
        let pixels = CGRect(x: (place.minX * across).rounded(), y: (place.minY * across).rounded(), width: (place.width * across).rounded(), height: (place.height * across).rounded())
        return gone.filter { $0.real == nil && (window == nil || $0.thing.window == window) }.compactMap { one in
            var area = one.area.inside(place.shares(of: size))
            if !whole, let painted = painted[one.area.id] { area?.painted = PaintedPart(painted.image, at: painted.at, in: pixels) }
            return area
        }
    }
}
