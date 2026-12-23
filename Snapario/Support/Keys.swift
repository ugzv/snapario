/// The key codes of the keys that mean the same wherever Snapario reads them.
enum Key {
    static let escape: UInt16 = 53
    static let tab: UInt16 = 48
    static let space: UInt16 = 49
    static let backspace: UInt16 = 51
    static let up: UInt16 = 126
    static let down: UInt16 = 125
    /// Return and Enter.
    static let returns: Set<UInt16> = [36, 76]
}
