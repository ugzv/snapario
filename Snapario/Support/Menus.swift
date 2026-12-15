import AppKit
import SnaparioCore

/// Runs a closure when its menu item is picked.
private final class MenuAction: NSObject {
    private let handler: () -> Void
    init(_ handler: @escaping () -> Void) { self.handler = handler }
    @objc func run() { handler() }
}

extension NSMenuItem {
    /// Gives the item a symbol and has it drawn: macOS 27 hides a menu item's image unless the
    /// item asks for it.
    func show(symbol: String, tint: NSColor? = nil) {
        image = NSImage(systemSymbolName: symbol, accessibilityDescription: nil)
        if let tint { image = image?.withSymbolConfiguration(.init(paletteColors: [tint, .labelColor])) }
        if #available(macOS 27, *) { preferredImageVisibility = .visible }
    }
}

/// A menu item that runs a closure. `isOn` ticks it, for a switch. `tint` colours its
/// symbol, `subtitle` says in a second line what the title cannot, and an item that is not
/// `enabled` is shown greyed.
func actionItem(
    _ title: String, symbol: String? = nil, shortcut: Shortcut? = nil, isOn: Bool = false,
    tint: NSColor? = nil, subtitle: String? = nil, enabled: Bool = true, handler: @escaping () -> Void
) -> NSMenuItem {
    let action = MenuAction(handler)
    let item = NSMenuItem(title: title, action: #selector(MenuAction.run), keyEquivalent: shortcut?.key ?? "")
    item.keyEquivalentModifierMask = shortcut?.flags ?? []
    item.state = isOn ? .on : .off
    item.target = action
    // A menu item holds its target weakly, so keep the action alive here.
    item.representedObject = action
    if let symbol { item.show(symbol: symbol, tint: tint) }
    item.subtitle = subtitle
    item.isEnabled = enabled
    return item
}
