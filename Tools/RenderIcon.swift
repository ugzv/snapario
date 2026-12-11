import AppKit

// Draws the Snapario mark, a card dropping into a box, and the name beside it, and writes the
// app icon, the menu bar glyph and the logo that signs shared captures into the asset catalog,
// and the logo, favicon and social picture into the website:
//
//     swift Tools/RenderIcon.swift
let persimmon = NSColor(srgbRed: 1.0, green: 0.36, blue: 0.16, alpha: 1)
let ink = NSColor(srgbRed: 0.16, green: 0.09, blue: 0.08, alpha: 1)

/// A PNG of `width` × `height` pixels. `draw` works in pixels with y pointing up.
func png(width: Int, height: Int, draw: (CGContext) -> Void) -> Data {
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: width, pixelsHigh: height, bitsPerSample: 8,
                               samplesPerPixel: 4, hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    let canvas = NSGraphicsContext.current!.cgContext
    draw(canvas)
    NSGraphicsContext.current?.flushGraphics()
    return rep.representation(using: .png, properties: [:])!
}

/// A square PNG of `side` pixels. `draw` works in a 1 × 1 space.
func png(side: Int, draw: (CGContext) -> Void) -> Data {
    png(width: side, height: side) { canvas in
        canvas.scaleBy(x: CGFloat(side), y: CGFloat(side))
        draw(canvas)
    }
}

func rounded(_ rect: CGRect, _ radius: CGFloat) -> CGPath {
    CGPath(roundedRect: rect, cornerWidth: radius, cornerHeight: radius, transform: nil)
}

// The mark, in a 1 × 1 space: a box with a rim, and a card leaning out of it.
let body = rounded(CGRect(x: 0.12, y: 0.08, width: 0.76, height: 0.38), 0.065)
let rim = rounded(CGRect(x: 0.07, y: 0.38, width: 0.86, height: 0.12), 0.04)
let cardSize = CGSize(width: 0.50, height: 0.64)
let rimTop: CGFloat = 0.50

/// Runs `draw` in the card's own space: origin at its centre, leaning to the right.
func inCard(_ canvas: CGContext, draw: () -> Void) {
    canvas.saveGState()
    canvas.translateBy(x: 0.51, y: 0.62)
    canvas.rotate(by: -11 * .pi / 180)
    draw()
    canvas.restoreGState()
}

let cardShape = rounded(CGRect(x: -cardSize.width / 2, y: -cardSize.height / 2, width: cardSize.width, height: cardSize.height), 0.07)

/// The mark in one colour, for the menu bar. A gap keeps the card apart from the box.
func drawGlyph(_ canvas: CGContext) {
    canvas.setFillColor(.black)
    canvas.addPath(body)
    canvas.addPath(rim)
    canvas.fillPath()
    canvas.saveGState()
    canvas.clip(to: CGRect(x: 0, y: rimTop + 0.065, width: 1, height: 1))
    inCard(canvas) {
        canvas.addPath(cardShape)
        canvas.fillPath()
    }
    canvas.restoreGState()
}

/// Fills a shape with the brand's orange, lighter at `top` and deeper at `bottom`.
func fillGround(_ canvas: CGContext, _ shape: CGPath, top: CGFloat, bottom: CGFloat) {
    canvas.saveGState()
    canvas.addPath(shape)
    canvas.clip()
    let ground = CGGradient(colorsSpace: nil, colors: [
        NSColor(srgbRed: 1.0, green: 0.52, blue: 0.24, alpha: 1).cgColor,
        NSColor(srgbRed: 0.96, green: 0.27, blue: 0.13, alpha: 1).cgColor,
    ] as CFArray, locations: nil)!
    canvas.drawLinearGradient(ground, start: CGPoint(x: 0, y: top), end: CGPoint(x: 0, y: bottom), options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
    canvas.restoreGState()
}

let boxColor = ink
let rimColor = NSColor(srgbRed: 0.27, green: 0.16, blue: 0.14, alpha: 1)

/// The badge by itself, filling the picture, for where the system rounds the corners.
func drawBadgeSquare(_ canvas: CGContext) {
    fillGround(canvas, CGPath(rect: CGRect(x: 0, y: 0, width: 1, height: 1), transform: nil), top: 1, bottom: 0)
    for piece in badgePieces {
        canvas.addPath(piece.path)
        canvas.setFillColor(piece.color.cgColor)
        canvas.fillPath()
    }
}

/// The mark in full colour on its rounded square, on the classic macOS grid.
func drawIcon(_ canvas: CGContext) {
    let square = rounded(CGRect(x: 100.0 / 1024, y: 100.0 / 1024, width: 824.0 / 1024, height: 824.0 / 1024), 186.0 / 1024)

    canvas.saveGState()
    canvas.setShadow(offset: CGSize(width: 0, height: -10), blur: 24, color: CGColor(gray: 0, alpha: 0.3))
    canvas.addPath(square)
    canvas.setFillColor(persimmon.cgColor)
    canvas.fillPath()
    canvas.restoreGState()

    fillGround(canvas, square, top: 0.9, bottom: 0.1)

    // The mark sits a little smaller than the square and a touch below centre.
    canvas.saveGState()
    canvas.translateBy(x: 0.5, y: 0.485)
    canvas.scaleBy(x: 0.64, y: 0.64)
    canvas.translateBy(x: -0.5, y: -0.5)

    inCard(canvas) {
        canvas.saveGState()
        canvas.setShadow(offset: CGSize(width: 0, height: -6), blur: 18, color: CGColor(gray: 0, alpha: 0.28))
        canvas.addPath(cardShape)
        canvas.setFillColor(.white)
        canvas.fillPath()
        canvas.restoreGState()

        // The card carries a note: a dot where something is off, and the words beside it.
        let top = cardSize.height / 2 - 0.135
        canvas.setFillColor(persimmon.cgColor)
        canvas.fillEllipse(in: CGRect(x: -0.185, y: top - 0.05, width: 0.10, height: 0.10))
        canvas.setFillColor(ink.withAlphaComponent(0.78).cgColor)
        canvas.addPath(rounded(CGRect(x: -0.05, y: top - 0.022, width: 0.22, height: 0.044), 0.022))
        canvas.fillPath()
        canvas.setFillColor(ink.withAlphaComponent(0.22).cgColor)
        canvas.addPath(rounded(CGRect(x: -0.185, y: top - 0.15, width: 0.30, height: 0.044), 0.022))
        canvas.fillPath()
    }

    canvas.saveGState()
    canvas.setShadow(offset: CGSize(width: 0, height: -8), blur: 20, color: CGColor(gray: 0, alpha: 0.3))
    canvas.setFillColor(boxColor.cgColor)
    canvas.addPath(body)
    canvas.fillPath()
    canvas.restoreGState()
    canvas.saveGState()
    canvas.setShadow(offset: CGSize(width: 0, height: -4), blur: 10, color: CGColor(gray: 0, alpha: 0.35))
    canvas.setFillColor(rimColor.cgColor)
    canvas.addPath(rim)
    canvas.fillPath()
    canvas.restoreGState()

    canvas.restoreGState()
}

/// A shape and the colour that fills it.
typealias Piece = (path: CGPath, color: NSColor)

/// The mark cut down for small sizes, in a 1 × 1 space: no shadows, and only the dot of the
/// card's note. These lie on the rounded square, which is filled with the brand's orange.
let badgeSquare = rounded(CGRect(x: 0, y: 0, width: 1, height: 1), 0.23)
let badgePieces: [Piece] = {
    var place = CGAffineTransform(translationX: 0.5, y: 0.49).scaledBy(x: 0.74, y: 0.74).translatedBy(x: -0.5, y: -0.5)
    var card = place.translatedBy(x: 0.51, y: 0.62).rotated(by: -11 * .pi / 180)
    let dot = CGPath(ellipseIn: CGRect(x: -0.185, y: cardSize.height / 2 - 0.2, width: 0.13, height: 0.13), transform: &card)
    return [(cardShape.copy(using: &card)!, .white), (dot, persimmon), (body.copy(using: &place)!, boxColor), (rim.copy(using: &place)!, rimColor)]
}()

// The name is drawn here and not set in a system font, whose licence keeps it out of logos.
// Each letter is the path of its middle line, stroked with round ends, in a space where
// capitals are 100 tall; the number is its width.
let stroke: CGFloat = 18
func letter(_ name: Character) -> (path: CGPath, width: CGFloat) {
    let path = CGMutablePath()
    func move(_ x: CGFloat, _ y: CGFloat) { path.move(to: CGPoint(x: x, y: y)) }
    func line(_ x: CGFloat, _ y: CGFloat) { path.addLine(to: CGPoint(x: x, y: y)) }
    func curve(_ ax: CGFloat, _ ay: CGFloat, _ bx: CGFloat, _ by: CGFloat, _ x: CGFloat, _ y: CGFloat) {
        path.addCurve(to: CGPoint(x: x, y: y), control1: CGPoint(x: ax, y: ay), control2: CGPoint(x: bx, y: by))
    }
    func bowl() { path.addEllipse(in: CGRect(x: 9, y: 9, width: 52, height: 54)) }
    // A dot is a line with no length, which the round ends make round.
    func dot(_ x: CGFloat, _ y: CGFloat) { move(x, y); line(x, y + 0.01) }
    let width: CGFloat
    switch name {
    case "S":
        move(50, 80); curve(45, 88, 38, 91, 30, 91); curve(18, 91, 10, 83, 10, 72); curve(10, 60, 20, 55, 31, 52)
        curve(44, 49, 53, 42, 53, 30); curve(53, 17, 43, 9, 30, 9); curve(20, 9, 13, 13, 8, 20)
        width = 62
    case "n": move(9, 9); line(9, 63); move(9, 43); curve(9, 56, 18, 63, 29, 63); curve(40, 63, 48, 56, 48, 43); line(48, 9); width = 57
    case "a": bowl(); move(61, 9); line(61, 63); width = 70
    case "p": bowl(); move(9, 63); line(9, -19); width = 70
    case "r": move(9, 9); line(9, 63); move(9, 42); curve(9, 55, 18, 63, 31, 63); line(34, 63); width = 41
    case "i": move(9, 9); line(9, 63); dot(9, 88); width = 18
    case "o": bowl(); width = 70
    case "c": path.addArc(center: CGPoint(x: 35, y: 36), radius: 26.5, startAngle: 0.75, endAngle: 2 * .pi - 0.75, clockwise: false); width = 63
    case "m":
        move(9, 9); line(9, 63); move(9, 44); curve(9, 56, 16, 63, 25, 63); curve(34, 63, 40, 56, 40, 44); line(40, 9)
        move(40, 44); curve(40, 56, 47, 63, 56, 63); curve(65, 63, 71, 56, 71, 44); line(71, 9)
        width = 80
    case ".": dot(9, 9); width = 18
    default: fatalError("No drawing for \(name)")
    }
    return (path, width)
}

/// The badge and the address beside it: "Snap" in `ink`, "ario" in the brand's orange and
/// ".com" fainter. 100 tall, with the name's baseline low enough for the p.
struct Lockup {
    let width: CGFloat
    let height: CGFloat = 100
    /// The letters' middle lines, placed, to be stroked `line` wide.
    let strokes: [Piece]
    let line: CGFloat
    /// Takes the badge's 1 × 1 space to its place.
    let badge = CGAffineTransform(scaleX: 100, y: 100)

    init(ink: NSColor) {
        let cap: CGFloat = 54, space: CGFloat = 32, between: CGFloat = 11, scale = cap / 100
        var strokes: [Piece] = []
        var x: CGFloat = 0
        for (index, name) in "Snapario.com".enumerated() {
            let letter = letter(name)
            var place = CGAffineTransform(translationX: 100 + space + x * scale, y: 27).scaledBy(x: scale, y: scale)
            let color = index < 4 ? ink : index < 8 ? persimmon : ink.withAlphaComponent(0.5)
            strokes.append((letter.path.copy(using: &place)!, color))
            x += letter.width + between
        }
        self.strokes = strokes
        line = stroke * scale
        width = (100 + space + (x - between) * scale).rounded(.up)
    }

    func draw(_ canvas: CGContext) {
        var place = badge
        fillGround(canvas, badgeSquare.copy(using: &place)!, top: 100, bottom: 0)
        for piece in badgePieces {
            canvas.addPath(piece.path.copy(using: &place)!)
            canvas.setFillColor(piece.color.cgColor)
            canvas.fillPath()
        }
        canvas.setLineWidth(line)
        canvas.setLineCap(.round)
        canvas.setLineJoin(.round)
        for piece in strokes {
            canvas.addPath(piece.path)
            canvas.setStrokeColor(piece.color.cgColor)
            canvas.strokePath()
        }
    }

    func writePDF(to file: URL) {
        var page = CGRect(x: 0, y: 0, width: width, height: height)
        let canvas = CGContext(file as CFURL, mediaBox: &page, nil)!
        canvas.beginPDFPage(nil)
        draw(canvas)
        canvas.endPDFPage()
        canvas.closePDF()
    }
}

/// A path as SVG draws it, in a picture `height` tall: SVG counts y from the top.
func svgPath(_ path: CGPath, height: CGFloat) -> String {
    var commands = ""
    func point(_ point: CGPoint) -> String { String(format: "%.2f %.2f", point.x, height - point.y) }
    path.applyWithBlock { element in
        let points = element.pointee.points
        switch element.pointee.type {
        case .moveToPoint: commands += "M\(point(points[0]))"
        case .addLineToPoint: commands += "L\(point(points[0]))"
        case .addQuadCurveToPoint: commands += "Q\(point(points[0])) \(point(points[1]))"
        case .addCurveToPoint: commands += "C\(point(points[0])) \(point(points[1])) \(point(points[2]))"
        case .closeSubpath: commands += "Z"
        @unknown default: break
        }
    }
    return commands
}

func svgColor(_ color: NSColor, as name: String) -> String {
    let rgb = color.usingColorSpace(.sRGB)!
    let hex = String(format: "#%02x%02x%02x", Int(rgb.redComponent * 255 + 0.5), Int(rgb.greenComponent * 255 + 0.5), Int(rgb.blueComponent * 255 + 0.5))
    return "\(name)=\"\(hex)\"" + (rgb.alphaComponent < 1 ? " \(name)-opacity=\"\(rgb.alphaComponent)\"" : "")
}

/// The badge's shapes in SVG, `place` taking its 1 × 1 space into a picture `height` tall.
func svgBadge(_ place: CGAffineTransform, height: CGFloat) -> String {
    var place = place
    func shape(_ path: CGPath) -> String { svgPath(path.copy(using: &place)!, height: height) }
    return """
    <linearGradient id="ground" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#ff853d"/><stop offset="1" stop-color="#f54521"/></linearGradient>
    <path d="\(shape(badgeSquare))" fill="url(#ground)"/>
    """ + badgePieces.map { "\n<path d=\"\(shape($0.path))\" \(svgColor($0.color, as: "fill"))/>" }.joined()
}

func svg(width: CGFloat, height: CGFloat, _ contents: String) -> String {
    "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 \(Int(width)) \(Int(height))\">\n\(contents)\n</svg>\n"
}

func writeSVG(_ lockup: Lockup, to file: URL) {
    let letters = lockup.strokes.map {
        "\n<path d=\"\(svgPath($0.path, height: lockup.height))\" fill=\"none\" \(svgColor($0.color, as: "stroke")) stroke-width=\"\(lockup.line)\" stroke-linecap=\"round\" stroke-linejoin=\"round\"/>"
    }.joined()
    try! svg(width: lockup.width, height: lockup.height, svgBadge(lockup.badge, height: lockup.height) + letters)
        .write(to: file, atomically: true, encoding: .utf8)
}

let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent()
let assets = root.appendingPathComponent("Snapario/Assets.xcassets")
let site = root.appendingPathComponent("site/assets")
try! FileManager.default.createDirectory(at: site, withIntermediateDirectories: true)

Lockup(ink: .white).writePDF(to: assets.appendingPathComponent("Lockup.imageset/lockup.pdf"))
writeSVG(Lockup(ink: .white), to: site.appendingPathComponent("logo-on-dark.svg"))
writeSVG(Lockup(ink: ink), to: site.appendingPathComponent("logo-on-light.svg"))
try! svg(width: 100, height: 100, svgBadge(CGAffineTransform(scaleX: 100, y: 100), height: 100))
    .write(to: site.appendingPathComponent("favicon.svg"), atomically: true, encoding: .utf8)
try! png(side: 512, draw: drawIcon).write(to: site.appendingPathComponent("icon-512.png"))
try! png(side: 180, draw: drawBadgeSquare).write(to: site.appendingPathComponent("icon-180.png"))
// The picture shown where a link to the site is shared.
try! png(width: 1200, height: 630) { canvas in
    canvas.setFillColor(NSColor(srgbRed: 0.09, green: 0.07, blue: 0.07, alpha: 1).cgColor)
    canvas.fill(CGRect(x: 0, y: 0, width: 1200, height: 630))
    let lockup = Lockup(ink: .white), scale = 940 / lockup.width
    canvas.translateBy(x: 130, y: 315 - lockup.height * scale / 2)
    canvas.scaleBy(x: scale, y: scale)
    lockup.draw(canvas)
}.write(to: site.appendingPathComponent("og.png"))
for side in [16, 32, 64, 128, 256, 512, 1024] {
    try! png(side: side, draw: drawIcon).write(to: assets.appendingPathComponent("AppIcon.appiconset/icon_\(side).png"))
}
// The menu bar glyph is 18 points high.
for (side, name) in [(18, "glyph.png"), (36, "glyph@2x.png")] {
    try! png(side: side, draw: drawGlyph).write(to: assets.appendingPathComponent("Glyph.imageset/\(name)"))
}
