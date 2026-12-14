import Foundation
import FoundationModels

/// What the on-device model is asked to return.
@Generable
nonisolated struct CaptureName {
    @Guide(description: "A short name for what the screenshot shows, 2 to 5 words, like a file name a person would pick. Name the app, site or document and the specific thing on screen. No file extension.")
    var name: String
}

/// The people the on-device model is asked to pick out of a picture's text.
@Generable
nonisolated struct PeopleFound {
    @Guide(description: "Every name or @handle of a real person in the text, copied exactly as written. Leave out companies, products, apps, places, job titles, buttons and menu items.")
    var names: [String]
}

/// Names screenshots with Apple's on-device model. Nothing leaves the Mac.
enum Namer {
    private static let maxLength = 60
    /// The model takes only so much text at once, so a picture's text goes to it in pieces
    /// of about this many characters.
    private nonisolated static let pieceLength = 1200

    /// The names of people in the lines of text read from a picture. Which words in running
    /// text are a person's name depends on what is around them, so the model decides. Nil
    /// when the model is not ready or could read none of it. The system's small name tagger
    /// is no stand-in: on a real capture it took "CUDA" for a person and missed every handle.
    nonisolated static func people(in lines: [String]) async -> [String]? {
        guard isReady else { return nil }
        var pieces: [String] = []
        for line in lines {
            if let last = pieces.last, last.count + line.count < pieceLength {
                pieces[pieces.count - 1] = last + "\n" + line
            } else {
                pieces.append(line)
            }
        }
        var names: [String] = []
        var failed = 0
        for piece in pieces {
            let session = LanguageModelSession(instructions: "You find the names of people in text read from a screenshot.")
            do {
                names += try await session.respond(to: "List the people named in this text:\n\n\(piece)", generating: PeopleFound.self).content.names
            } catch {
                failed += 1
            }
        }
        return failed == pieces.count && !pieces.isEmpty ? nil : names
    }

    nonisolated static var isReady: Bool { SystemLanguageModel.default.availability == .available }

    /// Returns nil when the model is not ready or gives no usable name.
    static func name(for url: URL, app: String?) async -> String? {
        guard isReady else { return nil }
        let session = LanguageModelSession(
            instructions: "You name screenshots so a person can tell them apart at a glance.")
        let request = app.map { "Name this screenshot. It was taken in \($0)." } ?? "Name this screenshot."
        do {
            if #available(macOS 27, *) {
                let response = try await session.respond(generating: CaptureName.self) {
                    request
                    Attachment(imageURL: url)
                }
                return fileSafe(response.content.name)
            }
            // Before macOS 27 the model takes no pictures, so it is told what this one says.
            guard let text = await Task.detached(priority: .utility, operation: { PrivateDetails.text(in: url) }).value, !text.isEmpty else { return nil }
            return fileSafe(try await session.respond(to: "\(request) It reads:\n\n\(text.prefix(2000))", generating: CaptureName.self).content.name)
        } catch {
            return nil
        }
    }

    /// Makes the name safe to use as a file name.
    static func fileSafe(_ raw: String) -> String? {
        let cleaned = raw
            .components(separatedBy: CharacterSet(charactersIn: "/:\\").union(.newlines).union(.controlCharacters))
            .joined(separator: " ")
            .split(separator: " ").joined(separator: " ")
            .trimmingCharacters(in: CharacterSet(charactersIn: ". "))
        let name = String(cleaned.prefix(maxLength)).trimmingCharacters(in: .whitespaces)
        return name.isEmpty ? nil : name
    }
}
