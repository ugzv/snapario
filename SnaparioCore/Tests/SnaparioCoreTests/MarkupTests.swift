import Foundation
import Testing
@testable import SnaparioCore

private func box(_ x: Double, _ width: Double) -> HiddenArea {
    HiddenArea(CGRect(x: x, y: 0.1, width: width, height: 0.1))
}

@Test("A detail found again is not covered twice, and a neighbour is not taken for it", arguments: [
    (found: box(0.1, 0.2), isNew: false),
    (found: box(0.15, 0.2), isNew: false),
    // A small box wholly inside a larger known one is the same spot.
    (found: box(0.12, 0.05), isNew: false),
    (found: box(0.25, 0.2), isNew: true),
    (found: box(0.5, 0.2), isNew: true),
])
func searchFindsOnlyWhatIsNew(found: HiddenArea, isNew: Bool) {
    #expect([box(0.1, 0.2)].new(in: [found]).count == (isNew ? 1 : 0))
}

private struct PrivacyCase: Sendable {
    /// One entry per area on file: true when that area is switched off.
    var off: [Bool]
    var searched = false
    var step: ShelfItem.PrivacyStep
}

private let privacyCases = [
    PrivacyCase(off: [], step: .search),
    PrivacyCase(off: [], searched: true, step: .nothing),
    PrivacyCase(off: [true, true], searched: true, step: .hide),
    PrivacyCase(off: [false, true], searched: true, step: .show),
    // A box drawn by hand on a picture that was never searched is still shown first.
    PrivacyCase(off: [false], step: .show),
]

/// Prevents the hide button from showing details when asked to hide them, and prevents an
/// area that is switched off from being covered in the picture that is sent.
@Test("One press hides or shows private details, whichever is the opposite of now", arguments: privacyCases)
private func privacyToggle(_ example: PrivacyCase) {
    var item = ShelfItem(url: URL(fileURLWithPath: "/tmp/a.png"), kind: .image, source: .snapario, createdAt: Date())
    let areas = example.off.map { HiddenArea(CGRect(x: 0, y: 0, width: 0.1, height: 0.1), off: $0 ? true : nil) }
    item.hidden = areas.isEmpty ? nil : areas
    item.searched = example.searched ? .details : []
    #expect(item.privacyStep() == example.step)
    #expect(item.covered.count == example.off.filter { !$0 }.count)
    #expect(areas.switching(areas, off: false).covered.count == areas.count)
    #expect(areas.switching(areas, off: true).covered.isEmpty)

    // Prevents: the main hide button covering or uncovering other people's names, which are
    // a level of their own.
    let person = HiddenArea(CGRect(x: 0.5, y: 0.5, width: 0.1, height: 0.1), standIn: "Person 1", off: true, person: true)
    let all = areas + [person]
    item.hidden = all
    #expect(item.privacyStep() == example.step)
    #expect(item.privacyStep(.people) == .hide)
    #expect(all.switching(all.at(.details), off: false).last?.off == true)
    #expect(all.switching(all.at(.people), off: false).covered.count == item.covered.count + 1)
    // Covers drawn by hand are not what was found.
    #expect(all.at(.details, onlyFound: true).isEmpty && all.at(.people, onlyFound: true) == [person])
}

/// Export and resizing a saved capture must all preserve the marked pill.
@Test func markedCornersScaleWithTheirBox() throws {
    let picture = CGRect(x: 20, y: 30, width: 400, height: 300)
    let pill = CGRect(x: 80, y: 90, width: 90, height: 32)
    let marker = Marker(pill, on: picture, cornerRadius: 16)
    let saved = try JSONEncoder().encode(marker)
    let restored = try JSONDecoder().decode(Marker.self, from: saved)
    #expect(restored.cornerRadius(in: CGSize(width: 180, height: 64)) == 32)
    let plain = try JSONDecoder().decode(Marker.self, from: JSONEncoder().encode(Marker(pill, on: picture)))
    #expect(plain.cornerRadius(in: pill.size) == nil)
}

@Test func cropRemovesNotesOutsideAndRelocatesClippedBoxes() throws {
    let picture = CGRect(x: 0, y: 0, width: 100, height: 100)
    let crop = CGRect(x: 0.25, y: 0.25, width: 0.5, height: 0.5)
    let point = Marker(x: 0.5, y: 0.5)
    #expect(point.cropped(to: crop) == point)
    #expect(Marker(x: 0, y: 0).cropped(to: crop) == nil)
    var mark = Marker(CGRect(x: 50, y: 0, width: 50, height: 50), on: picture)
    mark.note = "inside"
    let clipped = try #require(mark.cropped(to: crop))
    #expect(clipped.x == 0.5 && clipped.y == 0)
    #expect(clipped.width == 0.5 && clipped.height == 0.5)
    #expect(clipped.note == mark.note)
    #expect(mark.cropped(to: .zero) == nil)
}

@Test func snappedArrowStaysOnThePillAfterSaveAndCrop() throws {
    let frame = CGRect(x: 0, y: 0, width: 400, height: 200)
    let target = CGRect(x: 250, y: 20, width: 120, height: 40)
    var pill = ScreenBox(target, .surface)
    pill.cornerRadius = target.height / 2
    let snap = try #require(Marker.target(at: CGPoint(x: 322, y: 35), in: [pill, ScreenBox(frame, .surface)], picture: frame))
    var marker = Marker(snap.rect, on: frame, cornerRadius: snap.cornerRadius)
    marker.style = .arrow
    let saved = try JSONDecoder().decode(Marker.self, from: JSONEncoder().encode(marker))
    let copy = try #require(saved.cropped(to: CGRect(x: 0.5, y: 0, width: 0.5, height: 0.5)))
    #expect(copy.style == .arrow)
    #expect(copy.cornerRadius(in: target.size) == target.height / 2)
    let arrow = try #require(Marker.arrow(to: target, in: frame, unit: 12))
    #expect(frame.contains(arrow.boundingBoxOfPath))
    #expect(arrow.boundingBoxOfPath.maxX == target.minX)
    #expect(Marker.target(at: CGPoint(x: 2, y: 4), in: [ScreenBox(frame, .surface)], picture: frame) == nil)
}

@Test func directedArrowKeepsItsTipAndDirectionAcrossSaveAndCrop() throws {
    let size = CGSize(width: 800, height: 400)
    let arrow = Marker.pointing(to: CGPoint(x: 300, y: 200), from: CGPoint(x: 700, y: 200), in: size)
    let short = Marker.pointing(to: CGPoint(x: 300, y: 200), from: CGPoint(x: 290, y: 200), in: size)
    let tail = try #require(short.arrowTail)
    #expect(tail.x < short.x && tail.y == short.y)
    let saved = try JSONDecoder().decode(Marker.self, from: JSONEncoder().encode(arrow))
    let copy = try #require(saved.cropped(to: CGRect(x: 0.25, y: 0, width: 0.5, height: 1)))
    #expect(copy.x == 0.25 && copy.y == 0.5)
    #expect(copy.arrowTail == CGPoint(x: 1, y: 0.5))
    #expect(copy.width == nil)
    #expect(saved.cropped(to: CGRect(x: 0.5, y: 0, width: 0.5, height: 1)) == nil)
    let path = try #require(copy.arrowPath(in: CGSize(width: 400, height: 400), unit: 12))
    #expect(path.boundingBoxOfPath.minX == 100)
    #expect(path.boundingBoxOfPath.maxX == 400)
}

@Test func clickArrowHasAShaftEvenAtTheImageCorners() throws {
    let size = CGSize(width: 640, height: 480)
    for point in [CGPoint.zero, CGPoint(x: 639, y: 479)] {
        let marker = Marker.pointing(to: point, in: size)
        let tail = try #require(marker.arrowTail)
        #expect(tail.x > 0 && tail.x < 1 && tail.y > 0 && tail.y < 1)
        let path = try #require(marker.arrowPath(in: size, unit: 12))
        #expect(CGRect(origin: .zero, size: size).contains(path.boundingBoxOfPath))
    }
}

/// A lone mark used to carry a "1" that pointed at nothing.
@Test(arguments: [
    (nil as Numbering?, 0, false), (nil, 1, false), (nil, 2, true),
    (.auto, 1, false), (.always, 1, true), (.always, 0, false), (.never, 3, false),
])
func numbersShowWhenTheyHelp(mode: Numbering?, marks: Int, shown: Bool) {
    #expect(Numbering.shows(mode, markers: marks) == shown)
}

/// A click in the middle of a long line put the arrow at the line's far end.
@Test(arguments: [60, 300, 500, 940.0])
func anArrowIsWhereTheClickWas(x: CGFloat) throws {
    let size = CGSize(width: 1000, height: 600), plan = ArrowPlan(size: size, unit: 11, content: []), note = CGSize(width: 120, height: 22)
    let line = CGRect(x: 40, y: 300, width: 920, height: 24), column = CGRect(x: 480, y: 10, width: 40, height: 580)
    for (thing, spot) in [(line, CGPoint(x: x, y: 312)), (column, CGPoint(x: 500, y: x * 0.6))] {
        let arrow = plan.arrow(at: thing, spot: spot, note: note), tip = arrow.tip.scaled(to: size)
        #expect(hypot(tip.x - spot.x, tip.y - spot.y) < 80)
        #expect(try !#require(arrow.arrowPath(in: size, unit: 11)?.boundingBoxOfPath).intersects(thing))
    }
}

/// A mark could only be taken away and made again, never moved.
@Test func aMarkMovesByWhatWasGripped() throws {
    let size = CGSize(width: 400, height: 200), picture = CGRect(origin: .zero, size: size)
    let arrow = Marker.pointing(to: CGPoint(x: 100, y: 100), from: CGPoint(x: 300, y: 100), in: size)
    func grip(_ marker: Marker, _ x: CGFloat, _ y: CGFloat) -> Marker.Grip? { marker.grip(at: CGPoint(x: x, y: y), in: size, reach: 7) }
    #expect([grip(arrow, 104, 100), grip(arrow, 200, 103), grip(arrow, 295, 98)] == [.tip, .whole, .tail])
    var box = Marker(CGRect(x: 100, y: 50, width: 100, height: 60), on: picture)
    box.style = .highlight
    #expect([grip(box, 198, 112), grip(box, 150, 50), grip(box, 150, 80)] == [.corner(right: true, bottom: true), .whole, nil])

    func moved(_ marker: Marker, _ grip: Marker.Grip, by x: CGFloat, _ y: CGFloat) -> Marker { marker.dragged(grip, from: .zero, to: CGPoint(x: x, y: y), in: size) }
    #expect(moved(arrow, .tip, by: 0, 40).arrowTail == arrow.arrowTail && moved(arrow, .tail, by: 0, 40).tip == arrow.tip)
    // Pushed past the edge, a mark keeps its size and an arrow its direction.
    let pushed = moved(arrow, .whole, by: 300, 0)
    #expect(try #require(pushed.arrowTail).x == 1 && abs(pushed.x - 0.5) < 0.001)
    #expect(try #require(moved(box, .whole, by: -300, 0).box).scaled(to: size).isClose(to: CGRect(x: 0, y: 50, width: 100, height: 60), within: 0.01))
    // A corner dragged past the opposite one turns the box over.
    #expect(try #require(moved(box, .corner(right: true, bottom: true), by: -150, 0).box).scaled(to: size).isClose(to: CGRect(x: 50, y: 50, width: 50, height: 60), within: 0.01))
}

/// A box being drawn jumped to every word it passed, or never settled on what it was drawn round.
@Test func aDrawnBoxSettlesOnlyWhereTheHandDoes() {
    let window = CGRect(x: 0, y: 0, width: 800, height: 500), card = CGRect(x: 200, y: 100, width: 200, height: 120)
    let targets = SmartSelect.Targets([ScreenBox(card, .surface)])
    var fast = SmartSelect.BoxDrag(from: CGPoint(x: 197, y: 97), time: 0)
    fast.move(to: CGPoint(x: 300, y: 160), time: 0.02, in: targets, window: window, snapping: true)
    fast.move(to: CGPoint(x: 404, y: 223), time: 0.04, in: targets, window: window, snapping: true)
    #expect(fast.held == nil && fast.rect == CGRect(x: 197, y: 97, width: 207, height: 126))
    fast.rest(at: CGPoint(x: 404, y: 223), in: targets, window: window, snapping: true)
    #expect(fast.held == card && fast.rect == card)
    var free = SmartSelect.BoxDrag(from: CGPoint(x: 197, y: 97), time: 0)
    free.move(to: CGPoint(x: 404, y: 223), time: 2, in: targets, window: window, snapping: false)
    free.rest(at: CGPoint(x: 404, y: 223), in: targets, window: window, snapping: false)
    #expect(free.held == nil && free.rect.width == 207)
}

/// With the Note tool, a click on an arrow dropped a second mark beside it and left the arrow
/// empty.
@Test func aNoteClickFindsTheMarkItIsAbout() {
    let size = CGSize(width: 400, height: 200)
    let picture = CGRect(origin: .zero, size: size)
    let arrow = Marker.pointing(to: CGPoint(x: 100, y: 100), from: CGPoint(x: 300, y: 100), in: size)
    var outline = Marker(CGRect(x: 20, y: 20, width: 100, height: 60), on: picture)
    outline.style = .outline
    var highlight = Marker(CGRect(x: 250, y: 20, width: 100, height: 40), on: picture)
    highlight.style = .highlight
    let marks = [arrow, outline, highlight]
    func hit(_ x: CGFloat, _ y: CGFloat) -> UUID? { Marker.hit(at: CGPoint(x: x, y: y), in: size, among: marks, reach: 12)?.id }

    #expect(hit(200, 104) == arrow.id)
    #expect(hit(20, 50) == outline.id)
    #expect(hit(300, 40) == highlight.id)
    // Inside an outline, away from its edge, is a spot that can have a note of its own.
    #expect(hit(70, 50) == nil)
    #expect(hit(350, 180) == nil)
    // Where an arrow and a box both answer, the arrow wins.
    var under = Marker(CGRect(x: 80, y: 80, width: 60, height: 40), on: picture)
    under.style = .highlight
    #expect(Marker.hit(at: CGPoint(x: 110, y: 100), in: size, among: [under, arrow], reach: 12)?.id == arrow.id)
}

/// A note beside an arrow's tail lay across the arrow, or ran off the picture's edge.
@Test(arguments: [
    // Tip, tail, and the side that carries on from the tail.
    (CGPoint(x: 300, y: 150), CGPoint(x: 250, y: 190), Marker.Side.left),
    (CGPoint(x: 200, y: 150), CGPoint(x: 250, y: 190), .right),
    (CGPoint(x: 250, y: 60), CGPoint(x: 252, y: 150), .below),
    (CGPoint(x: 250, y: 240), CGPoint(x: 252, y: 150), .above),
    // No room to the left of this tail: below it, still clear of the arrow.
    (CGPoint(x: 90, y: 80), CGPoint(x: 50, y: 120), .below),
])
func anArrowsNoteLiesPastItsTail(tip: CGPoint, tail: CGPoint, side: Marker.Side) {
    let size = CGSize(width: 500, height: 300), bubble = CGSize(width: 120, height: 30)
    let spot = NoteSpot(.pointing(to: tip, from: tail, in: size), in: size, radius: 13, numbered: false)
    #expect(spot.side(for: bubble, margin: 5) == side)
    let place = spot.place(bubble, on: side, margin: 5)
    #expect(CGRect(origin: .zero, size: size).contains(place) && !place.contains(tip) && !place.contains(spot.center))
}

/// A box's note covered the box, or its number, when the box was near an edge.
@Test(arguments: [false, true], [CGPoint(x: 200, y: 120), CGPoint(x: 2, y: 2), CGPoint(x: 398, y: 2), CGPoint(x: 398, y: 258), CGPoint(x: 2, y: 258)])
func aBoxesNoteStaysClearOfIt(numbered: Bool, corner: CGPoint) {
    let size = CGSize(width: 500, height: 300), bubble = CGSize(width: 120, height: 30)
    let box = CGRect(origin: corner, size: CGSize(width: 100, height: 40))
    let spot = NoteSpot(Marker(box, on: CGRect(origin: .zero, size: size)), in: size, radius: 13, numbered: numbered)
    let place = spot.place(bubble, on: spot.side(for: bubble, margin: 5), margin: 5)
    #expect(CGRect(origin: .zero, size: size).contains(place) && !place.intersects(box))
    #expect(!numbered || !place.contains(spot.center))
}

/// A click near the left edge put the arrow's tail, and the note with it, against that edge.
@Test func aClickArrowLeavesRoomForItsNote() throws {
    let size = CGSize(width: 1000, height: 600)
    let tail = try #require(Marker.pointing(to: CGPoint(x: 150, y: 300), in: size, note: 120).arrowTail)
    #expect(tail.x * size.width > 150)
    let free = try #require(Marker.pointing(to: CGPoint(x: 500, y: 300), in: size, note: 120).arrowTail)
    #expect(free.x < 0.5)
}

/// An arrow let go on a word lay across it, and one let go on a face in a photo must not be
/// moved to the photo's edge.
@Test func anArrowStopsAtASmallThingAndGoesIntoALargeOne() {
    let size = CGSize(width: 1000, height: 600), plan = ArrowPlan(size: size, unit: 10, content: [])
    let word = CGRect(x: 200, y: 100, width: 120, height: 20), photo = CGRect(x: 200, y: 100, width: 300, height: 200)
    func tip(from start: CGPoint, to end: CGPoint, on thing: CGRect) -> CGPoint { plan.arrow(from: start, to: end, on: thing).tip.scaled(to: size) }
    let start = CGPoint(x: 60, y: 110), end = CGPoint(x: 260, y: 110)
    #expect(tip(from: start, to: end, on: word).isNear(CGPoint(x: 196.5, y: 110)))
    #expect(tip(from: start, to: end, on: photo).isNear(end))
    // Drawn within the thing, it goes where it was let go.
    #expect(tip(from: CGPoint(x: 210, y: 110), to: end, on: word).isNear(end))
}

/// A hand is a few degrees off level. A clear slant is meant.
@Test func aNearlyLevelArrowIsMadeLevel() throws {
    let size = CGSize(width: 1000, height: 600), plan = ArrowPlan(size: size, unit: 10, content: [])
    let level = plan.arrow(from: CGPoint(x: 100, y: 310), to: CGPoint(x: 300, y: 300), on: nil)
    #expect(level.arrowTail.map { Double($0.y) } == level.y)
    let slanted = plan.arrow(from: CGPoint(x: 100, y: 350), to: CGPoint(x: 300, y: 300), on: nil)
    #expect(try #require(slanted.arrowTail).scaled(to: size).isNear(CGPoint(x: 100, y: 350)))
}

/// Arrows lay across the words beside what they pointed at, and across each other.
@Test func anArrowGoesRoundWhatIsInTheWay() throws {
    let size = CGSize(width: 1000, height: 600), thing = CGRect(x: 450, y: 280, width: 100, height: 30), note = CGSize(width: 80, height: 20)
    // Words everywhere but to the right.
    let words = [CGRect(x: 0, y: 0, width: 1000, height: 270), CGRect(x: 0, y: 320, width: 1000, height: 280), CGRect(x: 0, y: 280, width: 440, height: 30)]
    let arrow = ArrowPlan(size: size, unit: 10, content: words).arrow(at: thing, note: note)
    #expect(try #require(arrow.arrowTail).x > 0.55 && arrow.side == .right)

    let first = ArrowPlan(size: size, unit: 10, content: []).arrow(at: thing, note: note)
    let second = ArrowPlan(size: size, unit: 10, content: [], markers: [first]).arrow(at: thing.offsetBy(dx: -20, dy: 40), note: note)
    let a = try #require(first.arrowPath(in: size, unit: 10)), b = try #require(second.arrowPath(in: size, unit: 10))
    #expect(!a.intersects(b))
}

private extension CGPoint {
    func isNear(_ other: CGPoint) -> Bool { hypot(x - other.x, y - other.y) < 0.01 }
}

/// A clicked thing's arrow ran across the thing or off the picture.
@Test(arguments: [
    CGRect(x: 400, y: 200, width: 120, height: 30), CGRect(x: 0, y: 0, width: 120, height: 30),
    CGRect(x: 880, y: 570, width: 120, height: 30), CGRect(x: 0, y: 570, width: 1000, height: 30),
    CGRect(x: 0, y: 0, width: 1000, height: 30), CGRect(x: 10, y: 300, width: 980, height: 30),
])
func anArrowAtAThingStaysClearOfIt(thing: CGRect) throws {
    let size = CGSize(width: 1000, height: 600)
    let arrow = ArrowPlan(size: size, unit: 11, content: []).arrow(at: thing, note: CGSize(width: 120, height: 22))
    let shaft = try #require(arrow.arrowPath(in: size, unit: 11)?.boundingBoxOfPath)
    #expect(CGRect(origin: .zero, size: size).contains(shaft) && !shaft.intersects(thing))
}

private func wobbly(_ count: Int, _ at: (CGFloat) -> CGPoint) -> [CGPoint] {
    (0...count).map { step in
        let point = at(CGFloat(step) / CGFloat(count))
        return CGPoint(x: point.x + (step % 3 == 0 ? 1.5 : -1), y: point.y + (step % 4 == 0 ? -1.5 : 1))
    }
}

/// Holding still turned a scribble, a tick or a square into a circle or a line.
@Test func onlyARoughLineOrCircleIsTidied() throws {
    let line = try #require(Pencil.tidied(wobbly(30) { CGPoint(x: 20 + $0 * 200, y: 60 + $0 * 6) }))
    #expect(line.count == 2 && line[0].y == line[1].y)
    let ring = wobbly(40) { CGPoint(x: 100 + cos($0 * 6.1) * 60, y: 80 + sin($0 * 6.1) * 25) }
    let circle = try #require(Pencil.tidied(ring))
    #expect(circle.count > 20 && circle.first!.isNear(circle.last!))

    let zigzag = wobbly(60) { CGPoint(x: 20 + $0 * 160, y: 60 + sin($0 * 25) * 14) }
    let tick = wobbly(30) { $0 < 0.3 ? CGPoint(x: 20 + $0 * 60, y: 60 + $0 * 60) : CGPoint(x: 38 + ($0 - 0.3) * 90, y: 78 - ($0 - 0.3) * 90) }
    let twice = wobbly(80) { CGPoint(x: 100 + cos($0 * 12.4) * 60, y: 80 + sin($0 * 12.4) * 40) }
    let square = wobbly(40) { t in
        let side = min(Int(t * 4), 3), along = (t * 4 - CGFloat(side)) * 80
        return [CGPoint(x: along, y: 0), CGPoint(x: 80, y: along), CGPoint(x: 80 - along, y: 80), CGPoint(x: 0, y: 80 - along)][side]
    }
    for drawing in [zigzag, tick, twice, square] { #expect(Pencil.tidied(drawing) == nil) }
}

/// A version from before the pencil could not read the whole shelf once one was on it.
@Test func aPencilsLineIsReadByOldVersionsAndSurvives() throws {
    let page = CGRect(x: 0, y: 0, width: 400, height: 200)
    var mark = Marker(stroke: [CGPoint(x: 100, y: 100), CGPoint(x: 200, y: 50), CGPoint(x: 300, y: 100)], on: page)
    mark.color = Marker.palette[1]
    let data = try JSONEncoder().encode(mark)
    let saved = try #require(try JSONSerialization.jsonObject(with: data) as? [String: Any])
    #expect(saved["style"] as? String == "outline" && mark.style == .pencil)
    let read = try JSONDecoder().decode(Marker.self, from: data)
    #expect(read == mark)

    // It answers on its line, not inside its box, and a crop leaves what is left in place.
    #expect(Marker.hit(at: CGPoint(x: 200, y: 54), in: page.size, among: [mark], reach: 6) != nil)
    #expect(Marker.hit(at: CGPoint(x: 200, y: 90), in: page.size, among: [mark], reach: 6) == nil)
    let half = try #require(mark.cropped(to: CGRect(x: 0.5, y: 0, width: 0.5, height: 1)))
    let end = try #require(half.strokePath(in: CGSize(width: 200, height: 200))).currentPoint
    #expect(hypot(end.x - 100, end.y - 100) < 0.1)

    mark.style = .highlight
    #expect(mark.style == .highlight && mark.strokePath(in: page.size) == nil)
}

/// A cover drawn over a found detail and what is beside it shrank to the detail.
@Test func aDrawnCoverHidesAllOfItsBox() {
    let found = HiddenArea(CGRect(x: 0.1, y: 0.1, width: 0.3, height: 0.1), standIn: "name@example.com", off: true)
    let wide = CGRect(x: 0.1, y: 0.1, width: 0.45, height: 0.1), inside = CGRect(x: 0.15, y: 0.12, width: 0.1, height: 0.05)
    var areas = [found]
    areas.cover(wide)
    #expect(areas.covered.map(\.rect) == [wide])
    areas = [found]
    areas.cover(inside)
    #expect(areas.count == 1 && areas.covered.map(\.id) == [found.id])
}
