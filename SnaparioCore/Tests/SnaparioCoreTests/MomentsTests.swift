import Testing
@testable import SnaparioCore

/// Samples that are the same picture share a letter.
@Test("Stills show each change once, and the end", arguments: [
    // Prevents: a still screen giving a pile of copies of one picture.
    ("aaaaaa", 8, [0, 5]),
    // Prevents: a change missed, or the same state shown twice.
    ("aabbbccc", 8, [0, 2, 5, 7]),
    // Prevents: a long recording flooding an agent, or losing its first or last moment.
    ("abcdefghij", 4, [0, 3, 6, 9]),
    // Prevents: a one-frame recording giving nothing, or the same frame twice.
    ("a", 8, [0]),
    ("", 8, []),
])
func stills(samples: String, most: Int, expected: [Int]) {
    let frames = Array(samples)
    #expect(Moments.worthShowing(count: frames.count, most: most) { frames[$0] != frames[$1] } == expected)
}
