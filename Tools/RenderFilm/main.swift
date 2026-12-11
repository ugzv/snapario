import AppKit
import AVFoundation
import Metal
import QuartzCore

// Renders the film on the website: a capture made, flown onto the shelf and dragged into a coding
// agent. It is built of layers and rendered offscreen, and the flight is the app's own
// `FlightCard`, so the film moves as the app does. Needs the shelf's picture, site/assets/shelf.png.
//
//     swiftc -O -swift-version 5 Snapario/Shelf/FlightCard.swift Tools/RenderFilm/main.swift -o /tmp/film && /tmp/film
//
// Writes site/assets/demo.mp4 and demo-poster.jpg. Positions are written from the top left and
// turned over by `at`.

let W: CGFloat = 1120, H: CGFloat = 700, zoom: CGFloat = 1.5
let length = 10.0, fps = 60
let repo = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
let assets = repo.appendingPathComponent("site/assets")
let shelfShot = assets.appendingPathComponent("shelf.png").path
let srgb = CGColorSpace(name: CGColorSpace.sRGB)!
let persimmon = NSColor(srgbRed: 1.0, green: 0.33, blue: 0.14, alpha: 1)

func rgb(_ hex: Int, _ a: CGFloat = 1) -> NSColor { NSColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255, blue: CGFloat(hex & 255) / 255, alpha: a) }
func at(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat) -> CGRect { CGRect(x: x, y: H - y - h, width: w, height: h) }
func picture(_ w: CGFloat, _ h: CGFloat, _ draw: (CGContext) -> Void) -> CGImage {
    let c = CGContext(data: nil, width: Int(w * 2), height: Int(h * 2), bitsPerComponent: 8, bytesPerRow: 0, space: srgb, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    c.scaleBy(x: 2, y: 2)
    NSGraphicsContext.current = NSGraphicsContext(cgContext: c, flipped: false)
    draw(c)
    return c.makeImage()!
}
func round(_ r: CGRect, _ radius: CGFloat, _ color: NSColor) { color.setFill(); NSBezierPath(roundedRect: r, xRadius: radius, yRadius: radius).fill() }
func say(_ s: String, _ p: CGPoint, _ size: CGFloat, _ color: NSColor, _ weight: NSFont.Weight = .regular, mono: Bool = false) {
    let font = mono ? NSFont.monospacedSystemFont(ofSize: size, weight: weight) : NSFont.systemFont(ofSize: size, weight: weight)
    (s as NSString).draw(at: p, withAttributes: [.font: font, .foregroundColor: color])
}
func say(_ s: String, _ x: CGFloat, _ y: CGFloat, _ size: CGFloat, _ color: NSColor, _ weight: NSFont.Weight = .regular) {
    say(s, CGPoint(x: x, y: y), size, color, weight)
}
func load(_ path: String) -> CGImage { NSImage(contentsOfFile: path)!.cgImage(forProposedRect: nil, context: nil, hints: nil)! }
func fill(_ x: CGFloat, _ y: CGFloat, _ w: CGFloat, _ h: CGFloat, _ color: NSColor, _ radius: CGFloat = 0) { round(CGRect(x: x, y: y, width: w, height: h), radius, color) }
func layer(_ frame: CGRect, _ image: CGImage? = nil, radius: CGFloat = 0, shadow: CGFloat = 0) -> CALayer {
    let l = CALayer()
    l.frame = frame
    l.contents = image
    l.cornerRadius = radius
    l.cornerCurve = .continuous
    l.minificationFilter = .trilinear
    if image != nil, radius > 0, shadow == 0 { l.masksToBounds = true }
    if shadow > 0 { l.shadowOpacity = 0.26; l.shadowRadius = shadow; l.shadowOffset = CGSize(width: 0, height: -shadow * 0.55) }
    return l
}
/// A picture with round corners and a shadow under it.
func card(_ frame: CGRect, _ image: CGImage, radius: CGFloat, shadow: CGFloat) -> CALayer {
    let outer = layer(frame, shadow: shadow)
    outer.shadowPath = CGPath(roundedRect: CGRect(origin: .zero, size: frame.size), cornerWidth: radius, cornerHeight: radius, transform: nil)
    outer.addSublayer(layer(CGRect(origin: .zero, size: frame.size), image, radius: radius))
    return outer
}

let T0 = 100.0
/// Values of one key path at moments of the film, holding before the first and after the last.
func move(_ l: CALayer, _ key: String, _ steps: [(Double, Any)], ease: CAMediaTimingFunctionName = .easeInEaseOut) {
    let a = CAKeyframeAnimation(keyPath: key)
    a.values = [steps[0].1] + steps.map(\.1) + [steps.last!.1]
    a.keyTimes = ([0.0] + steps.map(\.0) + [length]).map { NSNumber(value: $0 / length) }
    a.timingFunctions = (0..<a.values!.count - 1).map { _ in CAMediaTimingFunction(name: ease) }
    a.beginTime = T0
    a.duration = length
    a.fillMode = .both
    a.isRemovedOnCompletion = false
    l.add(a, forKey: key)
}
func point(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: x, y: H - y) }

// MARK: The scene

let root = CALayer()
root.frame = CGRect(x: 0, y: 0, width: W, height: H)
root.anchorPoint = .zero
root.position = .zero
root.transform = CATransform3DMakeScale(zoom, zoom, 1)
let stage = CALayer()
stage.frame = CGRect(x: 0, y: 0, width: W, height: H)
root.addSublayer(stage)

let wallpaper = picture(W, H) { _ in
    NSGradient(starting: rgb(0xCCD4E0), ending: rgb(0x8F9CB2))!.draw(in: CGRect(x: 0, y: 0, width: W, height: H), angle: -60)
}
stage.addSublayer(layer(CGRect(x: 0, y: 0, width: W, height: H), wallpaper))

let glyphImage = load(repo.appendingPathComponent("Snapario/Assets.xcassets/Glyph.imageset/glyph@2x.png").path)
let bar = picture(W, 28) { c in
    rgb(0xFFFFFF, 0.55).setFill(); CGRect(x: 0, y: 0, width: W, height: 28).fill()
    var x: CGFloat = 20
    for (s, w) in [("Safari", NSFont.Weight.bold), ("File", .regular), ("Edit", .regular), ("View", .regular), ("History", .regular), ("Window", .regular)] {
        say(s, CGPoint(x: x, y: 6), 13, rgb(0x1D1D1F), w); x += CGFloat(s.count) * 7.4 + 22
    }
    c.draw(glyphImage, in: CGRect(x: W - 114, y: 6, width: 16, height: 16))
    say("Thu 9:41", CGPoint(x: W - 74, y: 6), 13, rgb(0x1D1D1F), .medium)
}
stage.addSublayer(layer(at(0, 0, W, 28), bar))

// The browser, with the made-up page that gets captured.
let page: CGImage = {
    picture(1280, 800) { _ in
        let w: CGFloat = 1280, h: CGFloat = 800
        fill(0, 0, w, h, rgb(0xFFFFFF)); fill(0, 0, 240, h, rgb(0xF5F5F7))
        fill(28, h - 60, 24, 24, rgb(0x5B4BDB), 7); say("Acme", 62, h - 58, 17, rgb(0x1D1D1F), .bold)
        for (i, s) in ["Overview", "Projects", "Members", "Billing", "Settings"].enumerated() {
            let y = h - 120 - CGFloat(i) * 40
            if s == "Billing" { fill(16, y - 7, 208, 32, rgb(0xE7E5FB), 8) }
            say(s, 30, y, 15, s == "Billing" ? rgb(0x3B2FB0) : rgb(0x55555B), s == "Billing" ? .semibold : .regular)
        }
        say("Billing", 290, h - 90, 34, rgb(0x1D1D1F), .bold)
        say("Manage your plan and download past invoices.", 290, h - 118, 15, rgb(0x86868B))
        fill(290, h - 250, 930, 96, rgb(0xF7F7FA), 14)
        say("Team plan", 316, h - 192, 18, rgb(0x1D1D1F), .semibold)
        say("€ 240 a month · 12 seats · renews 1 January", 316, h - 220, 14, rgb(0x6E6E73))
        fill(1060, h - 222, 134, 38, rgb(0x0A84FF), 9); say("Upgrade plan", 1080, h - 212, 14, .white, .semibold)
        say("Invoices", 290, h - 300, 19, rgb(0x1D1D1F), .semibold)
        for (i, row) in [("November 2026", "€ 240.00"), ("October 2026", "€ 240.00"), ("September 2026", "€ 180.00"), ("August 2026", "€ 180.00")].enumerated() {
            let y = h - 356 - CGFloat(i) * 58
            fill(290, y - 14, 930, 46, rgb(0xF7F7FA), 10)
            say(row.0, 312, y, 14, rgb(0x1D1D1F)); say(row.1, i == 1 ? 1012 : 1040, y, 14, rgb(0x1D1D1F)); say("Download", 1130, y, 14, rgb(0x0A84FF))
        }
        say("Billing contact: name.surname@example.com", 290, 90, 14, rgb(0x6E6E73))
    }
}()
let pageW: CGFloat = 672, pageH = pageW * 800 / 1280
let browser = at(40, 70, pageW, pageH + 38)
let chrome = picture(pageW, pageH + 38) { c in
    rgb(0xF2F2F4).setFill(); CGRect(x: 0, y: 0, width: pageW, height: pageH + 38).fill()
    for (i, color) in [0xFF5F57, 0xFEBC2E, 0x28C840].enumerated() { round(CGRect(x: 16 + CGFloat(i) * 20, y: pageH + 13, width: 12, height: 12), 6, rgb(color)) }
    round(CGRect(x: pageW / 2 - 150, y: pageH + 7, width: 300, height: 24), 7, rgb(0xE4E4E8))
    say("localhost:5173/settings/billing", CGPoint(x: pageW / 2 - 88, y: pageH + 12), 11.5, rgb(0x55555B))
    c.draw(page, in: CGRect(x: 0, y: 0, width: pageW, height: pageH))
}
stage.addSublayer(card(browser, chrome, radius: 12, shadow: 28))
let region = CGRect(x: browser.minX, y: browser.minY, width: pageW, height: pageH)

// The selection: the screen dims, and a clear box is dragged over the page.
let dim = CAShapeLayer()
dim.frame = stage.bounds
dim.fillColor = rgb(0x000000, 0.32).cgColor
dim.fillRule = .evenOdd
dim.opacity = 0
stage.addSublayer(dim)
let edge = CAShapeLayer()
edge.frame = stage.bounds
edge.fillColor = nil
edge.strokeColor = NSColor.white.cgColor
edge.lineWidth = 1.5
edge.opacity = 0
stage.addSublayer(edge)
let topLeft = CGPoint(x: region.minX, y: region.maxY)
func box(_ corner: CGPoint) -> CGRect { CGRect(x: topLeft.x, y: corner.y, width: max(corner.x - topLeft.x, 0.5), height: max(topLeft.y - corner.y, 0.5)) }
func holed(_ corner: CGPoint) -> CGPath { let p = CGMutablePath(); p.addRect(stage.bounds); p.addRect(box(corner)); return p }
let startCorner = CGPoint(x: topLeft.x + 1, y: topLeft.y - 1), endCorner = CGPoint(x: region.maxX, y: region.minY)
let dragFrom = 0.9, dragTo = 1.75, release = 1.95
move(dim, "path", [(dragFrom, holed(startCorner)), (dragTo, holed(endCorner))])
move(edge, "path", [(dragFrom, CGPath(rect: box(startCorner), transform: nil)), (dragTo, CGPath(rect: box(endCorner), transform: nil))])
move(dim, "opacity", [(0.55, 0), (0.7, 1), (release - 0.01, 1), (release, 0)])
move(edge, "opacity", [(dragFrom - 0.01, 0), (dragFrom, 1), (release - 0.01, 1), (release, 0)])

// The keys that start it.
let keys = picture(96, 46) { _ in
    for (i, s) in ["⌘", "3"].enumerated() {
        round(CGRect(x: CGFloat(i) * 50, y: 0, width: 46, height: 46), 11, rgb(0x141414, 0.88))
        say(s, CGPoint(x: CGFloat(i) * 50 + (i == 0 ? 12 : 15.5), y: 10), 22, .white, .medium)
    }
}
let keyLayer = layer(at(W / 2 - 150, H - 92, 96, 46), keys, shadow: 10)
stage.addSublayer(keyLayer)
move(keyLayer, "opacity", [(0.25, 0), (0.4, 1), (release, 1), (release + 0.25, 0)])
move(keyLayer, "transform.scale", [(0.25, 0.8), (0.42, 1), (0.55, 0.92), (0.68, 1)])

// The shelf, which opens by itself, its first slot waiting.
let shot = load(shelfShot)
let slot = CGRect(x: 15, y: 103, width: 124.5, height: 78.5)
let shelfImage = picture(328, 396) { c in
    c.draw(shot, in: CGRect(x: 0, y: 0, width: 328, height: 396))
    // The row's own colour, over the capture that has not arrived yet.
    var pixel = [UInt8](repeating: 0, count: 4)
    let one = CGContext(data: &pixel, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4, space: srgb, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
    one.draw(shot, in: CGRect(x: -28, y: -CGFloat(shot.height - 196), width: CGFloat(shot.width), height: CGFloat(shot.height)))
    round(CGRect(x: slot.minX, y: 396 - slot.maxY, width: slot.width, height: slot.height), 8,
          NSColor(srgbRed: CGFloat(pixel[0]) / 255, green: CGFloat(pixel[1]) / 255, blue: CGFloat(pixel[2]) / 255, alpha: 1))
}
let shelfFrame = at(752, 70, 328, 396)
let shelf = card(shelfFrame, shelfImage, radius: 22, shadow: 30)
stage.addSublayer(shelf)
move(shelf, "opacity", [(release, 0), (release + 0.2, 1)])
move(shelf, "position.y", [(release, shelf.position.y - 10), (release + 0.24, shelf.position.y)], ease: .easeOut)

// Where the capture lands in it.
let cell = CGRect(x: shelfFrame.minX + 16, y: shelfFrame.maxY - 104 - 76.5, width: 122.5, height: 76.5)

// The card lives in a layer of its own, above everything it flies over.
let air = CALayer()
air.frame = stage.bounds
stage.addSublayer(air)
let used = picture(52, 18) { _ in
    round(CGRect(x: 0, y: 0, width: 52, height: 18), 9, rgb(0x141414, 0.72))
    say("✓ Used", CGPoint(x: 8, y: 2.5), 10.5, .white, .semibold)
}
let usedLayer = layer(CGRect(x: cell.maxX - 55, y: cell.maxY - 21, width: 52, height: 18), used)
stage.addSublayer(usedLayer)
let drop = 5.15
move(usedLayer, "opacity", [(drop, 0), (drop + 0.2, 1)])

// Claude Code, where it is dropped.
let terminal = CGSize(width: 640, height: 150)
let prompt = picture(terminal.width, terminal.height) { _ in
    round(CGRect(origin: .zero, size: terminal), 14, rgb(0x1B1A19))
    say("✳ Claude Code", CGPoint(x: 20, y: 118), 13, rgb(0xE8E4DF), .semibold, mono: true)
    say("~/Dev/acme-web", CGPoint(x: 150, y: 118), 13, rgb(0x8A857F), mono: true)
    let field = NSBezierPath(roundedRect: CGRect(x: 14, y: 52, width: 612, height: 52), xRadius: 9, yRadius: 9)
    rgb(0x4A4540).setStroke(); field.lineWidth = 1; field.stroke()
    say("❯", CGPoint(x: 28, y: 68), 15, persimmon, .bold, mono: true)
}
let panelFrame = at(70, 510, terminal.width, terminal.height)
let panel = card(panelFrame, prompt, radius: 14, shadow: 26)
stage.insertSublayer(panel, below: air)
move(panel, "opacity", [(3.55, 0), (3.8, 1)])
move(panel, "position.y", [(3.55, panel.position.y - 24), (3.9, panel.position.y)], ease: .easeOut)
func words(_ s: String, _ color: NSColor, width: CGFloat) -> CGImage {
    picture(width, 22) { _ in say(s, CGPoint(x: 0, y: 2), 14, color, mono: true) }
}
let chipLayer = layer(CGRect(x: 46, y: 66, width: 86, height: 24), picture(86, 24) { _ in
    round(CGRect(x: 0, y: 0, width: 86, height: 24), 6, rgb(0x3A2A22))
    say("Image #1", CGPoint(x: 10, y: 4), 13, rgb(0xFFB59A), .medium, mono: true)
})
panel.sublayers![0].addSublayer(chipLayer)
move(chipLayer, "opacity", [(drop - 0.01, 0), (drop, 1)])
move(chipLayer, "transform.scale", [(drop, 1.25), (drop + 0.2, 1)])
let asked = "make this button our brand purple"
let askedWidth: CGFloat = 300
let typed = layer(CGRect(x: 142, y: 67, width: askedWidth, height: 22), words(asked, rgb(0xF4F0EB), width: askedWidth))
panel.sublayers![0].addSublayer(typed)
let reveal = CALayer()
reveal.backgroundColor = NSColor.black.cgColor
reveal.anchorPoint = .zero
reveal.frame = CGRect(x: 0, y: 0, width: 0, height: 22)
typed.mask = reveal
// A letter at a time.
let typeFrom = drop + 0.3, typeFor = 1.35
let glyph = ("m" as NSString).size(withAttributes: [.font: NSFont.monospacedSystemFont(ofSize: 14, weight: .regular)]).width
move(reveal, "bounds.size.width", (0...asked.count).map { (typeFrom + typeFor * Double($0) / Double(asked.count), CGFloat($0) * glyph) }, ease: .linear)
let answer = layer(CGRect(x: 20, y: 18, width: 600, height: 22), words("⏺ Done. Billing.tsx now uses the brand purple.", rgb(0x9FD6A4), width: 600))
panel.sublayers![0].addSublayer(answer)
move(answer, "opacity", [(typeFrom + typeFor + 0.45, 0), (typeFrom + typeFor + 0.65, 1)])

// What is being dragged out.
let ghost = card(CGRect(x: 0, y: 0, width: 122.5, height: 76.5), page, radius: 7, shadow: 14)
ghost.position = CGPoint(x: cell.midX, y: cell.midY)
stage.addSublayer(ghost)
let chipSpot = CGPoint(x: panelFrame.minX + 89, y: panelFrame.minY + 78)
let grab = 4.25
move(ghost, "opacity", [(grab - 0.01, 0), (grab, 0.95), (drop - 0.08, 0.95), (drop, 0)])
move(ghost, "position", [(grab, CGPoint(x: cell.midX, y: cell.midY)), (drop, chipSpot)])
move(ghost, "transform.scale", [(grab, 1), (drop - 0.2, 0.9), (drop, 0.45)])

// The pointer: a cross while picking, then an arrow.
let cross = picture(30, 30) { c in
    for (color, width) in [(NSColor.black.withAlphaComponent(0.55), 3.4), (NSColor.white, 1.6)] {
        c.setStrokeColor(color.cgColor); c.setLineWidth(width); c.setLineCap(.round)
        for (a, b) in [((15.0, 3.0), (15.0, 12.0)), ((15, 18), (15, 27)), ((3, 15), (12, 15)), ((18, 15), (27, 15))] {
            c.move(to: CGPoint(x: a.0, y: a.1)); c.addLine(to: CGPoint(x: b.0, y: b.1))
        }
        c.strokePath()
    }
}
let arrow = picture(22, 30) { c in
    let p = CGMutablePath()
    p.addLines(between: [CGPoint(x: 3, y: 28), CGPoint(x: 3, y: 7), CGPoint(x: 8, y: 12), CGPoint(x: 11.5, y: 4), CGPoint(x: 15, y: 5.5), CGPoint(x: 11.6, y: 13), CGPoint(x: 18.5, y: 13)])
    p.closeSubpath()
    c.setShadow(offset: CGSize(width: 0, height: -2), blur: 4, color: CGColor(gray: 0, alpha: 0.35))
    c.addPath(p); c.setFillColor(NSColor.black.cgColor); c.fillPath()
    c.addPath(p); c.setStrokeColor(NSColor.white.cgColor); c.setLineWidth(1.6); c.strokePath()
}
let crossLayer = layer(CGRect(x: 0, y: 0, width: 30, height: 30), cross)
let arrowLayer = layer(CGRect(x: 0, y: 0, width: 22, height: 30), arrow)
stage.addSublayer(crossLayer)
stage.addSublayer(arrowLayer)
move(crossLayer, "position", [(0.55, CGPoint(x: topLeft.x + 120, y: topLeft.y - 90)), (dragFrom - 0.05, startCorner), (dragFrom, startCorner), (dragTo, endCorner)])
move(crossLayer, "opacity", [(0.5, 0), (0.62, 1), (release - 0.01, 1), (release, 0)])
let rest = point(700, 560)
move(arrowLayer, "position", [(release, endCorner), (3.0, rest), (3.65, rest), (grab - 0.05, CGPoint(x: cell.midX + 6, y: cell.midY - 12)), (grab, CGPoint(x: cell.midX + 6, y: cell.midY - 12)), (drop, CGPoint(x: chipSpot.x + 6, y: chipSpot.y - 12)), (drop + 0.7, point(640, 640))])
move(arrowLayer, "opacity", [(release - 0.01, 0), (release, 1)])

// The shutter.
let flash = layer(region)
flash.backgroundColor = NSColor.white.cgColor
flash.opacity = 0
air.addSublayer(flash)
move(flash, "opacity", [(release - 0.01, 0), (release, 0.6), (release + 0.35, 0)], ease: .easeOut)

// So the loop has no jump: everything gives way to the opening picture at the end.
let cover = CALayer()
cover.frame = stage.bounds
cover.opacity = 0
cover.addSublayer(layer(CGRect(x: 0, y: 0, width: W, height: H), wallpaper))
cover.addSublayer(layer(at(0, 0, W, 28), bar))
cover.addSublayer(card(browser, chrome, radius: 12, shadow: 28))
stage.addSublayer(cover)
move(cover, "opacity", [(length - 0.5, 0), (length - 0.05, 1)])

// MARK: Rendering

let device = MTLCreateSystemDefaultDevice()!
let queue = device.makeCommandQueue()!
let pw = Int(W * zoom), ph = Int(H * zoom)
let description = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .bgra8Unorm, width: pw, height: ph, mipmapped: false)
description.usage = [.renderTarget, .shaderRead]
description.storageMode = .shared
let texture = device.makeTexture(descriptor: description)!
let renderer = CARenderer(mtlTexture: texture, options: [kCARendererColorSpace: srgb, kCARendererMetalCommandQueue: queue])
renderer.layer = root
renderer.bounds = CGRect(x: 0, y: 0, width: pw, height: ph)
stage.speed = 0
stage.timeOffset = T0
CATransaction.flush()

let movie = assets.appendingPathComponent("demo.mp4")
try? FileManager.default.removeItem(at: movie)
let writer = try! AVAssetWriter(outputURL: movie, fileType: .mp4)
writer.shouldOptimizeForNetworkUse = true
let input = AVAssetWriterInput(mediaType: .video, outputSettings: [
    AVVideoCodecKey: AVVideoCodecType.h264, AVVideoWidthKey: pw, AVVideoHeightKey: ph,
    AVVideoColorPropertiesKey: [AVVideoColorPrimariesKey: AVVideoColorPrimaries_ITU_R_709_2, AVVideoTransferFunctionKey: AVVideoTransferFunction_ITU_R_709_2, AVVideoYCbCrMatrixKey: AVVideoYCbCrMatrix_ITU_R_709_2],
    AVVideoCompressionPropertiesKey: [AVVideoAverageBitRateKey: 2_600_000, AVVideoProfileLevelKey: AVVideoProfileLevelH264HighAutoLevel, AVVideoMaxKeyFrameIntervalKey: 120],
])
let adaptor = AVAssetWriterInputPixelBufferAdaptor(assetWriterInput: input, sourcePixelBufferAttributes: [
    kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_32BGRA, kCVPixelBufferWidthKey as String: pw, kCVPixelBufferHeightKey as String: ph])
writer.add(input)
writer.startWriting()
writer.startSession(atSourceTime: .zero)

var flight: FlightCard?
var flying = false, landed = false, landsAt = 0.0
let lifted = release, takesOff = release + FlightCard.liftTime
var rows = [UInt8](repeating: 0, count: pw * ph * 4)
for frame in 0..<Int(length * Double(fps)) {
    let t = Double(frame) / Double(fps)
    stage.timeOffset = T0 + t
    // The app's own card, called at the moments the app would.
    if flight == nil, t >= lifted {
        flight = FlightCard(page, area: region, whole: region, on: air)
        CATransaction.flush(); flight!.lift(); CATransaction.flush()
    }
    if !flying, t >= takesOff {
        flying = true
        let duration = flight!.fly(into: cell, picture: CGRect(origin: .zero, size: cell.size), edgeColor: rgb(0x000000, 0.14).cgColor)
        landsAt = t + duration
        CATransaction.flush()
    }
    if flying, !landed, t >= landsAt {
        landed = true
        flight!.setDown(ripple: persimmon.cgColor)
        CATransaction.flush()
    }
    CATransaction.flush()
    renderer.beginFrame(atTime: CACurrentMediaTime(), timeStamp: nil)
    renderer.addUpdate(renderer.bounds)
    renderer.render()
    renderer.endFrame()
    let wait = queue.makeCommandBuffer()!
    wait.commit()
    wait.waitUntilCompleted()
    texture.getBytes(&rows, bytesPerRow: pw * 4, from: MTLRegionMake2D(0, 0, pw, ph), mipmapLevel: 0)

    var buffer: CVPixelBuffer?
    CVPixelBufferPoolCreatePixelBuffer(nil, adaptor.pixelBufferPool!, &buffer)
    CVPixelBufferLockBaseAddress(buffer!, [])
    let base = CVPixelBufferGetBaseAddress(buffer!)!, stride = CVPixelBufferGetBytesPerRow(buffer!)
    // The renderer counts rows from the bottom.
    rows.withUnsafeBytes { source in
        for y in 0..<ph { memcpy(base + y * stride, source.baseAddress! + (ph - 1 - y) * pw * 4, pw * 4) }
    }
    CVPixelBufferUnlockBaseAddress(buffer!, [])
    while !input.isReadyForMoreMediaData { usleep(2000) }
    adaptor.append(buffer!, withPresentationTime: CMTime(value: Int64(frame), timescale: Int32(fps)))
    // Stills, to look at and for the page to show before the film starts.
    if frame == 478 {
        let context = CIContext()
        let image = CIImage(cvPixelBuffer: buffer!)
        let cg = context.createCGImage(image, from: image.extent)!
        try! NSBitmapImageRep(cgImage: cg).representation(using: .jpeg, properties: [.compressionFactor: 0.86])!
            .write(to: assets.appendingPathComponent("demo-poster.jpg"))
    }
}
input.markAsFinished()
let done = DispatchSemaphore(value: 0)
writer.finishWriting { done.signal() }
done.wait()
// The writer leaves its working files behind when the program ends at once.
for left in (try? FileManager.default.contentsOfDirectory(atPath: assets.path)) ?? [] where left.hasPrefix("demo.mp4.sb-") {
    try? FileManager.default.removeItem(at: assets.appendingPathComponent(left))
}
print("wrote", writer.status == .completed ? "ok" : "\(String(describing: writer.error))")
