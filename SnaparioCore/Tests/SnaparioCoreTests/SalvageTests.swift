import Foundation
import Testing
@testable import SnaparioCore

/// Prevents one unreadable entry emptying the whole shelf, or a partly read list being taken
/// for a whole one and written over.
@Test("A saved list keeps what can be read and says when something could not", arguments: [
    (#"[{"x":0,"y":0,"note":"a","id":"6F1B1C1E-0000-0000-0000-000000000001"}]"#, 1, true),
    (#"[{"x":0,"y":0,"note":"a","id":"6F1B1C1E-0000-0000-0000-000000000001"},{"kind":"from a later version"}]"#, 1, false),
    (#"[]"#, 0, true),
    (#"[{"x":0,"y""#, 0, false),
])
func salvage(json: String, kept: Int, complete: Bool) {
    let read = [Marker].salvaged(from: Data(json.utf8))
    #expect(read.kept.count == kept)
    #expect(read.complete == complete)
}
