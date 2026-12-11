import Foundation
import Testing
@testable import SnaparioCore

private struct PrivateCase: Sendable, CustomTestStringConvertible {
    var text: String
    /// The parts that must be found, in order, and what each is.
    var hidden: [String]
    var kinds: [PrivateText.Kind] = []
    var testDescription: String { text }
}

private let longToken = String(repeating: "a1B2", count: PrivateText.secretLength / 4)

private let privateCases: [PrivateCase] = [
    // Prevents: an email address, key, card or phone number leaving the Mac in a picture.
    PrivateCase(text: "Signed in as ana.novak@example.com today", hidden: ["ana.novak@example.com"], kinds: [.email]),
    PrivateCase(text: "export KEY=sk-live-4f9a8b7c6d", hidden: ["sk-live-4f9a8b7c6d"], kinds: [.key]),
    PrivateCase(text: "token \(longToken) saved", hidden: [longToken], kinds: [.key]),
    PrivateCase(text: "Card 4242 4242 4242 4242 exp 12/29", hidden: ["4242 4242 4242 4242"], kinds: [.card]),
    PrivateCase(text: "IBAN SI56 1910 0000 0123 438", hidden: ["SI56 1910 0000 0123 438"], kinds: [.account]),
    PrivateCase(text: "Call +386 41 123 456 after lunch", hidden: ["+386 41 123 456"], kinds: [.phone]),
    PrivateCase(text: "Card 4242424242424242 on file", hidden: ["4242424242424242"], kinds: [.card]),
    // A misread digit breaks the checksum, but four groups of four is still a card.
    PrivateCase(text: "Card 4242 4242 4242 4243 exp 12/29", hidden: ["4242 4242 4242 4243"], kinds: [.card]),
    PrivateCase(text: "Server 203.0.113.42 is down", hidden: ["203.0.113.42"], kinds: [.ip]),
    PrivateCase(text: "password: hunter2!", hidden: ["hunter2!"], kinds: [.key]),
    PrivateCase(text: "API_KEY=\"q9w8e7r6\"", hidden: ["q9w8e7r6"], kinds: [.key]),
    PrivateCase(text: "Bearer eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.dBjftJeZ4CVP", hidden: ["eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0In0.dBjftJeZ4CVP"], kinds: [.key]),
    // Prevents: the user's own name leaving the Mac, in any of the forms it takes on screen.
    PrivateCase(text: "Ana Novak @AnaNovak · 20m", hidden: ["Ana Novak", "@AnaNovak"], kinds: [.name, .name]),
    PrivateCase(text: "NOVAK, Ana wrote to Aná Novak", hidden: ["NOVAK, Ana", "Aná Novak"], kinds: [.name, .name]),
    PrivateCase(text: "/Users/ananovak/Dev/app % git push", hidden: ["ananovak"], kinds: [.name]),
    PrivateCase(text: "Thanks, Novak. Hi Ana!", hidden: ["Novak", "Ana"], kinds: [.name, .name]),
    // Prevents: ordinary text being replaced, which would make the picture wrong.
    PrivateCase(text: "banana novakia analysis by Anabel and Novakova", hidden: []),
    PrivateCase(text: "Tracking 7300 1284 5591 0027 6 arrived", hidden: []),
    PrivateCase(text: "Listening on 127.0.0.1:3000 and 192.168.1.20, bound to 0.0.0.0", hidden: []),
    PrivateCase(text: "Chrome 131.0.6778.86 on build 10.15.7.300", hidden: []),
    PrivateCase(text: "Password must be 8 characters. Token: expired", hidden: []),
    PrivateCase(text: "The gap under this header is too big", hidden: []),
    PrivateCase(text: "commit 72604cb on macOS 27.2.1, 1200 × 800 px", hidden: []),
    PrivateCase(text: "9 Dec 2026 at 10:59", hidden: []),
]

@Test("Private details are found, ordinary text is left alone", arguments: privateCases)
private func privateText(_ example: PrivateCase) {
    let matches = PrivateText.matches(in: example.text, own: PrivateText.ownNames(fullName: "Ana Novak", userName: "ananovak"))
    #expect(matches.map { String(example.text[$0.range]) } == example.hidden)
    #expect(matches.map(\.kind) == example.kinds)
    // Prevents: the stand-in shown in place of a detail leaking part of that detail.
    for match in matches {
        let original = String(example.text[match.range])
        let standIn = PrivateText.standIn(for: original, kind: match.kind)
        #expect(standIn != original)
        #expect(!standIn.contains { $0.isNumber && $0 != "0" })
    }
}

/// Prevents a name the model returned from being hidden inside a longer word, one person
/// getting two numbers, and a short name splitting a longer one that contains it.
@Test func peopleAreNumberedAndFoundAsWholeNames() {
    // A person is everything they go by. The third list shares a name with the first.
    let people = [["Eelco Wiersma", "@eelcodotdev"], ["@chetaslua"], ["eelco wiersma", "Eelco"], ["Al"], ["Dana"]]
    let text = "Chetaslua @chetaslua replied to Eelco Wiersma (@eelcodotdev). Eelco agreed; Eelcoland did not. Also Al and Dana."
    let found = PrivateText.mentions(of: people, in: text)
    #expect(found.map { String(text[$0.range]) } == ["Chetaslua", "@chetaslua", "Eelco Wiersma", "@eelcodotdev", "Eelco", "Dana"])
    #expect(found.map(\.person) == [2, 2, 1, 1, 1, 3])
    #expect(found.map { PrivateText.standIn(forPerson: $0.person, original: String(text[$0.range])) } == ["Person 2", "@person2", "Person 1", "@person1", "Person 1", "Person 3"])
}

private struct NameLineCase: Sendable {
    var line: String
    var names: [String]
}

private let nameLineCases = [
    NameLineCase(line: "Geoffrey", names: ["Geoffrey"]),
    NameLineCase(line: "Eelco Wiersma", names: ["Eelco Wiersma"]),
    NameLineCase(line: "Chetaslua @chetaslua · 20m", names: ["Chetaslua", "@chetaslua"]),
    NameLineCase(line: "@dhaniyaluu", names: ["@dhaniyaluu"]),
    // A verified badge is often read as a stray letter.
    NameLineCase(line: "Dhaniyalu O", names: ["Dhaniyalu"]),
    NameLineCase(line: "Emilio A. Acosta 3h", names: ["Emilio A. Acosta"]),
    // The line beside a photo is often what the person did or said, not who they are.
    NameLineCase(line: "Created transaction #42317", names: []),
    NameLineCase(line: "Sure, sounds good", names: []),
    NameLineCase(line: "Recent activity", names: []),
    NameLineCase(line: "4 hours ago", names: []),
    NameLineCase(line: "Kokoro Lab, LLC", names: []),
]

/// Prevents a line of ordinary text beside a photo from being taken for a person's name
/// and replaced all over the picture, and a real name line from being passed over.
@Test("Only a line that reads as a name gives a name", arguments: nameLineCases)
private func nameLines(_ example: NameLineCase) {
    #expect(PrivateText.leadingNames(in: example.line) == example.names)
}
