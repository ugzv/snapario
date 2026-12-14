import CoreGraphics
import Foundation
import Testing
@testable import SnaparioCore

private let cell = CGSize(width: 200, height: 100)

private func shape(_ width: CGFloat, _ height: CGFloat, known: Bool = true) -> CellShape {
    CellShape(aspect: width / height, trueSize: known ? CGSize(width: width, height: height) : nil)
}

private let frameCases: [(String, CellShape, CGSize, CGRect)] = [
    // Prevents: a picture stretched out of shape to match its cell.
    ("same shape fills the cell", shape(800, 400), cell, CGRect(x: 0, y: 0, width: 200, height: 100)),
    // Prevents: a wide strip blown up to the cell's height, which made it blurry.
    ("small strip keeps its true size", shape(700, 50), cell, CGRect(x: 0, y: 25, width: 700, height: 50)),
    // Prevents: a small picture stretched to fill a big cell.
    ("small picture sits in the middle", shape(80, 40), cell, CGRect(x: 60, y: 30, width: 80, height: 40)),
    // Prevents: a long page showing its middle and not its top.
    ("tall picture keeps its top", shape(400, 4000), cell, CGRect(x: 0, y: 0, width: 200, height: 2000)),
    // Prevents: a wide picture showing its middle and not where its lines start.
    ("wide picture keeps its left", shape(4000, 400), cell, CGRect(x: 0, y: 0, width: 1000, height: 100)),
    // Prevents: a video or document, whose size is not on file, left uncovered or misplaced.
    ("unknown size covers the cell", shape(16, 9, known: false), cell, CGRect(x: 0, y: 0, width: 200, height: 112.5)),
]

@Test(arguments: frameCases)
func pictureFrame(name: String, shape: CellShape, cell: CGSize, expected: CGRect) {
    let frame = Cells.frame(of: shape, in: cell)
    #expect(abs(frame.minX - expected.minX) < 0.01 && abs(frame.minY - expected.minY) < 0.01, "\(name)")
    #expect(abs(frame.width - expected.width) < 0.01 && abs(frame.height - expected.height) < 0.01, "\(name)")
}

private let widest = Cells.aspectLimits.upperBound
private let narrowest = Cells.aspectLimits.lowerBound

/// Each case: the pictures, and the size expected for each cell in a row 240 wide, at most
/// 120 tall, with gaps of 4.
private let rowCases: [(String, [CellShape], [CGSize])] = [
    // Prevents: a row that does not reach both edges.
    ("two pictures share the width", [shape(1000, 1000), shape(1000, 1000)], [CGSize(width: 118, height: 118), CGSize(width: 118, height: 118)]),
    // Prevents: a lone screenshot stopping just short of the row's edge, a lopsided margin.
    ("row just short of the width fills it", [shape(1800, 1000)], [CGSize(width: 240, height: 120)]),
    // Prevents: filling that margin by stretching a picture past its true size.
    ("filling never passes true size", [shape(216, 120)], [CGSize(width: 216, height: 120)]),
    // Prevents: one narrow picture growing as tall as the row is wide.
    ("row stops at its tallest", [shape(1000, 1000)], [CGSize(width: 120, height: 120)]),
    // Prevents: an extreme picture getting a sliver of a cell or a whole row to itself.
    ("extreme shapes stay within limits", [shape(300, 3000), shape(1000, 1000)],
     [CGSize(width: narrowest * 120, height: 120), CGSize(width: 120, height: 120)]),
    // Prevents: a cell taller than its small picture, which stretched it or left bands.
    ("small picture gets a small row", [shape(180, 60)], [CGSize(width: 180, height: 60)]),
    // Prevents: a thin strip shown as a narrow cell with the row's width unused.
    ("strip takes the spare width", [shape(900, 60)], [CGSize(width: 240, height: 60)]),
    // Prevents: a cell too short for the buttons shown on a picture.
    ("tiny picture keeps a usable row", [shape(40, 10)], [CGSize(width: Cells.minRowHeight * widest, height: Cells.minRowHeight)]),
    // Prevents: one small picture shrinking the big ones beside it.
    ("big neighbour sets the height", [shape(40, 20), shape(1000, 1000)],
     [CGSize(width: 236.0 / 3 * 2, height: 236.0 / 3), CGSize(width: 236.0 / 3, height: 236.0 / 3)]),
]

@Test(arguments: rowCases)
func rowCells(name: String, shapes: [CellShape], expected: [CGSize]) {
    let frames = Cells.row(shapes, width: 240, maxHeight: 120, spacing: 4)
    #expect(frames.count == expected.count, "\(name)")
    for (frame, size) in zip(frames, expected) {
        #expect(abs(frame.width - size.width) < 0.01 && abs(frame.height - size.height) < 0.01, "\(name)")
    }
    // Prevents: cells that overlap or spill out of the row.
    for (left, right) in zip(frames, frames.dropFirst()) { #expect(abs(right.minX - left.maxX - 4) < 0.01, "\(name)") }
    #expect((frames.last?.maxX ?? 0) <= 240.01, "\(name)")
}

// A full first row, and a shorter second row that leaves room on its right. Y grows down.
private let grid = [
    CGRect(x: 0, y: 0, width: 100, height: 50), CGRect(x: 105, y: 0, width: 95, height: 50),
    CGRect(x: 0, y: 55, width: 80, height: 40),
]

private let pointerCases: [(String, CGPoint, Int?)] = [
    ("on a picture", CGPoint(x: 150, y: 20), 1),
    // Prevents: the whole set lighting up each time the pointer crosses a gap.
    ("gap between pictures", CGPoint(x: 102, y: 20), 0),
    ("gap between rows", CGPoint(x: 150, y: 52), 1),
    // Prevents: the whole set lighting up beside a shorter last row.
    ("room beside a short row", CGPoint(x: 180, y: 80), 2),
    ("margin under the pictures", CGPoint(x: 40, y: 104), 2),
    ("raised edge below the heading", CGPoint(x: 150, y: -grid[1].height * (Cells.lift - 1) / 2), 1),
    // The heading is where the whole set is meant.
    ("above the pictures", CGPoint(x: 40, y: -10), nil),
]

@Test(arguments: pointerCases)
func pointerCell(name: String, point: CGPoint, expected: Int?) {
    #expect(Cells.cell(at: point, in: grid, yUp: false) == expected, "\(name)")
}

@Test func pointerCellWithYUpTreatsTheTopAsLargestY() {
    let flipped = grid.map { CGRect(x: $0.minX, y: 100 - $0.maxY, width: $0.width, height: $0.height) }
    let gap = flipped[0].maxY + Cells.headingGap
    #expect(Cells.cell(at: CGPoint(x: 40, y: gap), in: flipped, yUp: true) == 0)
    #expect(Cells.cell(at: CGPoint(x: 40, y: 110), in: flipped, yUp: true) == nil)
    #expect(Cells.cell(at: CGPoint(x: 180, y: 20), in: flipped, yUp: true) == 2)
}

/// Prevents: a preview with too few pixels for the cell it ends up in, the cause of blur.
@Test(arguments: [0.05, 0.4, 1, 1.6, 2.4, 3.2, 14] as [CGFloat], [1, 2] as [CGFloat])
func previewCoversItsLargestCell(aspect: CGFloat, scale: CGFloat) {
    let largest = CGSize(width: 264, height: 132)
    let side = CGFloat(Cells.pixelSide(aspect: aspect, largestCell: largest, scale: scale))
    let pixels = CGSize(width: aspect >= 1 ? side : side * aspect, height: aspect >= 1 ? side / aspect : side)
    let lone = Cells.row([CellShape(aspect: aspect)], width: largest.width, maxHeight: largest.height, spacing: 0)[0].size
    let drawn = Cells.frame(of: CellShape(aspect: aspect), in: lone)
    let capped = side >= CGFloat(Cells.maxPixelSide)
    #expect(capped || pixels.width >= drawn.width * Cells.lift * scale - 1)
    #expect(capped || pixels.height >= drawn.height * Cells.lift * scale - 1)
}

@Test("Every row of a set gets a picture, and the rows come out about equally wide", arguments: [
    (aspects: [1, 1, 1, 1], rows: 2, expected: [2, 2]),
    (aspects: [2, 1, 1], rows: 2, expected: [1, 2]),
    // The wide one takes more than its share, but the last row is never left empty.
    (aspects: [1, 1, 2.4], rows: 3, expected: [1, 1, 1]),
    (aspects: [1, 1], rows: 5, expected: [1, 1]),
    (aspects: [], rows: 2, expected: [0]),
])
func rowsOfASet(aspects: [CGFloat], rows: Int, expected: [Int]) {
    #expect(Cells.rowCounts(aspects.map { CellShape(aspect: $0) }, rows: rows) == expected)
}
