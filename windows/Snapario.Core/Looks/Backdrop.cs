namespace Snapario.Core;

/// <summary>Three numbers that add and scale together, as Swift's SIMD3 does.</summary>
internal readonly record struct Vec3(double X, double Y, double Z)
{
    public static readonly Vec3 Zero = new(0, 0, 0);

    public double this[int index] => index switch { 0 => X, 1 => Y, _ => Z };

    public double Min => Math.Min(X, Math.Min(Y, Z));
    public double Max => Math.Max(X, Math.Max(Y, Z));

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator /(Vec3 a, double s) => new(a.X / s, a.Y / s, a.Z / s);
}

/// <summary>
/// A colour by how it looks: its lightness, how strong it is and its hue, in turns. Mixing two
/// of these keeps them clean, where mixing plain RGB turns orange into brown and blue into grey.
/// </summary>
public record struct Tint(double Lightness, double Chroma, double Hue)
{
    /// <summary>From sRGB, each channel 0 to 1.</summary>
    public static Tint FromRgb(double red, double green, double blue)
    {
        static double Linear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        double r = Linear(red), g = Linear(green), b = Linear(blue);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var c = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        return new Tint(0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s,
                        double.Hypot(a, c), Math.Atan2(c, a) / (2 * Math.PI));
    }

    public static Tint FromHex(uint hex) =>
        FromRgb((double)(hex >> 16 & 255) / 255, (double)(hex >> 8 & 255) / 255, (double)(hex & 255) / 255);

    /// <summary>OKLab, the space the mixing is done in.</summary>
    internal readonly Vec3 Lab =>
        new(Lightness, Chroma * Math.Cos(2 * Math.PI * Hue), Chroma * Math.Sin(2 * Math.PI * Hue));

    /// <summary>Linear sRGB, which may fall outside 0 to 1.</summary>
    internal static Vec3 Linear(Vec3 lab)
    {
        var l = Math.Pow(lab.X + 0.3963377774 * lab.Y + 0.2158037573 * lab.Z, 3);
        var m = Math.Pow(lab.X - 0.1055613458 * lab.Y - 0.0638541728 * lab.Z, 3);
        var s = Math.Pow(lab.X - 0.0894841775 * lab.Y - 1.2914855480 * lab.Z, 3);
        return new Vec3(4.0767416621 * l - 3.3077115913 * m + 0.2309699292 * s,
                        -1.2684380046 * l + 2.6097574011 * m - 0.3413193965 * s,
                        -0.0041960863 * l - 0.7034186147 * m + 1.7076147010 * s);
    }

    /// <summary>
    /// The same lightness and hue, only as strong as a screen can show. Clipping the channels
    /// instead would shift the hue.
    /// </summary>
    internal readonly Tint Shown
    {
        get
        {
            var self = this;
            bool Fits(double chroma)
            {
                var c = Linear(new Tint(self.Lightness, chroma, self.Hue).Lab);
                return c.Min >= -0.0005 && c.Max <= 1.0005;
            }
            if (Fits(Chroma)) return this;
            double low = 0, high = Chroma;
            for (var i = 0; i < 12; i++)
            {
                var middle = (low + high) / 2;
                if (Fits(middle)) low = middle; else high = middle;
            }
            return new Tint(Lightness, low, Hue);
        }
    }
}

/// <summary>
/// Colours that run into one another behind a framed picture, under sheets that overlap. The
/// picture covers the middle, so what matters is what shows round the edges.
/// </summary>
public readonly record struct Backdrop
{
    internal readonly record struct Spot(double X, double Y, Tint Tint, Tint Lit);

    /// <summary>Everything within a wavy ring, lying on the larger ones.</summary>
    internal readonly record struct Sheet(double Radius, double Phase);

    /// <summary>
    /// Four bytes a pixel, rows from the top, to show only within the outline. Without one it
    /// covers everything. Outlines are from the top left, each 0 to 1.
    /// </summary>
    public readonly record struct Layer(Point[]? Outline, byte[] Pixels);

    readonly Spot[] spots;
    /// <summary>Largest first. A named background has none.</summary>
    readonly Sheet[] sheets;
    /// <summary>From the edge of one sheet to the next.</summary>
    readonly double sheetWidth;
    /// <summary>How much darker a sheet is right beside the next one.</summary>
    readonly double shading;
    /// <summary>The point the sheets are rings round.</summary>
    readonly (double X, double Y) origin;
    /// <summary>How far each colour reaches before the next takes over.</summary>
    readonly double reach;
    /// <summary>Where the bends in the colour fall, so two pictures do not get the same ones.</summary>
    readonly double phase;

    /// <summary>Colours from one corner to the opposite one.</summary>
    public Backdrop(IReadOnlyList<uint> ramp)
    {
        var last = (double)Math.Max(ramp.Count - 1, 1);
        spots = ramp.Select((hex, i) => new Spot(i / last, i / last, Tint.FromHex(hex), Tint.FromHex(hex))).ToArray();
        sheets = [];
        sheetWidth = 1;
        shading = 0;
        origin = (0, 0);
        reach = 0.7 / last;
        phase = (ramp.Count > 0 ? (double)ramp[0] : 0) % 6;
    }

    /// <summary>
    /// Colours that go with a picture: its own hue, the second one in it and the hues between.
    /// The more goes on in the picture, the less goes on behind it: closer hues, softer light and
    /// fewer sheets than <paramref name="room"/> allows. A dark picture gets deeper colours, so it does not sit on
    /// pale ones, and <paramref name="deep"/> makes them deep for any picture.
    /// </summary>
    public Backdrop(AdaptivePalette palette, bool deep = false, int room = MostSheets)
    {
        var busy = palette.Busyness;
        var depth = deep ? 1 : 0.75 * Math.Min(1, Math.Max(0, 1 - palette.Brightness / 0.4));
        static double Turn(double hue) => hue - hue.Rounded();
        var main = palette.TintHue;
        var toSecond = Turn(palette.SecondTintHue - main);
        // Two hues close together look like one flat colour, so they are drawn further apart. How
        // far still depends on the picture, or every one of the same hue would look the same.
        var travel = (toSecond < 0 ? -1 : 1) * (0.17 + 0.66 * Math.Abs(toSecond)) * (1 - 0.55 * busy);
        // Light leans to yellow and shade leans away from it, as in daylight. The other way
        // round, the shade of an orange is brown and that of a yellow is mud.
        const double yellow = 0.3;
        var start = main - travel * 0.15;
        var end = main + travel * 0.85;
        var lightFirst = Math.Abs(Turn(start - yellow)) < Math.Abs(Turn(end - yellow));
        var light = lightFirst ? start : end;
        var across = lightFirst ? travel : -travel;
        // Neutral pages get softer colour than pictures that are full of it.
        var strength = (0.8 + 0.2 * palette.Intensity) * (1 - 0.28 * busy);
        // The strongest colour goes to the upper corner nearest the colour in the picture.
        // The lower edge stays light enough for the footer's dark type.
        var left = palette.Center.X < 0.5;
        Spot MakeSpot(double x, double y, double shade, double lightness0, double chroma)
        {
            Tint MakeTint(double shade, double lightness, double chroma)
            {
                var hue = light + across * shade;
                // Yellow is only clean when it is light. Any darker, it is khaki.
                var yellowness = Math.Max(0, 1 - Math.Abs(Turn(hue - yellow)) / 0.14);
                var lift = 0.8 * yellowness * Math.Max(0, 0.9 - lightness);
                var drop = depth * (0.08 + 0.17 * shade) * Math.Max(0, 1 - 1.15 * y) * (1 - yellowness);
                return new Tint(lightness + lift - drop, chroma * strength, hue).Shown;
            }
            var lightness = lightness0 + (0.86 - lightness0) * 0.65 * busy;
            return new Spot(left ? x : 1 - x, y, MakeTint(shade, lightness, chroma),
                MakeTint(shade - 0.25, Math.Min(0.95, lightness + 0.16 - 0.06 * y - 0.06 * busy), chroma * 0.75));
        }
        spots =
        [
            MakeSpot(0, 0, 1, 0.64, 0.21),
            MakeSpot(0.55, 0, 0.75, 0.69, 0.19),
            MakeSpot(1, 0.05, 0.3, 0.76, 0.17),
            MakeSpot(1, 0.7, 0.1, 0.80, 0.16),
            MakeSpot(0.55, 1, 0.45, 0.83, 0.13),
            MakeSpot(0, 0.85, 0.85, 0.81, 0.14),
        ];
        reach = 0.4;
        var bend = palette.Center.X + palette.Center.Y;
        phase = bend * 5 + palette.Intensity * 3 + main * 6;
        // The sheets rise from below the other side and stop short of the strongest corner.
        var aside = 1.02 + 0.13 * Math.Sin(phase * 2);
        origin = (left ? aside : 1 - aside, 1.2);
        var count = (int)(room * (1 - 0.5 * busy)).Rounded();
        // Fewer sheets are further apart, so they still cross the whole canvas.
        var width = 1.2 / Math.Max(count, 1);
        var largest = double.Hypot(aside, 1.2) - width * 2 / 3;
        var madeSheets = new Sheet[Math.Max(count, 0)];
        for (var i = 0; i < madeSheets.Length; i++)
            madeSheets[i] = new Sheet(largest - width * i, phase + 0.7 * i);
        sheets = madeSheets;
        sheetWidth = width;
        shading = 0.14 * (1 - 0.5 * busy);
    }

    public const int MostSheets = 3;

    /// <summary>
    /// How many sheets suit a canvas this many pixels on its shorter side. Round a button they
    /// are only noise in a thin margin, so it gets none, and a small card gets one or two.
    /// </summary>
    public static int SheetCount(double shortSide) =>
        Math.Min(MostSheets, Math.Max(0, (int)(shortSide / 160) - 1));

    /// <summary>How far from the origin the edge of a sheet is in this direction.</summary>
    static double Edge(Sheet sheet, double angle, double flow) =>
        sheet.Radius + flow * (0.2 * Math.Sin(2 * angle + sheet.Phase) + 0.06 * Math.Sin(4 * angle - 2 * sheet.Phase));

    /// <summary>
    /// From the back to the front. <paramref name="flow"/> bends the colours and the edges, from 0 for straight
    /// blends and plain arcs to 1.
    /// </summary>
    public Layer[] Layers(int side, double flow)
    {
        var layers = new List<Layer> { new(null, Pixels(side, flow, null)) };
        for (var index = 0; index < sheets.Length; index++)
        {
            // Close enough together to stay round when a long page stretches them.
            var outline = new Point[1440];
            for (var step = 0; step < outline.Length; step++)
            {
                var angle = step / 720.0 * Math.PI;
                var away = Edge(sheets[index], angle, flow);
                outline[step] = new Point(origin.X + away * Math.Cos(angle), origin.Y + away * Math.Sin(angle));
            }
            layers.Add(new Layer(outline, Pixels(side, flow, index)));
        }
        return layers.ToArray();
    }

    /// <summary>One sheet, or what lies under them all.</summary>
    byte[] Pixels(int side, double flow, int? index)
    {
        var body = spots.Select(s => s.Tint.Lab).ToArray();
        var lit = spots.Select(s => s.Lit.Lab).ToArray();
        Sheet? sheet = index is int chosen ? sheets[chosen] : null;
        var next = index is int n ? n + 1 : 0;
        Sheet? above = next < sheets.Length ? sheets[next] : null;
        var phase = sheet?.Phase ?? this.phase;
        var bytes = new byte[side * side * 4];
        Array.Fill(bytes, (byte)255);
        for (var row = 0; row < side; row++)
        {
            var v = (row + 0.5) / side;
            for (var column = 0; column < side; column++)
            {
                var u = (column + 0.5) / side;
                var x = u + flow * (0.34 * Math.Sin(4.2 * v + phase) + 0.12 * Math.Sin(7.5 * v - 3 * u + 2 * phase));
                var y = v + flow * (0.34 * Math.Sin(3.8 * u - phase) + 0.12 * Math.Cos(6.5 * u + 3 * v + phase));
                var angle = Math.Atan2(v - origin.Y, u - origin.X);
                var away = double.Hypot(u - origin.X, v - origin.Y);
                // Light falls along the sheet's own edge, and the next one shades it. Without any
                // sheets it is even, which keeps a small canvas calm.
                var glow = sheet is Sheet s
                    ? Math.Exp(-2.4 * Math.Max(0, Edge(s, angle, flow) - away) / sheetWidth)
                    : sheets.Length == 0 ? 0.5 : 0;
                var shade = above is Sheet a ? Math.Exp(-Math.Max(0, away - Edge(a, angle, flow)) / 0.035) : 0;
                var mixed = Vec3.Zero;
                var total = 0.0;
                for (var i = 0; i < spots.Length; i++)
                {
                    double dx = x - spots[i].X, dy = y - spots[i].Y;
                    var weight = Math.Exp(-(dx * dx + dy * dy) / (reach * reach));
                    mixed += (body[i] + (lit[i] - body[i]) * glow) * weight;
                    total += weight;
                }
                mixed /= total;
                mixed = mixed with { X = mixed.X * (1 - shading * (1 - 0.65 * v) * shade) };
                var color = Tint.Linear(mixed);
                var at = (row * side + column) * 4;
                for (var channel = 0; channel < 3; channel++)
                {
                    var c = Math.Min(1, Math.Max(0, color[channel]));
                    bytes[at + channel] = (byte)(255 * (c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055) + 0.5);
                }
            }
        }
        return bytes;
    }
}
