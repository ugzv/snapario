import AppKit
import SwiftUI

extension NSWindow {
    /// Leaves only what is drawn in the window: nothing behind it and no shadow of its own.
    func makeClear() {
        // Snapario is never the app in front, and a window of any other app shows no hints by itself.
        allowsToolTipsWhenApplicationIsInactive = true
        isOpaque = false
        backgroundColor = .clear
        hasShadow = false
    }

    /// Makes this a clear sheet that stays over everything, on every space and over apps in
    /// full screen, as the selection and the recording marks do.
    func makeOverlay(level: NSWindow.Level = .screenSaver) {
        makeClear()
        self.level = level
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        isReleasedWhenClosed = false
    }
}

extension NSHostingView {
    /// For content in a window that sizes and places itself. Letting the hosting view drive
    /// the window through layout constraints loops on a borderless window.
    func leaveWindowAlone() {
        sizingOptions = []
        safeAreaRegions = []
    }
}
