#if DEBUG
import AppKit
import SnaparioCore

/// What a debug build can be told to do through the environment, for scripted checks. Only
/// `SNAPARIO_CHECK` is used by `Tools/check.sh`. These are read where they apply:
///
/// - `SNAPARIO_DATA=<folder>` keeps the shelf somewhere else (`ShelfDisk`)
/// - `SNAPARIO_PROJECTS=<folder>` looks for projects somewhere else (`ProjectFolders`)
/// - `SNAPARIO_SMALL=1` treats every screen as small (`ShelfLayout`)
/// - `SNAPARIO_EARLIER=1` opens the shelf on Earlier (`ShelfView`)
/// - `SNAPARIO_HOVER=n` shows each row as if the pointer were on its nth item (`SetRow`)
/// - `SNAPARIO_PASTE_ANY=1` counts any read of the clipboard as a paste (`OwnClipboard`)
extension AppDelegate {
    func runScriptHooks(panel: ShelfPanel, capture: AreaCapture, menuBarTitle: @escaping () -> String) {
        let environment = ProcessInfo.processInfo.environment

        if SelfCheck.isOn {
            let check = SelfCheck(store: store, panel: panel, capture: capture, menuBarTitle: menuBarTitle)
            Task { await check.run() }
        }
        // SNAPARIO_DEMO=1 runs capture, repeat and notes end to end.
        if environment["SNAPARIO_DEMO"] != nil {
            capture.captureForTesting(NSRect(x: 900, y: 750, width: 600, height: 400))
            DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { capture.repeatLast() }
            DispatchQueue.main.asyncAfter(deadline: .now() + 5) { [self] in
                guard let after = store.items.last else { return }
                store.setMarkup(markers: [
                    Marker(x: 0.3, y: 0.35, note: "The gap under this header is too big"),
                    Marker(x: 0.82, y: 0.6, note: "Wrong colour on this button, should match the brand purple used elsewhere on the page"),
                ], hidden: [], for: after.id)
                store.togglePrivateDetails(in: after.id)
                MarkerEditor.open(store.item(after.id) ?? after, store: store)
            }
        }
        // SNAPARIO_HIDE=1 hides the private details in the newest item, and SNAPARIO_HIDE=<title or
        // file name> in the newest item with that title or file. With SNAPARIO_PEOPLE=1 it hides
        // other people's names instead.
        if let wanted = environment["SNAPARIO_HIDE"],
           let item = store.items.last(where: { wanted == "1" || $0.title == wanted || $0.url.lastPathComponent == wanted }) {
            store.togglePrivateDetails(in: item.id, people: environment["SNAPARIO_PEOPLE"] != nil)
        }
        // SNAPARIO_HITMAP=<file> shows the shelf and writes its hit map there.
        if let path = environment["SNAPARIO_HITMAP"] {
            panel.show()
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) {
                panel.writeHitMap(to: URL(fileURLWithPath: path))
            }
        }
        // SNAPARIO_CAPTURE="x,y,width,height" or "window" takes one capture at launch.
        if environment["SNAPARIO_CAPTURE"] == "window" {
            capture.captureFrontWindowForTesting()
        } else if let numbers = environment["SNAPARIO_CAPTURE"]?.split(separator: ",").compactMap({ Double($0) }), numbers.count == 4 {
            capture.captureForTesting(NSRect(x: numbers[0], y: numbers[1], width: numbers[2], height: numbers[3]))
        }
        // SNAPARIO_MENU=1 opens the icon's menu for a moment, and SNAPARIO_MENU=settings its
        // settings, for checking their looks.
        if let which = environment["SNAPARIO_MENU"] {
            DispatchQueue.main.asyncAfter(deadline: .now() + 1.5) { [self] in
                let whole = menu()
                let shown = which == "settings" ? settingsItem().submenu ?? whole : whole
                // The open menu holds the run loop, so the timer must run while it does.
                RunLoop.main.add(Timer(timeInterval: 2.5, target: shown, selector: #selector(NSMenu.cancelTracking), userInfo: nil, repeats: false), forMode: .common)
                shown.popUp(positioning: nil, at: NSPoint(x: 500, y: 900), in: nil)
            }
        }
        // SNAPARIO_RECORD="x,y,width,height,seconds,mode" sets up a recording of that area
        // at launch (see `recordForTesting`).
        if let numbers = environment["SNAPARIO_RECORD"]?.split(separator: ",").compactMap({ Double($0) }), numbers.count == 6 {
            capture.recordForTesting(NSRect(x: numbers[0], y: numbers[1], width: numbers[2], height: numbers[3]), seconds: numbers[4], mode: Int(numbers[5]))
        }
        // SNAPARIO_AGAIN=1 captures once more the place the newest item on the shelf shows, as
        // its hover button does. A capture taken at this launch is not on the shelf in time.
        if environment["SNAPARIO_AGAIN"] != nil {
            DispatchQueue.main.asyncAfter(deadline: .now() + 2.5) { [self] in
                if let newest = store.items.last { captureAgain(newest) }
            }
        }
    }
}
#endif
