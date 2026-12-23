import AppKit
import SnaparioCore
import SwiftUI

/// How far the picture in the notes editor is zoomed and moved, and the wheel, pinch,
/// trackpad and key input that does it.
@Observable
final class PictureZoom {
    private static let range: ClosedRange<CGFloat> = 1...8
    /// One click of a mouse wheel zooms by this factor, one press of ⌘+ or ⌘− too.
    private static let step: CGFloat = 1.25
    private static let wheelButtonNumber = 2

    /// How much larger than "fits the window" the picture is shown. 1 shows all of it.
    private(set) var scale: CGFloat = 1
    /// How far the zoomed picture is moved off centre.
    private(set) var pan: CGSize = .zero
    /// The picture's own size, once it is read.
    var picture: CGSize = .zero { didSet { settle() } }
    /// The zoom it opens at: all of it, or for a long page as wide as it is read, from its top.
    private(set) var home: CGFloat = 1
    private var isTall: Bool { TallPicture.isTall(picture) }
    /// A long page is no wider than this many points at first.
    private static let readingWidth: CGFloat = 900
    private var limits: ClosedRange<CGFloat> { Self.range.lowerBound...max(Self.range.upperBound, home * 4) }
    /// The room the picture has in the window.
    private var room: CGSize = .zero
    /// Where the pointer is in that room, or nil when it is elsewhere. Zooming aims here.
    var pointer: CGPoint?
    /// True while Space is held: a drag then moves the picture instead of hiding a part.
    private(set) var spaceDown = false
    /// True while the picture is being dragged around, by Space-drag or the wheel button.
    private(set) var grabbing = false
    /// Where the picture was when a Space-drag began.
    private var panFrom: CGSize?

    func fit(room: CGSize) {
        self.room = room
        settle()
        pan = clamped(pan, scale: scale)
    }

    /// Works out where it opens, and goes there if it has not been zoomed since.
    private func settle() {
        let fit = fitSize(in: room), before = home
        guard picture != .zero, room != .zero, fit.width > 0 else { return }
        home = isTall ? max(1, min(room.width, Self.readingWidth) / fit.width) : 1
        guard home != before, scale == before else { return }
        let top = before == 1
        scale = home
        pan = clamped(top ? CGSize(width: 0, height: CGFloat.greatestFiniteMagnitude) : pan, scale: home)
    }

    /// Round up in steps so a resize or pinch doesn't ask for a new image at every frame.
    func pixels(density: CGFloat) -> Int {
        let pixels = max(room.width, room.height) * density * scale
        return max(Int((pixels / 512).rounded(.up)), 2) * 512
    }

    /// The largest size at which the whole picture fits the room.
    func fitSize(in room: CGSize) -> CGSize {
        guard picture.width > 0, picture.height > 0, room.width > 0, room.height > 0 else { return room }
        let scale = min(room.width / picture.width, room.height / picture.height)
        return CGSize(width: picture.width * scale, height: picture.height * scale)
    }

    /// Keeps the picture from being moved further than its own edges.
    private func clamped(_ pan: CGSize, scale: CGFloat) -> CGSize {
        let fit = fitSize(in: room)
        let reachX = max((fit.width * scale - room.width) / 2, 0)
        let reachY = max((fit.height * scale - room.height) / 2, 0)
        return CGSize(width: min(max(pan.width, -reachX), reachX), height: min(max(pan.height, -reachY), reachY))
    }

    private func move(by x: CGFloat, _ y: CGFloat) {
        pan = clamped(CGSize(width: pan.width + x, height: pan.height + y), scale: scale)
    }

    /// Zooms so that the spot under `point` stays under it. With no point, the middle stays.
    func zoom(to wanted: CGFloat, at point: CGPoint? = nil, animated: Bool) {
        let new = min(max(wanted, limits.lowerBound), limits.upperBound)
        guard new != scale, room != .zero else { return }
        let middle = CGPoint(x: room.width / 2, y: room.height / 2)
        let point = point ?? middle
        let ratio = new / scale
        // The picture's centre moves away from the fixed spot by the same factor it grows.
        let centre = CGPoint(
            x: point.x - (point.x - middle.x - pan.width) * ratio,
            y: point.y - (point.y - middle.y - pan.height) * ratio)
        let moved = clamped(CGSize(width: centre.x - middle.x, height: centre.y - middle.y), scale: new)
        withAnimation(animated && !NSWorkspace.shared.accessibilityDisplayShouldReduceMotion ? .snappy(duration: 0.18) : nil) {
            scale = new
            pan = moved
        }
    }

    // MARK: Dragging with Space held

    func drag(by translation: CGSize) {
        let from = panFrom ?? pan
        panFrom = from
        grabbing = true
        pan = clamped(CGSize(width: from.width + translation.width, height: from.height + translation.height), scale: scale)
    }

    func endDrag() {
        panFrom = nil
        grabbing = false
    }

    /// The hand shows that the picture can be moved, and closes while it is.
    func showHand() {
        (grabbing ? NSCursor.closedHand : spaceDown ? NSCursor.openHand : NSCursor.arrow).set()
    }

    // MARK: Events. Each returns true when it took the event.

    func keyDown(_ event: NSEvent) -> Bool {
        if event.keyCode == Key.space {
            spaceDown = true
            // Key repeat keeps coming while Space is held, which keeps the hand up.
            showHand()
            return true
        }
        // Matched by letter: these keys sit elsewhere on some keyboards.
        guard event.modifierFlags.contains(.command), let key = event.charactersIgnoringModifiers else { return false }
        switch key {
        case "0": zoom(to: home, animated: true)
        case "+", "=": zoom(to: scale * Self.step, at: pointer, animated: true)
        case "-": zoom(to: scale / Self.step, at: pointer, animated: true)
        default: return false
        }
        return true
    }

    func keyUp(_ event: NSEvent) -> Bool {
        guard event.keyCode == Key.space, spaceDown else { return false }
        spaceDown = false
        return true
    }

    /// Wheel, pinch and two-finger scroll over the picture. A mouse wheel zooms, since a
    /// mouse has no other way to. On a trackpad a pinch zooms and a scroll moves the picture. A long page is moved by either.
    func scrolled(_ event: NSEvent) -> Bool {
        guard let pointer, picture != .zero else { return false }
        switch event.type {
        case .magnify:
            zoom(to: scale * (1 + event.magnification), at: pointer, animated: false)
        case .smartMagnify:
            zoom(to: scale > home ? home : home * 2.5, at: pointer, animated: true)
        case .scrollWheel:
            let fromTrackpad = event.phase != [] || event.momentumPhase != []
            if isTall, scale > 1, !fromTrackpad, !event.modifierFlags.contains(.command) {
                // A long page is read by turning the wheel, as anywhere else.
                move(by: 0, event.scrollingDeltaY * (event.hasPreciseScrollingDeltas ? 1 : 40))
            } else if event.modifierFlags.contains(.command) || !fromTrackpad {
                // A wheel that reports fine movement is followed as it turns. One that
                // clicks moves a step at a time, eased so it does not jump.
                if event.hasPreciseScrollingDeltas {
                    zoom(to: scale * exp(event.scrollingDeltaY * 0.01), at: pointer, animated: false)
                } else if event.scrollingDeltaY != 0 {
                    zoom(to: scale * pow(Self.step, event.scrollingDeltaY > 0 ? 1 : -1), at: pointer, animated: true)
                }
            } else if scale > 1 {
                move(by: event.scrollingDeltaX, event.scrollingDeltaY)
            } else {
                return false
            }
        default:
            return false
        }
        return true
    }

    /// Pressing the mouse wheel and dragging moves the picture, as in most viewers.
    func wheelButton(_ event: NSEvent) -> Bool {
        guard event.buttonNumber == Self.wheelButtonNumber else { return false }
        switch event.type {
        case .otherMouseDown:
            guard pointer != nil else { return false }
            grabbing = true
        case .otherMouseDragged:
            guard grabbing else { return false }
            move(by: event.deltaX, event.deltaY)
        default:
            guard grabbing else { return false }
            grabbing = false
        }
        return true
    }
}
