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

    /// The lines of text in a picture, or nil when it cannot be read.
    private static func lines(in url: URL) -> [VNRecognizedText]? {
        let request = VNRecognizeTextRequest()
        request.recognitionLevel = .accurate
        // Keys and addresses are not words; correction would change them.
        request.usesLanguageCorrection = false
        do {
            try VNImageRequestHandler(url: url).perform([request])
        } catch {
            log.error("Could not read text: \(error.localizedDescription, privacy: .public)")
            return nil
        }
        return (request.results ?? []).compactMap { $0.topCandidates(1).first }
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
        around range: Range<String.Index>, in text: VNRecognizedText, of pixels: Pixels, standIn: String, person: Bool? = nil
    ) -> HiddenArea? {
        // Vision measures from the bottom left; the shelf measures from the top left.
        guard let found = try? text.boundingBox(for: range)?.boundingBox else { return nil }
        var box = CGRect(x: found.minX, y: 1 - found.maxY, width: found.width, height: found.height)
        // Text recognition gives the same word a box 29 pixels high in one place and 42 in
        // another, and the stand-in is sized from the box. So the height is measured from
        // the letters themselves, and set to what a full line takes: from the bottom of a
        // hanging "g" to the top of a capital, whichever of those the word has.
        if let image = pixels.image {
            let height = CGFloat(image.height)
            let near = CGRect(x: box.minX * CGFloat(image.width), y: (box.minY - box.height * 0.3) * height, width: box.width * CGFloat(image.width), height: box.height * 1.6 * height)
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
        return HiddenArea(x: grown.minX, y: grown.minY, width: grown.width, height: grown.height, standIn: standIn, person: person)
    }

    /// Boxes around every private detail found in the picture, or nil when it cannot be
    /// read, which is not the same as finding nothing.
    static func find(in url: URL) -> [HiddenArea]? {
        let started = Date()
        guard let lines = lines(in: url) else { return nil }
        let pixels = Pixels(url)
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
        areas += avatars(beside: names, in: pixels)
        log.info("Read \(lines.count) lines, found \(areas.count) private details in \(Date().timeIntervalSince(started), format: .fixed(precision: 1)) s")
        return areas
    }

    /// Boxes around other people's names, each to be shown as "Person 1", "Person 2" and so
    /// on, the same person always with the same number.
    ///
    /// Who is a person comes from two places. The line beside a profile photo is nearly
    /// always that person's name, and needs nothing but the picture. Names in running text
    /// take a model that reads the words, which is used when the Mac has it ready.
    static func findPeople(in url: URL) async -> [HiddenArea]? {
        let started = Date()
        guard let lines = lines(in: url) else { return nil }
        let pixels = Pixels(url)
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
        log.info("Named \(people.count) people, found in \(areas.count) places, in \(Date().timeIntervalSince(started), format: .fixed(precision: 1)) s")
        return areas + avatars(beside: areas, in: pixels, person: true)
    }
}
