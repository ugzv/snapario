import CoreGraphics
import Testing
@testable import SnaparioCore

private struct AvatarCase: Sendable {
    var what: String
    var name: CGRect
    var belongs: Bool
}

/// An 80-pixel avatar at (100, 100), in pixels from the picture's top left.
private let avatar = CGRect(x: 100, y: 100, width: 80, height: 80)

private let avatarCases = [
    AvatarCase(what: "name right beside it", name: CGRect(x: 200, y: 105, width: 240, height: 30), belongs: true),
    AvatarCase(what: "handle on the second line beside it", name: CGRect(x: 200, y: 145, width: 200, height: 28), belongs: true),
    AvatarCase(what: "name under it, as on a profile page", name: CGRect(x: 90, y: 200, width: 220, height: 34), belongs: true),
    AvatarCase(what: "name far to the right", name: CGRect(x: 420, y: 110, width: 200, height: 30), belongs: false),
    AvatarCase(what: "name on the same row to its left, as in an account menu", name: CGRect(x: -260, y: 110, width: 90, height: 30), belongs: true),
    AvatarCase(what: "name far to its left", name: CGRect(x: -500, y: 110, width: 90, height: 30), belongs: false),
    AvatarCase(what: "name in the next row", name: CGRect(x: 200, y: 260, width: 200, height: 30), belongs: false),
]

/// Prevents a face that only happens to be in the picture from being wiped out, and the
/// profile picture beside a hidden name from staying visible.
@Test("A profile picture belongs to the name beside or under it", arguments: avatarCases)
private func avatarBelongsToName(_ example: AvatarCase) {
    #expect(avatar.isAvatar(of: example.name) == example.belongs, "\(example.what)")
}
