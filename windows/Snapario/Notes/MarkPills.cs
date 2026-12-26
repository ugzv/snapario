using Snapario.Capture;
using Snapario.Core;
using Tools = Snapario.Notes.MarkupModel.Tools;

namespace Snapario.Notes;

/// <summary>The choices of the marking tools, the same while capturing and in the editor.</summary>
static class MarkPills
{
    /// <summary>The tools that are also there while capturing.</summary>
    public static readonly Tools[] Shared = [Tools.Mark, Tools.Arrow, Tools.Pencil, Tools.Hide];

    public static string Title(this Tools tool) => tool == Tools.Hide ? "Vanish" : tool.ToString();

    /// <summary>What a click does with Vanish, before anything is hidden.</summary>
    public static string VanishHint(bool erases) => erases ? "Click anything to make it vanish." : "Click anything to cover it.";

    public static Glyph Glyph(this Tools tool) => tool switch
    {
        Tools.Mark => Core.Glyph.Box,
        Tools.Arrow => Core.Glyph.Arrow,
        Tools.Pencil => Core.Glyph.Pencil,
        Tools.Hide => Core.Glyph.Wand,
        Tools.Crop => Core.Glyph.Crop,
        _ => Core.Glyph.Picture,
    };

    /// <summary>The names of the colors in <see cref="Marker.Palette"/>.</summary>
    public static readonly string[] Colors = ["Red", "Blue", "Purple", "Green", "Pink"];
}

/// <summary>
/// The pencil's line under way. Held still at its end, a rough line or circle becomes a clean
/// one; going on from there takes that back.
/// </summary>
sealed class PencilLine
{
    readonly List<Point> points = [];
    Point[]? tidied;
    readonly Pause holding = new();

    /// <summary>The line as it would be left now.</summary>
    public Point[] Line => tidied ?? [.. points];

    /// <summary>Whether it went far enough to be a line and not a click.</summary>
    public bool IsLine
    {
        get
        {
            var box = Pencil.Bounds(Line);
            return Math.Max(box.Width, box.Height) >= MarkupModel.ShortestDrag;
        }
    }

    public void Begin(Point at)
    {
        Stop();
        points.Clear();
        points.Add(at);
        tidied = null;
    }

    public void Stop() => holding.Cancel();

    /// <summary><paramref name="onTidy"/> is called when holding still made it clean.</summary>
    public void Move(Point to, Rect picture, bool tidying, Action onTidy)
    {
        if (points.Count == 0) return;
        var point = new Point(Math.Clamp(to.X, picture.MinX, picture.MaxX), Math.Clamp(to.Y, picture.MinY, picture.MaxY));
        var moved = point.DistanceTo(points[^1]);
        if (tidied is not null)
        {
            if (moved <= 12) return;
            tidied = null;
        }
        if (moved < 1.5) return;
        points.Add(point);
        Stop();
        if (!tidying) return;
        holding.Then(380, () =>
        {
            if (Pencil.Tidied(points) is not { } clean) return;
            tidied = [.. clean];
            onTidy();
        });
    }
}
