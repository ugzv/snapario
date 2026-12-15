using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// Lays pictures out in a set number of rows that fill the width edge to edge, like a photo
/// grid. <see cref="Cells.Row"/> sizes the cells of each row. Its children are <see cref="ItemCell"/>s.
/// </summary>
sealed class JustifiedPanel : Panel
{
    int rows = 1;
    double tallestRow = 176;
    double spacing = 5;

    public int Rows { get => rows; set { if (rows != value) { rows = value; InvalidateMeasure(); } } }
    /// <summary>Rows never grow past this, so one or two narrow pictures do not balloon.</summary>
    public double TallestRow { get => tallestRow; set { if (tallestRow != value) { tallestRow = value; InvalidateMeasure(); } } }
    public double Spacing { get => spacing; set { if (spacing != value) { spacing = value; InvalidateMeasure(); } } }

    List<Rect> Frames(double width)
    {
        var frames = new List<Rect>();
        if (!(width > 0)) return frames;
        var shapes = Children.Select(c => c is ItemCell cell ? cell.Shape : new CellShape(1)).ToList();
        var y = 0.0;
        var first = 0;
        foreach (var count in Cells.RowCounts(shapes, Rows))
        {
            var row = Cells.Row(shapes.GetRange(first, count), width, TallestRow, Spacing);
            frames.AddRange(row.Select(f => f.Offset(0, y)));
            y += (row.Length > 0 ? row[0].Height : 0) + Spacing;
            first += count;
        }
        return frames;
    }

    protected override Windows.Foundation.Size MeasureOverride(Windows.Foundation.Size available)
    {
        var width = double.IsInfinity(available.Width) ? 0 : available.Width;
        var frames = Frames(width);
        for (var i = 0; i < Children.Count && i < frames.Count; i++)
            Children[i].Measure(new Windows.Foundation.Size(frames[i].Width, frames[i].Height));
        return new Windows.Foundation.Size(width, frames.Count == 0 ? 0 : frames.Max(f => f.MaxY));
    }

    protected override Windows.Foundation.Size ArrangeOverride(Windows.Foundation.Size final)
    {
        var frames = Frames(final.Width);
        for (var i = 0; i < Children.Count && i < frames.Count; i++) Children[i].Arrange(Ui.ToXaml(frames[i]));
        return final;
    }
}
