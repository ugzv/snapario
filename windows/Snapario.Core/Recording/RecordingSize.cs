namespace Snapario.Core;

/// <summary>The size a recording is made at.</summary>
public static class RecordingSize
{
    /// <summary>The largest picture the H.264 encoder takes, long side by short side.</summary>
    internal static readonly Size Limit = new(4096, 2304);

    /// <summary>
    /// Pixels for recording an area of <paramref name="points"/> on a screen with <paramref name="scale"/> pixels to a point:
    /// the screen's own pixels when they fit. Any other size redraws the text between
    /// pixels, which blurs it and takes more bits to store. Past the limit it is one pixel
    /// to a point, and only past that something smaller.
    /// </summary>
    public static Size Pixels(Size points, double scale)
    {
        double @long = Math.Max(points.Width, points.Height), @short = Math.Min(points.Width, points.Height);
        if (!(@long > 0 && @short > 0)) return Size.Zero;
        var most = Math.Min(Limit.Width / @long, Limit.Height / @short);
        var factor = scale <= most ? scale : Math.Min(1, most);
        // The video format takes even sizes only.
        return new Size((int)(points.Width * factor / 2) * 2, (int)(points.Height * factor / 2) * 2);
    }
}
