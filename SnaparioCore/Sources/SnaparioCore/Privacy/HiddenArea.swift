import CoreGraphics
import Foundation

/// What can be hidden on its own: private details, or other people's names. The main hide button
/// is for the first. One value can also stand for both.
public struct PrivacyLevel: OptionSet, Codable, Hashable, Sendable {
    public let rawValue: Int
    public init(rawValue: Int) { self.rawValue = rawValue }
    public static let details = PrivacyLevel(rawValue: 1)
    public static let people = PrivacyLevel(rawValue: 2)

    public static let each: [PrivacyLevel] = [.details, .people]
}

/// A box on a picture that is covered up before the picture is handed out.
public struct HiddenArea: Identifiable, Codable, Hashable, Sendable {
    public var id: UUID
    /// The box in shares of the picture.
    public var x: Double
    public var y: Double
    public var width: Double
    public var height: Double
    /// Harmless text to show in place of what was there, such as "name@example.com". Without
    /// one, the box is pixelated.
    public var standIn: String?
    /// True while the part is shown after all. The box is kept, so it can be hidden again.
    public var off: Bool?
    /// True for another person's name, which is a level of its own.
    public var person: Bool?
    /// True for the profile picture beside a hidden name. It is shown melted into a few soft
    /// patches of colour, and belongs to the same level as the name.
    public var face: Bool?
    /// True when it is gone altogether, with the background closed over it.
    public var erased: Bool?
    /// What of the box a thing in a photo fills. Only that is erased, and what is beside it stays.
    public var shape: ShapeMask?
    /// What was put in its place on the screen it was taken from. The picture alone can have too
    /// little round it to make that again.
    public var painted: PaintedPart?

    public var level: PrivacyLevel { person == true ? .people : .details }

    /// Found by Snapario, not drawn by hand.
    public var wasFound: Bool { standIn != nil || face == true }

    /// In shares of the picture.
    public var rect: CGRect { CGRect(x: x, y: y, width: width, height: height) }

    /// The same area on a picture of only `part`, which is in shares of this one. Nil when it is not in there.
    public func inside(_ part: CGRect) -> HiddenArea? {
        let here = rect.intersection(part)
        guard !here.isNull, here.width > part.width * 0.001, here.height > part.height * 0.001 else { return nil }
        var area = self
        area.painted = nil
        (area.x, area.y) = ((here.minX - part.minX) / part.width, (here.minY - part.minY) / part.height)
        (area.width, area.height) = (here.width / part.width, here.height / part.height)
        guard let shape, here != rect else { return area }
        area.shape = shape.cut(to: CGRect(x: (here.minX - x) / width, y: (here.minY - y) / height, width: here.width / width, height: here.height / height))
        return area.shape == nil ? nil : area
    }

    /// True when two boxes cover mostly the same spot, so the same detail is not hidden twice.
    public func overlaps(_ other: HiddenArea) -> Bool {
        let shared = rect.intersection(other.rect)
        guard !shared.isNull else { return false }
        return shared.width * shared.height > 0.5 * min(width * height, other.width * other.height)
    }

    public init(
        _ rect: CGRect, standIn: String? = nil, off: Bool? = nil, person: Bool? = nil, face: Bool? = nil, erased: Bool? = nil,
        shape: ShapeMask? = nil
    ) {
        id = UUID()
        (x, y, width, height) = (rect.minX, rect.minY, rect.width, rect.height)
        self.standIn = standIn
        self.off = off
        self.person = person
        self.face = face
        self.erased = erased
        self.shape = shape
    }
}

public extension [HiddenArea] {
    /// Of what a search found, the areas not on file here yet.
    func new(in found: [HiddenArea]) -> [HiddenArea] {
        found.filter { area in !contains { $0.overlaps(area) } }
    }

    /// The list once `level` has been searched again: what an earlier search found there gives
    /// way to `found`, covered when anything at that level was. Boxes drawn by hand stay.
    func searchedAgain(for level: PrivacyLevel, finding found: [HiddenArea]) -> [HiddenArea] {
        let outdated = Set(at(level, onlyFound: true).map(\.id))
        let kept = filter { !outdated.contains($0.id) }
        let fresh = kept.new(in: found)
        return kept + fresh.switching(fresh, off: at(level).covered.isEmpty)
    }

    /// Covers all of `box`, in shares of the picture. When it lies inside details already found,
    /// those are covered, which hides at least as much.
    mutating func cover(_ box: CGRect, erasing: Bool = false, shape: ShapeMask? = nil) {
        let around = filter { $0.wasFound && $0.rect.contains(box) }
        self = around.isEmpty || erasing ? self + [HiddenArea(box, erased: erasing ? true : nil, shape: shape)] : switching(around, off: false)
    }

    /// The areas that are covered right now.
    var covered: [HiddenArea] { filter { $0.off != true } }

    /// What one hide button is about: the areas of its level, with `onlyFound` without those
    /// drawn by hand.
    func at(_ level: PrivacyLevel, onlyFound: Bool = false) -> [HiddenArea] {
        filter { level.contains($0.level) && ($0.wasFound || !onlyFound) }
    }

    /// The same list with all of `some` switched on or off.
    func switching(_ some: [HiddenArea], off: Bool) -> [HiddenArea] {
        let ids = Set(some.map(\.id))
        return map { area in
            guard ids.contains(area.id) else { return area }
            var area = area
            area.off = off ? true : nil
            return area
        }
    }
}
