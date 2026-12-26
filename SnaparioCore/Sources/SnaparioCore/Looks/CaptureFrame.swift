import CoreGraphics
import Foundation

/// What the shared copy of a picture sits on, and its shape. Its dimensions follow the picture in
/// pixels, so a Retina capture and a repeat on a different display have the same proportions.
///
/// These are saved with the pictures. A missing choice is left to Snapario, and unknown ones
/// are skipped, so choices can be added and removed without breaking what was saved.
public struct CaptureFrame: Codable, Hashable, Sendable {
    public enum Background: String, Codable, CaseIterable, Sendable {
        case clean, adaptive, studio, ember, tide, summit, desktop, transparent, solid, custom

        /// A background that is no longer drawn becomes Adaptive. Failing here would lose the
        /// whole saved item.
        public init(from decoder: Decoder) throws {
            self = Self(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .adaptive
        }
    }
    public enum Canvas: String, Codable, CaseIterable, Sendable {
        case original = "Original", square = "1:1", portrait = "4:5", wide = "16:9", story = "9:16", custom = "Custom"
    }
    public enum Position: String, Codable, CaseIterable, Sendable {
        case topLeft = "Top left", topRight = "Top right", bottomLeft = "Bottom left", bottomRight = "Bottom right"
    }

    public var background: Background
    /// The info strip. Nil follows the sharing settings and lets small crops omit it.
    public var footer: Bool?
    public var canvas: Canvas?
    /// For the custom canvas, in pixels.
    public var customSize: CGSize?
    /// The room round the picture and the radius of its corners, in shares of its shorter side.
    public var insetShare: CGFloat?
    public var rounding: CGFloat?
    /// 0 for no shadow.
    public var shadowStrength: CGFloat?
    public static let defaultShadowStrength: CGFloat = 0.28
    /// For a wallpaper or a picture of one's own, in shares of its shorter side.
    public var blur: CGFloat?
    /// How much the folds of Adaptive and Studio bend.
    public var patternStrength: CGFloat?
    public static let defaultPatternStrength: CGFloat = 0.5
    /// For the solid background.
    public var color: UInt32?
    /// The picture behind a custom background, and the logo on top, in the style library.
    public var wallpaper: UUID?
    public var watermark: UUID?
    public var position: Position?
    /// The corner that was measured when the picture was taken.
    private var cornerShare: CGFloat = 0
    /// No longer choices. Version 0.1.123 and earlier can't read a saved frame without them.
    private var padding: String? = "regular"
    private var shadow: Bool? = true

    public init(_ background: Background = .clean) { self.background = background }

    public static func selection(_ box: ScreenBox) -> Self {
        let short = min(box.rect.width, box.rect.height)
        guard box.kind == .surface, short > 0 else { return Self() }
        var result = Self(.adaptive)
        result.cornerShare = min(0.5, max(0, (box.cornerRadius ?? 0) / short))
        return result
    }

    public func radius(shortSide: CGFloat, in image: CGImage? = nil) -> CGFloat {
        if rounding != nil || cornerShare > 0 {
            return min(0.5, max(0, rounding ?? cornerShare)) * shortSide
        }
        guard background == .adaptive, let image else { return 0 }
        let sourceSide = CGFloat(min(image.width, image.height))
        let share: CGFloat = 0.012
        let radius = share * sourceSide
        guard radius >= 2, inset(shortSide: sourceSide) > 0, Self.hasPlainCorners(image, radius: radius) else { return 0 }
        return share * shortSide
    }

    public func inset(shortSide: CGFloat) -> CGFloat {
        guard background != .clean else { return 0 }
        if let insetShare { return (min(0.5, max(0, insetShare)) * shortSide).rounded() }
        return max(1, min(shortSide * 0.24, max(shortSide * 0.065, 2.4 * sqrt(shortSide))).rounded())
    }

    /// Leave room for the shadow to fade before the footer or canvas edge.
    /// Extra padding shouldn't lift a small control further off the page.
    public func shadowStyle(shortSide: CGFloat, clearance: CGFloat, backgroundLight: @autoclosure () -> CGFloat)
        -> (strength: CGFloat, blur: CGFloat, drop: CGFloat)? {
        guard background != .clean, clearance > 0 else { return nil }
        let span = min(clearance, shortSide * 0.1)
        let strength = shadowStrength ?? (Self.defaultShadowStrength + (0.5 - backgroundLight()) * 0.16)
        guard strength > 0.01 else { return nil }
        return (strength, span * 0.56, span * 0.12)
    }

    /// The credit shares the time's line. Drop it together with its separator
    /// if it would shorten the metadata. The title still has the full width.
    public func footerLayout(available: CGFloat, title: CGFloat, details: CGFloat, credit: CGFloat) -> (showCredit: Bool, inset: CGFloat) {
        let show = credit > 0 && details > 0 && details + credit <= available
        let longest = max(title, details + (show ? credit : 0))
        return (show, background == .adaptive ? max(0, floor((available - longest) / 2)) : 0)
    }

    public func includesStrip(size: CGSize, height: CGFloat, enabled: Bool) -> Bool {
        guard size.width >= 160 else { return false }
        return footer ?? (enabled && height <= size.height * 0.4)
    }
}

public extension CaptureFrame {
    /// The backgrounds shown side by side, in this order. The others are under More.
    static let looks: [Background] = [.clean, .adaptive, .studio, .ember, .tide, .summit, .desktop]

    /// The same design on another background, with `image` behind an imported one.
    func on(_ background: Background, image: UUID? = nil) -> Self {
        var copy = self
        copy.background = background
        copy.wallpaper = image
        return copy
    }

    /// The next background that Snapario draws itself, for a button that steps through them.
    var next: Self {
        let drawn = Self.looks.filter { $0 != .clean && $0 != .desktop }
        let at = drawn.firstIndex(of: background).map { ($0 + 1) % drawn.count } ?? 0
        return on(drawn[at])
    }

    /// The detected corner is part of the subject, not the design.
    func applying(to source: Self?) -> Self {
        var copy = self
        copy.cornerShare = source?.cornerShare ?? 0
        return copy
    }

    var decorated: Bool {
        background != .clean || (canvas ?? .original) != .original || watermark != nil
    }

    struct Layout: Sendable {
        public let size: CGSize
        /// Bottom-left canvas coordinates, above the reserved footer.
        public let picture: CGRect
        public let gap: CGFloat
    }

    static let minimumSide = 128
    static let maximumSide = 6144

    /// A fixed canvas always includes the footer. A shape grows round the source, which keeps its
    /// own pixels: even a hair of scaling blurs small type. Only a canvas at its largest, or one
    /// of a custom size, has the source scaled to fit.
    func layout(for source: CGSize, footer: CGFloat = 0) -> Layout? {
        guard min(source.width, source.height) > 0, source.width.isFinite, source.height.isFinite,
              footer.isFinite, footer >= 0 else { return nil }
        let gap = inset(shortSide: min(source.width, source.height))
        let padded = CGSize(width: source.width + 2 * gap, height: source.height + 2 * gap)
        let size: CGSize
        switch canvas ?? .original {
        case .original:
            size = CGSize(width: padded.width, height: padded.height + footer)
        case .custom:
            guard let customSize, [customSize.width, customSize.height].allSatisfy({
                $0.isFinite && $0.rounded() == $0 && (CGFloat(Self.minimumSide)...CGFloat(Self.maximumSide)).contains($0)
            }) else { return nil }
            size = customSize
        case let format:
            let (w, h): (CGFloat, CGFloat) = switch format {
            case .portrait: (4, 5)
            case .wide: (16, 9)
            case .story: (9, 16)
            default: (1, 1)
            }
            let units = min(floor(CGFloat(Self.maximumSide) / max(w, h)), ceil(max(padded.width / w, (padded.height + footer) / h)))
            size = CGSize(width: w * units, height: h * units)
        }
        guard size.height > footer else { return nil }
        let fit = min(size.width / padded.width, (size.height - footer) / padded.height)
        let scale = canvas == .custom ? fit : min(1, fit)
        let width = source.width * scale, height = source.height * scale
        var corner = CGPoint(x: (size.width - width) / 2, y: (size.height + footer - height) / 2)
        // Half a pixel off blurs as much as scaling does.
        if scale == 1 { corner = CGPoint(x: floor(corner.x), y: floor(corner.y)) }
        let rect = CGRect(origin: corner, size: CGSize(width: width, height: height))
        return Layout(size: size, picture: rect, gap: gap * scale)
    }
}
