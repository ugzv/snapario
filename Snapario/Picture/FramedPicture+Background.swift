import AppKit
import CoreImage
import SnaparioCore

/// What the picture sits on.
nonisolated extension FramedPicture {
    private static let ci = CIContext(options: [.cacheIntermediates: false])

    /// The swatches and the full renderer share the same colors, crops and curves. A swatch stands
    /// for a large picture, so it shows every fold.
    static func background(_ frame: CaptureFrame, in context: CGContext, canvas: CGRect, wallpaper: CGImage?,
                           subject: CGImage?, source: CaptureStrip.SourceIcon? = nil, footer: CGFloat = 0, swatch: Bool = false) {
        guard frame.background != .transparent, frame.background != .clean else { context.clear(canvas); return }
        if (frame.background == .desktop || frame.background == .custom), let wallpaper {
            if frame.background == .custom && wallpaper.alphaInfo != .none {
                context.setFillColor(rgb(0xfaf8f6))
                context.fill(canvas)
            }
            let picture: CGImage
            if let blur = frame.blur, blur > 0 {
                let input = CIImage(cgImage: wallpaper)
                let scale = min(1, 1500 / max(input.extent.width, input.extent.height))
                let small = input.transformed(by: CGAffineTransform(scaleX: scale, y: scale))
                let soft = small.clampedToExtent().applyingGaussianBlur(sigma: blur * min(small.extent.width, small.extent.height))
                picture = ci.createCGImage(soft, from: small.extent) ?? wallpaper
            } else { picture = wallpaper }
            let fill = max(canvas.width / CGFloat(picture.width), canvas.height / CGFloat(picture.height))
            let width = CGFloat(picture.width) * fill, height = CGFloat(picture.height) * fill
            context.draw(picture, in: CGRect(x: (canvas.width - width) / 2, y: (canvas.height - height) / 2, width: width, height: height))
        } else if frame.background == .solid {
            context.setFillColor(rgb(frame.color ?? 0xff632d))
            context.fill(canvas)
        } else if let ramp = ramp(frame.background) {
            paint(Backdrop(ramp: ramp), flow: 0.5, in: context, canvas: canvas)
            waves(frame.background, ramp, context, canvas)
        } else {
            let side = 96
            let sample = subject?.rgbaBytes(width: side, height: side, quality: .high) ?? []
            let icon = source?.site == true ? source?.image.cgImage(forProposedRect: nil, context: nil, hints: nil) : nil
            let palette = AdaptivePalette(rgba: sample, side: side, icon: icon?.rgbaBytes(width: side, height: side, quality: .high) ?? [])
            let room = swatch ? Backdrop.mostSheets : Backdrop.sheetCount(shortSide: min(canvas.width, canvas.height))
            paint(Backdrop(palette, deep: frame.background == .studio, room: room),
                  flow: Double(frame.patternStrength ?? CaptureFrame.defaultPatternStrength), in: context, canvas: canvas)
        }
    }

    private static func rgb(_ hex: UInt32) -> CGColor {
        CGColor(srgbRed: CGFloat(hex >> 16 & 255) / 255, green: CGFloat(hex >> 8 & 255) / 255,
                blue: CGFloat(hex & 255) / 255, alpha: 1)
    }

    /// The colours of a named background, from its top left corner to its bottom right.
    private static func ramp(_ style: CaptureFrame.Background) -> [UInt32]? {
        switch style {
        case .ember: [0xffdc9e, 0xff7b3b, 0xc23436, 0x4a1853]
        case .tide: [0x9fe5dc, 0x27aab2, 0x13507a, 0x181844]
        case .summit: [0xffdebe, 0xc3b3f2, 0x7972ca, 0x34375e]
        default: nil
        }
    }

    /// Work out the colours small, since they only change slowly, and scale them up. The grain
    /// keeps its size and hides the steps between neighbouring shades.
    private static func paint(_ backdrop: Backdrop, flow: Double, in context: CGContext, canvas: CGRect) {
        let side = 192
        context.saveGState()
        defer { context.restoreGState() }
        context.interpolationQuality = .high
        for layer in backdrop.layers(side: side, flow: flow) {
            var pixels = layer.pixels
            let field = pixels.withUnsafeMutableBytes { bytes in
                CGContext.rgba(side, side, space: CGColorSpace(name: CGColorSpace.sRGB), data: bytes.baseAddress)?.makeImage()
            }
            guard let field else { return }
            context.saveGState()
            defer { context.restoreGState() }
            if let outline = layer.outline {
                context.addLines(between: outline.map {
                    CGPoint(x: canvas.minX + $0.x * canvas.width, y: canvas.maxY - $0.y * canvas.height)
                })
                context.clip()
            }
            context.draw(field, in: canvas)
        }
        if let grain {
            context.setBlendMode(.overlay)
            context.setAlpha(0.05)
            context.draw(grain, in: CGRect(x: 0, y: 0, width: grain.width, height: grain.height), byTiling: true)
        }
    }

    /// Ribbons in the background's own colours, each bright along its crest and clear below.
    private static func waves(_ style: CaptureFrame.Background, _ ramp: [UInt32], _ context: CGContext, _ rect: CGRect) {
        context.saveGState()
        defer { context.restoreGState() }
        context.scaleBy(x: rect.width, y: rect.height)
        for layer in 0..<4 {
            let t = CGFloat(layer) * 0.12
            context.saveGState()
            defer { context.restoreGState() }
            context.move(to: .zero)
            context.addLine(to: CGPoint(x: 0, y: 0.58 - t))
            if style == .summit {
                for point in [CGPoint(x: 0.24, y: 0.77 - t), CGPoint(x: 0.48, y: 0.38 - t),
                              CGPoint(x: 0.82, y: 0.86 - t), CGPoint(x: 1, y: 0.6 - t)] { context.addLine(to: point) }
            } else {
                context.addCurve(to: CGPoint(x: 1, y: 0.95 - t * 1.7),
                                 control1: CGPoint(x: 0.27, y: (style == .tide ? 1.1 : -0.3) - t),
                                 control2: CGPoint(x: 0.7, y: 0.08 + t))
            }
            context.addLine(to: CGPoint(x: 1, y: 0))
            context.closePath()
            context.clip()
            let crest = rgb(ramp[min(layer, ramp.count - 1)])
            let colors = [crest.copy(alpha: 0.6), crest.copy(alpha: 0.12)].compactMap { $0 }
            guard let fade = CGGradient(colorsSpace: crest.colorSpace, colors: colors as CFArray, locations: nil) else { continue }
            context.drawLinearGradient(fade, start: CGPoint(x: 0.5, y: 0.95 - t), end: CGPoint(x: 0.5, y: 0.2 - t),
                                       options: [.drawsBeforeStartLocation, .drawsAfterEndLocation])
        }
    }

    /// One repeatable tile keeps previews and exports identical.
    private static let grain: CGImage? = {
        let n = 256
        guard let tile = CGContext(data: nil, width: n, height: n, bitsPerComponent: 8, bytesPerRow: n,
                                   space: CGColorSpaceCreateDeviceGray(), bitmapInfo: CGImageAlphaInfo.none.rawValue),
              let bytes = tile.data?.assumingMemoryBound(to: UInt8.self) else { return nil }
        var state: UInt32 = 1
        for i in 0..<(n * n) {
            state = state &* 1664525 &+ 1013904223
            bytes[i] = UInt8(state >> 24)
        }
        return tile.makeImage()
    }()
}
