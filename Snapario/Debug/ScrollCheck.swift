#if DEBUG
import AppKit
@preconcurrency import ScreenCaptureKit
import SnaparioCore
import WebKit

/// Scrolls a made-up web page in a window under the desktop picture, where nobody sees it, and
/// checks that following it gives the whole page. `SNAPARIO_LOOK` is a folder to keep the pictures in.
/// With `SNAPARIO_SCROLL_PAGE=<address>` it scrolls that page instead, in flicks as a
/// hand does, for you to look at what comes of it.
extension SelfCheck {
    func checkScrolling() async {
        if let address = ProcessInfo.processInfo.environment["SNAPARIO_SCROLL_PAGE"].flatMap(URL.init(string:)) {
            guard ProcessInfo.processInfo.environment["SNAPARIO_SCROLL_ITSELF"] == nil else { return await scrollsItselfToTheEnd(of: address) }
            return await followsPage("own", at: address, through: Self.flicks, size: CGSize(width: 1728, height: 1040), seconds: 7.5)
        }
        await followsPage("page", Self.page(sidebar: false), through: Self.down)
        await followsPage("sidebar", Self.page(sidebar: true), through: Self.down)
        await followsPage("chat", Self.chat, through: Self.up)
        await longTakesThePlaceOfShort()
        await askedForKeepsWhatThereIs()
        await scrollsItselfToTheEnd()
    }

    /// Nobody touches it: the page scrolls to its end, and the whole of it is handed over.
    private func scrollsItselfToTheEnd(of address: URL? = nil) async {
        guard let page = await open(Self.page(sidebar: false), address: address, at: "scrollTo(0, 0)", size: CGSize(width: address == nil ? 820 : 1728, height: address == nil ? 640 : 1040)) else { return expect(false, "a page opens") }
        defer { page.window.orderOut(nil) }
        let web = page.web
        AutoScroll.pushForTesting = { web.evaluateJavaScript("scrollBy({ top: \($0), behavior: 'instant' }); 0", completionHandler: nil) }
        defer { AutoScroll.pushForTesting = nil }
        let shooter = ScreenShooter(), id = CGWindowID(page.window.windowNumber)
        shooter.lookUp()
        guard let shot = await shooter.shot(ofWindow: id), let end = try? await web.evaluateJavaScript("document.documentElement.scrollHeight - innerHeight") as? Double
        else { return expect(false, "the page can be captured") }
        var tall = 0
        let began = Date()
        let long = LongCapture(after: Capture(shot, area: CGRect(origin: CGPoint(x: -9000, y: 0), size: page.window.frame.size)), base: shot.image, asked: true,
                               source: { await shooter.recordingSource(ofWindow: id, known: true) }, onDone: {
            tall = $0.image.height
            if let folder = ProcessInfo.processInfo.environment["SNAPARIO_SCROLL_ITSELF"] { try? $0.png.write(to: URL(fileURLWithPath: folder).appending(path: "itself.png")) }
        })
        var isFull = false
        for _ in 0..<80 where tall == 0 {
            await pause(0.5)
            if long?.phase == .full { (isFull, _) = (true, long?.done()) }
        }
        long?.cancel()
        // A real page gets longer or shorter as it loads, so there it counts that its end was reached.
        let left = (try? await web.evaluateJavaScript("document.documentElement.scrollHeight - innerHeight - scrollY")) as? Double ?? 0
        expect(CGFloat(tall - shot.image.height) / shot.scale == end || address != nil && left < 2 || isFull, "it scrolls to \(isFull ? "the longest a picture gets" : "the end") by itself: \(CGFloat(tall - shot.image.height) / shot.scale) of \(end) points in \(String(format: "%.1f", Date().timeIntervalSince(began))) s, \(left) short of the end")
    }

    /// A scrolling screenshot that was asked for: nothing is on the shelf before its end, and only
    /// Cancel leaves nothing.
    private func askedForKeepsWhatThereIs() async {
        guard let page = await open(Self.page(sidebar: false), at: "scrollTo(0, 0)") else { return expect(false, "a page opens") }
        defer { page.window.orderOut(nil) }
        let shooter = ScreenShooter(), id = CGWindowID(page.window.windowNumber)
        shooter.lookUp()
        guard let shot = await shooter.shot(ofWindow: id) else { return expect(false, "the page can be captured") }
        let short = Capture(shot, area: CGRect(origin: CGPoint(x: -9000, y: 0), size: page.window.frame.size))
        for (name, scrolls, ends, wanted) in [
            ("ended before any scrolling", false, { $0.done() }, "short"), ("cancelled", false, { $0.cancel() }, "nothing"),
            ("left for something else", true, { $0.leaveOff() }, "long"),
        ] as [(String, Bool, (LongCapture) -> Void, String)] {
            var kept = "nothing"
            let long = LongCapture(after: short, base: shot.image, asked: true, source: { await shooter.recordingSource(ofWindow: id) },
                                   onDone: { kept = $0.image.height > shot.image.height ? "long" : "no longer" }, onShort: { kept = "short" })
            await pause(0.5)
            expect(long?.isBusy == true && kept == "nothing", "asked for, it is on from the start")
            if scrolls {
                _ = try? await page.web.evaluateJavaScript("{ let n = 0; const f = () => { scrollTo(0, ++n * 20); if (n < 30) requestAnimationFrame(f) }; f() } 0")
                await pause(1)
            }
            if let long { ends(long) }
            _ = await wait { kept == wanted }
            expect(kept == wanted && long?.isBusy == false, "\(name), it keeps \(kept)")
        }
    }

    /// From a screenshot on the shelf to the longer one in its place, and the other way out.
    private func longTakesThePlaceOfShort() async {
        store.onNewItem = nil
        let intake = CaptureIntake(store: store, panel: panel)
        for keeps in [true, false] {
            guard let page = await open(Self.page(sidebar: true), at: "scrollTo(0, 0)") else { return expect(false, "a page opens") }
            defer { page.window.orderOut(nil) }
            let shooter = ScreenShooter(), id = CGWindowID(page.window.windowNumber)
            shooter.lookUp()
            guard let shot = await shooter.shot(ofWindow: id) else { return expect(false, "the page can be captured") }
            // Off every screen, so nothing of it shows.
            var short = Capture(shot, area: CGRect(origin: CGPoint(x: -9000, y: 0), size: page.window.frame.size))
            short.release = Release(hand: .zero)
            let before = store.items.count, shortID = intake.keep(short)
            var longID: UUID?
            let long = LongCapture(after: short, base: shot.image, source: { await shooter.recordingSource(ofWindow: id) }, onDone: { made in
                var longer = short
                longer.image = made.image
                longer.longer = .init(png: made.png, replaces: shortID, small: made.small, place: made.place)
                longID = intake.keep(longer)
            })
            long?.scrollForTesting()
            await pause(0.4)
            _ = try? await page.web.evaluateJavaScript("{ let n = 0; const f = () => { scrollTo(0, ++n * 20); if (n < 75) requestAnimationFrame(f) }; f() } 0")
            await pause(1.8)
            expect(long?.isBusy == true && long?.preview != nil, "scrolling on after a screenshot starts a longer one")
            if keeps {
                long?.done()
                expect(await wait { longID != nil }, "Done hands it over")
                let item = longID.flatMap(store.item)
                expect(item?.pixelHeight == shot.image.height + Int(1500 * shot.scale), "it is as long as was scrolled: \(item?.pixelHeight ?? 0)")
                expect(shortID.flatMap(store.item) == nil && store.items.count == before + 1, "it takes the place of the short one")
                expect(NSPasteboard.shelf.pasteboardItems?.isEmpty == false, "it is copied")
                if let item, let found = PrivateDetails.text(in: item.url) { expect(found.contains("Part 9"), "all of it is read") }
            } else {
                long?.cancel()
                expect(long?.isBusy == false && shortID.flatMap(store.item) != nil && store.items.count == before + 1, "leaving it keeps the short one alone")
            }
        }
    }

    /// As a hand scrolls: a flick a second, fast at first and running out. `SNAPARIO_SCROLL_FLICK`
    /// says how far each goes, 1500 points if not. 6000 is as hard as a hand can.
    private static var flicks: String {
        let far = ProcessInfo.processInfo.environment["SNAPARIO_SCROLL_FLICK"] ?? "1500"
        return "const i = Math.floor(t), f = (1 - Math.exp(-(t - i) / 0.2)) / (1 - Math.exp(-5)); return Math.min(end, 9000, (Math.min(i, 7) + (i < 7 ? f : 0)) * \(far))"
    }

    /// How the page is scrolled, as a function of the seconds gone by.
    private static let down = "return Math.min(1, t / 2.6) ** 1.6 * 4200 - (t > 1.2 && t < 1.5 ? 180 * Math.sin((t - 1.2) / 0.3 * Math.PI) : 0)"
    private static let up = "return 6000 - Math.min(1, t / 2.4) ** 1.5 * 3000"

    /// The page in a window of its own, once it is drawn.
    private func open(_ html: String, address: URL? = nil, at start: String, size: CGSize = CGSize(width: 820, height: 640)) async -> (window: NSWindow, web: WKWebView)? {
        let window = NSWindow(contentRect: NSRect(x: 120, y: 120, width: size.width, height: size.height), styleMask: .borderless, backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        window.level = NSWindow.Level(Int(CGWindowLevelForKey(.desktopWindow)) - 1)
        window.ignoresMouseEvents = true
        // News pages play video, which nobody asked to hear.
        let config = WKWebViewConfiguration()
        config.mediaTypesRequiringUserActionForPlayback = .all
        let web = WKWebView(frame: NSRect(origin: .zero, size: size), configuration: config)
        // A window nobody sees is not drawn otherwise.
        let draws = NSSelectorFromString("_setWindowOcclusionDetectionEnabled:")
        if web.responds(to: draws) { typealias Set = @convention(c) (NSObject, Selector, Bool) -> Void
            unsafeBitCast(web.method(for: draws), to: Set.self)(web, draws, false) }
        window.contentView = web
        window.orderFrontRegardless()
        if let address { web.load(URLRequest(url: address)) } else { web.loadHTMLString(html, baseURL: nil) }
        await pause(address == nil ? 1.2 : 6)
        // A cookie question lies over the page and holds it still. You would have answered it.
        if address != nil { _ = try? await web.evaluateJavaScript(Self.withoutQuestions) }
        _ = try? await web.evaluateJavaScript(start + "; 0")
        await pause(1)
        return (window, web)
    }

    private static let withoutQuestions = """
        for (const e of document.querySelectorAll('body *')) { const s = getComputedStyle(e), r = e.getBoundingClientRect();
        if (s.position === 'fixed' && r.height > innerHeight * 0.1 && /cookie|piškot|consent|soglas/i.test(e.innerHTML + e.id + e.className)) e.remove() }
        for (const e of [document.documentElement, document.body]) { e.style.setProperty('overflow', 'visible', 'important'); e.style.setProperty('position', 'static', 'important') } 0
        """

    private func followsPage(_ name: String, _ html: String = "", at address: URL? = nil, through path: String, size: CGSize = CGSize(width: 820, height: 640), seconds: Double = 3) async {
        guard let (window, web) = await open(html, address: address, at: "end = document.documentElement.scrollHeight - innerHeight; path = t => { \(path) }; scrollTo(0, path(0))", size: size) else { return }
        defer { window.orderOut(nil) }
        let shooter = ScreenShooter(), id = CGWindowID(window.windowNumber)
        shooter.lookUp()
        guard let base = await shooter.shot(ofWindow: id), let source = await shooter.recordingSource(ofWindow: id),
              let reader = ScrollReader(base: base.image, scale: base.scale, area: CGRect(origin: CGPoint(x: -5000, y: 0), size: size))
        else { return expect(false, "\(name): the page can be captured") }
        let seen = Seen()
        reader.onUpdate = { seen.add($0) }
        do { try await reader.start(source) } catch { return expect(false, "\(name): the page can be followed: \(error)") }
        await pause(0.3)
        _ = try? await web.evaluateJavaScript("{ const b = performance.now(); const f = () => { const t = (performance.now() - b) / 1000; scrollTo(0, path(t)); if (t < \(seconds)) requestAnimationFrame(f) }; f() } 0")
        await pause(seconds + 0.2)
        let began = Date()
        let made = await reader.finish()
        reader.stop()
        let wanted = (try? await web.evaluateJavaScript("Math.abs(path(9) - path(0))")) as? Double ?? 0
        let grown = made.map { CGFloat($0.image.height - base.image.height) / base.scale } ?? -1
        expect(address != nil ? grown > 1000 : abs(grown - wanted) < 1, "\(name): it grew by \(grown) of \(wanted) points, in \(seen.count) updates, \(seen.lost) of them lost, \(String(format: "%.1f", Date().timeIntervalSince(began))) s to finish")
        if let folder = ProcessInfo.processInfo.environment["SNAPARIO_LOOK"], let made {
            try? made.png.write(to: URL(fileURLWithPath: folder).appendingPathComponent("scroll-\(name).png"))
        }
    }

    nonisolated private final class Seen: @unchecked Sendable {
        private let lock = NSLock()
        private(set) var count = 0, lost = 0
        func add(_ update: ScrollReader.Update) { lock.withLock { count += 1; if update.progress == .lost { lost += 1 } } }
    }

    private static let style = """
        <style>*{box-sizing:border-box}body{margin:0;font:16px/1.55 -apple-system;color:#222;background:#fff}
        header{position:sticky;top:0;height:56px;background:rgba(255,255,255,.82);backdrop-filter:blur(14px);border-bottom:1px solid #ddd;display:flex;align-items:center;padding:0 24px;font-weight:600;z-index:2}
        nav{position:fixed;top:56px;left:0;width:190px;bottom:0;border-right:1px solid #e5e5e5;padding:18px;color:#555}
        main{padding:24px 40px}main.side{margin-left:190px}
        .chat{position:fixed;right:24px;bottom:24px;width:54px;height:54px;border-radius:27px;background:#4b5bf0;box-shadow:0 6px 18px #0004}
        .late{height:220px;border-radius:12px;background:#eee;margin:16px 0}.late.in{background:linear-gradient(120deg,#f96,#96f)}
        td{border-top:1px solid #eee;padding:7px 14px}</style>
        """

    private static func page(sidebar: Bool) -> String {
        let words = "the harbour opens at six and boats leave when the tide allows so bring a coat and something warm to drink".split(separator: " ")
        let body = (0..<60).map { n in
            let text = (0..<38).map { words[($0 * (n + 3) + n * 7) % words.count] }.joined(separator: " ")
            let extra = n % 9 == 4 ? "<div class=late></div>" : n % 13 == 6 ? "<table>" + (0..<14).map { "<tr><td>Order</td><td>Paid</td><td>\(n * 100 + $0)</td></tr>" }.joined() + "</table>" : ""
            return "<h3>Part \(n)</h3><p>\(text).</p>\(extra)"
        }.joined()
        return style + "<header>Harbour notes</header>" + (sidebar ? "<nav>Start<br>Boats<br>Tides<br>Weather<br>People</nav>" : "<div class=chat></div>")
            + "<main class='\(sidebar ? "side" : "")'>\(body)</main>"
            + "<script>new IntersectionObserver((l,o)=>l.forEach(e=>e.isIntersecting&&setTimeout(()=>e.target.classList.add('in'),120)),{}).constructor;const o=new IntersectionObserver(l=>l.forEach(e=>e.isIntersecting&&setTimeout(()=>e.target.classList.add('in'),120)));document.querySelectorAll('.late').forEach(e=>o.observe(e))</script>"
    }

    private static var chat: String {
        let body = (0..<140).map { n in
            "<div style='margin:10px 0;text-align:\(n % 3 == 0 ? "right" : "left")'><span style='display:inline-block;max-width:60%;text-align:left;padding:9px 14px;border-radius:16px;background:\(n % 3 == 0 ? "#dcebff" : "#f0f0f2")'>Message \(n): \(["Sounds good", "Can you send me the address again, I lost it", "On my way", "See you at the harbour around seven then"][n % 4])</span></div>"
        }.joined()
        return style + "<header>Sam</header><main style='padding-bottom:80px'>\(body)</main><div style='position:fixed;left:0;right:0;bottom:0;height:64px;background:#fff;border-top:1px solid #ddd;padding:14px 24px;color:#999'>Write a message</div>"
    }
}
#endif
