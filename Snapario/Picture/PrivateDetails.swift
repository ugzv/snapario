import Foundation
import ImageIO
import os
import SnaparioCore
import Vision

/// Reads the text in a picture and reports where its private details are.
nonisolated enum PrivateDetails {
    /// A found box is made this much taller on each side, as a share of the text's height,
    /// so no edge of a letter shows above or below it.
    static let verticalGrowth: CGFloat = 0.15

    /// The Mac user's own name, in the forms it takes on screen.
    private static let ownNames = PrivateText.ownNames(fullName: NSFullUserName(), userName: NSUserName())

    private static let log = Logger.snapario("hide")

    /// The lines read from the newest pictures. Looking for private details, naming, placing
    /// and grouping each read the same picture, and reading is the slow part.
    private final class Read {
        let lines: [Line]
        let changed: Date?
        init(_ lines: [Line], changed: Date?) { (self.lines, self.changed) = (lines, changed) }
    }
    private nonisolated(unsafe) static let read: NSCache<NSURL, Read> = {
        let cache = NSCache<NSURL, Read>()
        cache.countLimit = 40
        return cache
    }()

    /// One line of text, read in the whole picture or in one stretch of it.
    struct Line {
        let text: VNRecognizedText
        /// The stretch it was read in, as a share of the picture from its bottom left, as Vision counts.
        var part = CGRect(x: 0, y: 0, width: 1, height: 1)
        var string: String { text.string }

        /// Where a piece of it is, or all of it, counted the same way.
        func box(of range: Range<String.Index>? = nil) -> CGRect? {
            guard let box = try? text.boundingBox(for: range ?? string.startIndex..<string.endIndex)?.boundingBox else { return nil }
            return CGRect(x: box.minX, y: part.minY + box.minY * part.height, width: box.width, height: box.height * part.height)
        }
    }

    /// Text recognition overlooks most of what a tall picture says: in a chat 7280 pixels high it
    /// read 15 lines, and 75 when given these many rows at a time. So one taller than this is
    /// read in stretches, which overlap by more than a line.
    private static let tallest = 2400, stretch = 1500, overlap = 150

    private static func linesOfTall(_ image: CGImage) -> [Line]? {
        let height = CGFloat(image.height)
        var lines: [Line] = []
        for rows in TallPicture.stretches(height: image.height, each: stretch, overlap: overlap) {
            guard let part = image.cropping(to: CGRect(x: 0, y: rows.lowerBound, width: image.width, height: rows.count)),
                  let found = recognize(VNImageRequestHandler(cgImage: part)) else { return nil }
            let place = CGRect(x: 0, y: 1 - CGFloat(rows.upperBound) / height, width: 1, height: CGFloat(rows.count) / height)
            let edge = 4 / height
            for line in found.map({ Line(text: $0.text, part: place) }) {
                guard let box = line.box() else { continue }
                // One cut by the edge is whole in the next stretch, and one in both counts once.
                if rows.upperBound < image.height, box.minY < place.minY + edge { continue }
                if rows.lowerBound > 0, box.maxY > place.maxY - edge { continue }
                if lines.suffix(40).contains(where: { $0.box().map { $0.contains(CGPoint(x: box.midX, y: box.midY)) } == true && $0.string == line.string }) { continue }
                lines.append(line)
            }
        }
        return lines
    }

    /// The lines of text in a picture, or nil when it cannot be read.
    private static func lines(in url: URL) -> [Line]? {
        let changed = (try? FileManager.default.attributesOfItem(atPath: url.path))?[.modificationDate] as? Date
        if let known = read.object(forKey: url as NSURL), known.changed == changed { return known.lines }
        let isTall = Upright.pixelSize(at: url).map { $0.height > tallest && $0.height > $0.width } == true
        guard let lines = isTall ? Upright.image(at: url).flatMap(linesOfTall) : recognize(VNImageRequestHandler(url: url)) else { return nil }
        read.setObject(Read(lines, changed: changed), forKey: url as NSURL)
        return lines
    }

    private static func recognize(_ handler: VNImageRequestHandler) -> [Line]? {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        // Keys and addresses are not words; correction would change them.
        request.usesLanguageCorrection = false
        do {
            try handler.perform([request])
        } catch {
            log.error("Could not read text: \(error.localizedDescription, privacy: .public)")
            return nil
        }
        return (request.results ?? []).compactMap { $0.topCandidates(1).first }.map { Line(text: $0) }
    }

    /// The lines of a picture still in memory, and where its private details are, as Vision's
    /// boxes: from the bottom left, as shares of its size. For the flight, which shows them
    /// before the picture is saved; the saved picture is searched as every picture is.
    static func glance(at image: CGImage) -> (lines: [CGRect], details: [CGRect])? {
        guard let lines = recognize(VNImageRequestHandler(cgImage: image)) else { return nil }
        let details = lines.flatMap { text in
            PrivateText.matches(in: text.string, own: ownNames).compactMap { text.box(of: $0.range) }
        }
        return (lines.compactMap { $0.box() }, details)
    }

    /// The text in a picture, line by line, for telling which project it shows. Nil when it
    /// cannot be read.
    static func text(in url: URL) -> String? {
        lines(in: url)?.map(\.string).joined(separator: "\n")
    }

    /// How much of a font's size its letters take: tall ones such as capitals above the
    /// line, low ones such as "o", and the part of "g" that hangs below.
    static let tallShare: CGFloat = 0.72
    private static let lowShare: CGFloat = 0.52
    static let hangShare: CGFloat = 0.22
    private static let lowLetters: Set<Character> = ["a", "c", "e", "g", "m", "n", "o", "p", "q", "r", "s", "u", "v", "w", "x", "y", "z", ".", ",", "-", "_", ":", " "]
    private static let hangingLetters: Set<Character> = ["g", "j", "p", "q", "y", ",", ";", "@", "(", ")"]

    /// A picture's pixels, read at most once and only when something asks for them.
    final class Pixels {
        private let url: URL
        private var tried = false
        private var read: CGImage?

        init(_ url: URL) { self.url = url }

        var image: CGImage? {
            if !tried {
                tried = true
                read = Upright.image(at: url)
            }
            return read
        }
    }

    /// The box around one piece of a line, to be shown as `standIn`.
    private static func area(
        around range: Range<String.Index>, in text: Line, of pixels: Pixels, standIn: String, person: Bool? = nil
    ) -> HiddenArea? {
        guard let found = text.box(of: range) else { return nil }
        var box = found.upsideDown
        // Text recognition gives the same word a box 29 pixels high in one place and 42 in
        // another, and the stand-in is sized from the box. So the height is measured from
        // the letters themselves, and set to what a full line takes: from the bottom of a
        // hanging "g" to the top of a capital, whichever of those the word has.
        if let image = pixels.image {
            let height = CGFloat(image.height)
            let near = CGRect(x: box.minX, y: box.minY - box.height * 0.3, width: box.width, height: box.height * 1.6)
                .scaled(to: CGSize(width: image.width, height: image.height))
            if let letters = PictureMeasure.inkRows(in: near, of: image) {
                let word = text.string[range]
                let above = word.contains(where: { !lowLetters.contains($0) }) ? tallShare : lowShare
                let below = word.contains(where: hangingLetters.contains) ? hangShare : 0
                let size = (letters.upperBound - letters.lowerBound) / (above + below)
                let top = letters.lowerBound - (tallShare - above) * size
                box = CGRect(x: box.minX, y: top / height, width: box.width, height: (tallShare + hangShare) * size / height)
            }
        }
        // Taller only: the sides are set exactly when the stand-in is drawn.
        let grown = box.insetBy(dx: 0, dy: -box.height * verticalGrowth)
        return HiddenArea(grown, standIn: standIn, person: person)
    }

    /// Boxes around everything these levels hide in the picture, or nil when it cannot be read,
    /// which is not the same as finding nothing.
    static func find(_ levels: PrivacyLevel, in url: URL) async -> [HiddenArea]? {
        let started = Date()
        guard let lines = lines(in: url) else { return nil }
        let pixels = Pixels(url)
        var areas: [HiddenArea] = []
        if levels.contains(.details) { areas += details(in: lines, of: pixels) }
        if levels.contains(.people) { areas += await people(in: lines, of: pixels) }
        log.info("Read \(lines.count) lines, found \(areas.count) areas in \(Date().timeIntervalSince(started), format: .fixed(precision: 1)) s")
        return areas
    }

    private static func details(in lines: [Line], of pixels: Pixels) -> [HiddenArea] {
        var areas: [HiddenArea] = []
        var names: [HiddenArea] = []
        for text in lines {
            for match in PrivateText.matches(in: text.string, own: ownNames) {
                let standIn = PrivateText.standIn(for: String(text.string[match.range]), kind: match.kind)
                guard let area = area(around: match.range, in: text, of: pixels, standIn: standIn) else { continue }
                areas.append(area)
                if match.kind == .name { names.append(area) }
            }
        }
        return areas + avatars(beside: names, in: pixels)
    }

    /// Other people's names, each to be shown as "Person 1", "Person 2" and so on, the same
    /// person always with the same number.
    ///
    /// Who is a person comes from two places. The line beside a profile photo is nearly
    /// always that person's name, and needs nothing but the picture. Names in running text
    /// take a model that reads the words, which is used when the Mac has it ready.
    private static func people(in lines: [Line], of pixels: Pixels) async -> [HiddenArea] {
        // What the first level already hides, the user's own name included, is not a person.
        let people = (namesBesidePhotos(lines, in: pixels) + (await Namer.people(in: lines.map(\.string)) ?? []).map { [$0] })
            .map { names in names.filter { PrivateText.matches(in: $0, own: ownNames).isEmpty } }
        let areas = lines.flatMap { text in
            let known = PrivateText.matches(in: text.string, own: ownNames)
            return PrivateText.mentions(of: people, in: text.string)
                .filter { mention in !known.contains { $0.range.overlaps(mention.range) } }
                .compactMap { mention in
                    area(around: mention.range, in: text, of: pixels, standIn: PrivateText.standIn(forPerson: mention.person, original: String(text.string[mention.range])), person: true)
                }
        }
        return areas + avatars(beside: areas, in: pixels, person: true)
    }
}
