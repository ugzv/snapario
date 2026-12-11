import CoreGraphics

/// Measurements of a picture that finding private details needs: where a line's letters are,
/// and how far the picture around a face reaches.
nonisolated enum PictureMeasure {
    /// The rows of one part of the picture that its letters fill, in pixels from the top:
    /// the unbroken run of rows with something in them around the part's middle. Nil when
    /// what is behind the letters is not one plain colour.
    static func inkRows(in area: CGRect, of image: CGImage) -> ClosedRange<CGFloat>? {
        let area = area.intersection(CGRect(x: 0, y: 0, width: image.width, height: image.height)).integral
        guard let patch = PlainPatch(of: image, in: area) else { return nil }
        // The letters' colour is the one furthest from the background. Only pixels near it
        // count, so a badge or an icon in another colour beside the word is not measured.
        let pixels = 0..<(patch.rows * patch.columns)
        guard let ink = pixels.max(by: { patch.distance($0) < patch.distance($1) }), patch.distance(ink) > PlainPatch.contentDistance else { return nil }
        let near = patch.distance(ink) / 2
        let filled = (0..<patch.rows).map { row in
            (0..<patch.columns).contains { patch.difference(row * patch.columns + $0, from: ink) < near }
        }
        var (top, bottom) = (patch.rows / 2, patch.rows / 2)
        guard filled[top] else { return nil }
        // A gap of a row or two is the space under an accent or a dot, not the line's end.
        // More than that would run on into a second line set close below, such as a handle.
        let gap = max(patch.rows / 30, 2)
        while let next = (max(top - gap, 0)..<top).last(where: { filled[$0] }) { top = next }
        while let next = ((bottom + 1)..<min(bottom + 1 + gap, patch.rows)).first(where: { filled[$0] }) { bottom = next }
        return area.minY + CGFloat(top)...area.minY + CGFloat(bottom + 1)
    }

    /// A pixel this far from the page's colour counts as part of a photo. Lower than for
    /// text: a portrait's pale backdrop is nearly the colour of the page it sits on.
    private static let photoDistance = 10

    /// The bounds of the small picture a face is part of, such as a profile picture: what
    /// is joined to the face and stands apart from the plain page around it. Both rects are
    /// in pixels from the picture's top left. Nil when the face is not in a small, roughly
    /// square picture of its own: a face in a photo or a video is not a profile picture.
    static func pictureBounds(around face: CGRect, in image: CGImage) -> CGRect? {
        // Room for a picture a good deal larger than the face, with page showing all round:
        // first for a close-up, then for a portrait in which the face is a small part.
        pictureBounds(around: face, reach: 1.5, in: image) ?? pictureBounds(around: face, reach: 3, in: image)
    }

    private static func pictureBounds(around face: CGRect, reach: CGFloat, in image: CGImage) -> CGRect? {
        let bounds = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        let window = face.insetBy(dx: -face.width * reach, dy: -face.height * reach).intersection(bounds).integral
        guard face.width < bounds.width / 4, let patch = PlainPatch(of: image, in: window) else { return nil }
        let (columns, rows) = (patch.columns, patch.rows)

        // Spread out from the middle of the face over everything that is not page.
        let start = Int(face.midY - window.minY) * columns + Int(face.midX - window.minX)
        func spread(over distance: Int) -> CGRect? {
            var seen = [Bool](repeating: false, count: columns * rows)
            seen[start] = true
            var waiting = [start]
            var (left, right, top, bottom) = (columns, 0, rows, 0)
            while let pixel = waiting.popLast() {
                let (row, column) = (pixel / columns, pixel % columns)
                (left, right, top, bottom) = (min(left, column), max(right, column), min(top, row), max(bottom, row))
                let around = [column > 0 ? pixel - 1 : nil, column < columns - 1 ? pixel + 1 : nil, row > 0 ? pixel - columns : nil, row < rows - 1 ? pixel + columns : nil]
                for case let next? in around where !seen[next] && patch.distance(next) > distance {
                    seen[next] = true
                    waiting.append(next)
                }
            }
            // Reaching the edge of the window means the face is part of something bigger.
            guard left > 0, top > 0, right < columns - 1, bottom < rows - 1 else { return nil }
            let picture = CGRect(x: window.minX + CGFloat(left), y: window.minY + CGFloat(top), width: CGFloat(right - left + 1), height: CGFloat(bottom - top + 1))
            let shape = picture.width / picture.height
            return shape > 0.8 && shape < 1.25 ? picture : nil
        }
        // The fine measure takes in all of a pale photo, but can run on along a faint
        // shadow or outline around it. Then the coarser one, as for text, still finds it.
        return spread(over: photoDistance) ?? spread(over: PlainPatch.contentDistance)
    }
}
