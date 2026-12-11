import CoreGraphics

/// The size a recording is made at.
public enum RecordingSize {
    /// The largest picture the H.264 encoder takes, long side by short side.
    static let limit = CGSize(width: 4096, height: 2304)

    /// Pixels for recording an area of `points` on a screen with `scale` pixels to a point:
    /// the screen's own pixels when they fit. Any other size redraws the text between
    /// pixels, which blurs it and takes more bits to store. Past the limit it is one pixel
    /// to a point, and only past that something smaller.
    public static func pixels(for points: CGSize, scale: CGFloat) -> CGSize {
        let long = max(points.width, points.height), short = min(points.width, points.height)
        guard long > 0, short > 0 else { return .zero }
        let most = min(limit.width / long, limit.height / short)
        let factor = scale <= most ? scale : min(1, most)
        // The video format takes even sizes only.
        return CGSize(width: Int(points.width * factor / 2) * 2, height: Int(points.height * factor / 2) * 2)
    }
}
