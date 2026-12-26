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
    /// <param name="Lean">How far it leans toward the accent, from 0 for the back.</param>
    internal readonly record struct Sheet(double Radius, double Phase, double Lean);

    /// <summary>
    /// Red, green, blue and alpha of each pixel, rows from the top, to show only within the outline.
    /// Without one it covers everything. Outlines are from the top left, each 0 to 1. The colours are
    /// finer than a screen's, as they are scaled up a long way, where whole shades would show as blocks.
    /// </summary>
    public readonly record struct Layer(Point[]? Outline, ushort[] Pixels);

    readonly Spot[] spots;
    /// <summary>Largest first. A named background has none.</summary>
    readonly Sheet[] sheets;
    /// <summary>From the edge of one sheet to the next.</summary>
    readonly double sheetWidth;
    /// <summary>How much darker a sheet is right beside the next one.</summary>
    readonly double shading;
    /// <summary>How much the edges of the sheets wave.</summary>
    readonly double swing;
    /// <summary>The colour the sheets lean toward as they come forward.</summary>
    readonly Vec3? front;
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
        // The picture's own hue holds the middle of the blend. Its neighbours go most of the way
        // to the second hue, and further than that when the two are close: one hue alone looks
        // flat. How far still depends on the picture, or every one of a hue would look the same.
        var span = (0.13 + 0.5 * Math.Abs(toSecond)) * (1 - 0.5 * busy);
        var toward = toSecond < 0 ? -1.0 : 1.0;
        double start = main - toward * span * 0.35, end = main + toward * span * 0.65;
        // Light leans to yellow and shade leans away from it, as in daylight. The other way
        // round, the shade of an orange is brown and that of a yellow is mud.
        const double yellow = 0.3;
        var lightFirst = Math.Abs(Turn(start - yellow)) < Math.Abs(Turn(end - yellow));
        double light = lightFirst ? start : end, across = lightFirst ? end - start : start - end;
        // Leather and cream get softer colour than a blue button, and a photo softer than a page.
        var vivid = Math.Min(1, palette.Vividness / 0.6);
        var strength = (0.66 + 0.14 * palette.Intensity + 0.2 * vivid) * (1 - 0.28 * busy);
        // The strongest colour goes to the upper corner nearest the colour in the picture.
        // The lower edge stays light enough for the footer's dark type.
        var left = palette.Center.X < 0.5;
        // The accent takes the lower corner across from the strongest colour.
        var accent = palette.AccentTintHue;
        Spot MakeSpot(double x, double y, double shade, double lightness0, double chroma, double? hue0 = null)
        {
            Tint MakeTint(double shade, double lightness, double chroma)
            {
                var hue = hue0 ?? light + across * shade;
                // Yellow is only clean when it is light. Any darker, it is khaki.
                var yellowness = Math.Max(0, 1 - Math.Abs(Turn(hue - yellow)) / 0.14);
                var lift = 0.8 * yellowness * Math.Max(0, 0.9 - lightness);
                var drop = depth * (0.08 + 0.17 * shade) * Math.Max(0, 1 - 1.15 * y) * (1 - yellowness);
                // Deep, and still a colour once a fold shades it.
                return new Tint(Math.Max(deep ? 0.36 : 0.5, lightness + lift - drop), chroma * strength, hue).Shown;
            }
            var lightness = lightness0 + (0.86 - lightness0) * 0.65 * busy;
            // A fold catches the light in colour: a little lighter and no paler.
            return new Spot(left ? x : 1 - x, y, MakeTint(shade, lightness, chroma),
                MakeTint(shade - 0.2, Math.Min(0.94, lightness + 0.07 - 0.05 * y), chroma * 1.05));
        }
        spots =
        [
            MakeSpot(0, 0, 1, 0.55, 0.23),
            MakeSpot(0.55, 0, 0.72, 0.62, 0.21),
            MakeSpot(1, 0.05, 0.4, 0.72, 0.18),
            accent is double low ? MakeSpot(1, 0.72, 0.12, 0.78, 0.19, low) : MakeSpot(1, 0.7, 0.12, 0.83, 0.13),
            accent is double edge ? MakeSpot(0.62, 1, 0.3, 0.87, 0.12, edge) : MakeSpot(0.55, 1, 0.3, 0.88, 0.09),
            MakeSpot(0, 0.85, 0.6, 0.84, 0.12),
        ];
        reach = 0.4;
        var bend = palette.Center.X + palette.Center.Y;
        phase = bend * 5 + palette.Intensity * 3 + main * 6;
        // The sheets rise from below the other side and stop short of the strongest corner.
        var aside = 1.02 + 0.13 * Math.Sin(phase * 2);
        origin = (left ? aside : 1 - aside, 1.2);
        var count = (int)(room * (1 - 0.5 * busy)).Rounded();
        // The largest leaves the far corner bare and the smallest is still a hill, not a bump at
        // the lower edge. Fewer are further apart, so they still cross the whole canvas.
        var gap = count > 1 ? 0.58 / (count - 1) : 0.5;
        var largest = double.Hypot(aside, 1.2) - (count > 1 ? 0.45 : 0.6);
        // Each sheet further forward takes more of the accent, so the second colour shows in
        // the folds and not only in its corner.
        var madeSheets = new Sheet[Math.Max(count, 0)];
        for (var i = 0; i < madeSheets.Length; i++)
            madeSheets[i] = new Sheet(largest - gap * i, phase + 0.7 * i, 0.5 * (i + 1) / count);
        sheets = madeSheets;
        front = accent is null ? null : spots[3].Lit.Lab;
        sheetWidth = Math.Min(gap, 0.4);
        shading = 0.2 * (1 - 0.5 * busy);
        // A calm page of straight lines gets bold, sweeping folds; a busy photo gentle ones.
        swing = 0.26 - 0.14 * busy;
    }

    public const int MostSheets = 3;

    /// <summary>
    /// How many sheets suit a canvas this many pixels on its shorter side. Round a button they
    /// are only noise in a thin margin, so it gets none, and a small card gets one or two.
    /// </summary>
    public static int SheetCount(double shortSide) =>
        Math.Min(MostSheets, Math.Max(0, (int)(shortSide / 160) - 1));

    /// <summary>How far from the origin the edge of a sheet is in this direction.</summary>
    double Edge(Sheet sheet, double angle, double flow) =>
        sheet.Radius + flow * (swing * Math.Sin(2 * angle + sheet.Phase) + 0.3 * swing * Math.Sin(4 * angle - 2 * sheet.Phase));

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
    ushort[] Pixels(int side, double flow, int? index)
    {
        var body = spots.Select(s => s.Tint.Lab).ToArray();
        var lit = spots.Select(s => s.Lit.Lab).ToArray();
        Sheet? sheet = index is int chosen ? sheets[chosen] : null;
        var next = index is int n ? n + 1 : 0;
        Sheet? above = next < sheets.Length ? sheets[next] : null;
        var phase = sheet?.Phase ?? this.phase;
        var shades = new ushort[side * side * 4];
        Array.Fill(shades, ushort.MaxValue);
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
                var shade = 0.0;
                if (above is Sheet a)
                {
                    // Close under the fold and soft further out, as a sheet lying on another.
                    var gone = Math.Max(0, away - Edge(a, angle, flow));
                    shade = 0.6 * Math.Exp(-gone / 0.03) + 0.4 * Math.Exp(-gone / 0.13);
                }
                var mixed = Vec3.Zero;
                double total = 0, strength = 0;
                for (var i = 0; i < spots.Length; i++)
                {
                    double dx = x - spots[i].X, dy = y - spots[i].Y;
                    var weight = Math.Exp(-(dx * dx + dy * dy) / (reach * reach));
                    var spot = body[i] + (lit[i] - body[i]) * glow;
                    mixed += spot * weight;
                    strength += double.Hypot(spot.Y, spot.Z) * weight;
                    total += weight;
                }
                mixed /= total;
                strength /= total;
                if (front is Vec3 accent && sheet is Sheet leaning)
                {
                    var lean = leaning.Lean * (0.35 + 0.65 * glow);
                    strength = strength * (1 - lean) + double.Hypot(accent.Y, accent.Z) * lean;
                    mixed += (accent - mixed) * lean;
                }
                // Where far-apart hues meet they cancel out to grey. Turn what they lose into
                // light instead, so blue and yellow meet in a bright seam rather than mud.
                var lost = strength - double.Hypot(mixed.Y, mixed.Z);
                var lightness = Math.Min(0.97, mixed.X + 0.9 * lost);
                mixed = mixed with { X = lightness * (1 - shading * (1 - 0.65 * v) * shade) };
                var color = Tint.Linear(mixed);
                var at = (row * side + column) * 4;
                for (var channel = 0; channel < 3; channel++)
                {
                    var c = Math.Min(1, Math.Max(0, color[channel]));
                    shades[at + channel] = (ushort)(65535 * (c <= 0.0031308 ? 12.92 * c : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055) + 0.5);
                }
            }
        }
        return shades;
    }
}
