using System.Diagnostics;
using SkiaSharp;
using Snapario.Capture;
using Snapario.Core;
using Snapario.Platform;

namespace Snapario.Shelf;

/// <summary>
/// How a selection was let go, for the card that lifts off it. Counted from the top left of what
/// was taken, in desktop pixels.
/// </summary>
/// <param name="Hand">Where the hand was.</param>
/// <param name="Things">What was found in it: lines of writing, buttons, pictures.</param>
/// <param name="Corner">The corner radius of what was taken.</param>
/// <param name="Lines">The lines of writing alone, in reading order.</param>
sealed record Release(Point Hand, IReadOnlyList<Rect>? Things = null, double Corner = 0, IReadOnlyList<Rect>? Lines = null);

/// <summary>
/// A captured picture as a card: it comes off the page showing what was found in it, flies into
/// its cell and is set down there. The card is drawn with SkiaSharp into a see-through window that follows it, so it moves
/// at the display's rate whatever else the app is busy with. Everything counts in desktop pixels;
/// the sizes the Mac gives in points are multiplied by <c>scale</c>, the pixels in one point.
/// </summary>
sealed class FlightCard : IDisposable
{
    public const double LiftTime = 0.28;
    /// <summary>For the light to run over the picture. The shelf takes about as long to come up.</summary>
    public const double ShineTime = 0.44;
    public const double SetDownTime = 0.2;
    /// <summary>For the card to give way to the real cell, and the ripple round it to run out.</summary>
    public const double LeaveTime = 0.24;

    /// <summary>The longer side of a big capture once it is off the page, in points.</summary>
    const double HeldSide = 560;
    /// <summary>The corner of a cell on the shelf, in points.</summary>
    const double CellCorner = 7;
    /// <summary>How far the ripple spreads past the cell, in points.</summary>
    double Spread => weight == Flight.Weight.Heavy ? 13 : 9;
    /// <summary>More outlines than this are a flicker, not things.</summary>
    const int MostThings = 24;
    /// <summary>Seconds for the colours round the edge to go round once.</summary>
    const double TurnTime = 3.2;
    static readonly SKColor PrivateOrange = new(255, 84, 36);

    /// <summary>How the card looks at one moment of the flight.</summary>
    struct Look
    {
        public Rect Frame;
        /// <summary>Where the picture is drawn, from the card's top left.</summary>
        public Rect Picture;
        public double Corner, Edge;
        public SKColor EdgeColor, ShadeColor;
        public double Shade, Blur, Drop;

        public static Look Lerp(Look a, Look b, double t)
        {
            static double L(double x, double y, double u) => x + (y - x) * u;
            static Rect R(Rect x, Rect y, double u) => new(L(x.X, y.X, u), L(x.Y, y.Y, u), Math.Max(L(x.Width, y.Width, u), 0), Math.Max(L(x.Height, y.Height, u), 0));
            static byte Channel(byte a, byte b, double u) => (byte)Math.Clamp(L(a, b, u), 0, 255);
            static SKColor C(SKColor x, SKColor y, double u) => new(Channel(x.Red, y.Red, u), Channel(x.Green, y.Green, u), Channel(x.Blue, y.Blue, u), Channel(x.Alpha, y.Alpha, u));
            return new Look
            {
                Frame = R(a.Frame, b.Frame, t),
                Picture = R(a.Picture, b.Picture, t),
                Corner = Math.Max(L(a.Corner, b.Corner, t), 0),
                Edge = Math.Max(L(a.Edge, b.Edge, t), 0),
                EdgeColor = C(a.EdgeColor, b.EdgeColor, t),
                ShadeColor = C(a.ShadeColor, b.ShadeColor, t),
                Shade = Math.Clamp(L(a.Shade, b.Shade, t), 0, 1),
                Blur = Math.Max(L(a.Blur, b.Blur, t), 0),
                Drop = L(a.Drop, b.Drop, t),
            };
        }
    }

    sealed class Segment
    {
        public double Start, Length;
        public Func<double, double> Ease = null!;
        public Action<double> Apply = null!;
        public Action? Done;
        public bool Over;
    }

    readonly LayeredWindow layer;
    readonly SKImage picture;
    readonly double scale;
    /// <summary>What was captured, and the picture's whole rect there.</summary>
    readonly Rect area, whole;
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly List<Segment> segments = [];
    Animator.Job? master;
    Look look, landing;
    readonly Flight.Weight weight;
    double rotation, shrunk = 1, opacity = 1;
    (double X, double Y) pressed = (1, 1);
    Rect? rippleOver;
    double rippleStart = -1, takeoff = -1, glideTime = 1;
    /// <summary>What still changes on its own goes on until then.</summary>
    double busyUntil;
    SKColor rippleColor;
    readonly List<(Point At, double Birth, double Radius, SKColor Tint)> motes = [];
    Shining? shine;
    /// <summary>What a beat put on the picture, which rides along and is gone as it lands.</summary>
    readonly List<(Rect Box, double Birth, bool IsPrivate)> marks = [];
    /// <summary>How the corner at the hand comes up first: which way it is, and since when.</summary>
    (Point Way, double Start)? peel;
    /// <summary>What the cell says for a moment once the card is down.</summary>
    (string Words, bool Lock)? badge;
    bool badgeShown;
    bool disposed;
    readonly double heldScale, heldCorner;

    /// <summary>Once it is on its way, a beat that comes late is left out.</summary>
    public bool Flying => takeoff >= 0 || disposed;

    /// <summary>
    /// Puts the card exactly over what was captured, looking like the page itself. <paramref name="whole"/>
    /// is the picture's rect there, which is larger than <paramref name="area"/> when it has wallpaper
    /// round it: that margin comes into view as the card lifts.
    /// </summary>
    public FlightCard(LayeredWindow layer, PixelImage image, Rect area, Rect whole, double scale, double corner = 0, Flight.Weight weight = Flight.Weight.Normal)
    {
        this.weight = weight;
        this.layer = layer;
        this.area = area;
        this.whole = whole;
        this.scale = Math.Max(scale, 1);
        picture = image.ToSkImage();
        heldScale = weight == Flight.Weight.Light ? 1.08 : Math.Min(0.9, HeldSide * this.scale / Math.Max(Math.Max(whole.Width, whole.Height), 1));
        heldCorner = Math.Min(12 * this.scale, Math.Min(whole.Width, whole.Height) * heldScale / 6);
        look = new Look
        {
            Frame = area,
            Picture = new Rect(whole.X - area.X, whole.Y - area.Y, whole.Width, whole.Height),
            Corner = corner,
            EdgeColor = SKColors.White,
            ShadeColor = SKColors.Black,
        };
        Render();
    }

    double Now => clock.Elapsed.TotalSeconds;

    void Play(double seconds, Func<double, double> ease, Action<double> apply, Action? done = null)
    {
        segments.Add(new Segment { Start = Now, Length = Math.Max(seconds, 0.001), Ease = ease, Apply = apply, Done = done });
        Wake();
    }

    /// <summary>Draws frame after frame for as long as something moves. Once nothing does, the card is left as it is.</summary>
    void Wake()
    {
        if (master is not null && !master.Over) return;
        master = Animator.Run(2, t => { if (t > 0) Tick(); }, () => { if (Moving && !Calm.On) Wake(); });
    }

    /// <summary>The colours keep going round for as long as the capture takes to save.</summary>
    bool Moving => !disposed && (segments.Count > 0 || Now < busyUntil || shine is not null && !Flying);

    void Busy(double seconds) => busyUntil = Math.Max(busyUntil, Now + seconds);

    /// <summary>Changes the card to <paramref name="to"/> over <paramref name="seconds"/>.</summary>
    void Morph(Look to, double seconds, Func<double, double> ease)
    {
        var from = look;
        Play(seconds, ease, u => look = Look.Lerp(from, to, u));
    }

    void Tick()
    {
        if (disposed) return;
        var now = Now;
        foreach (var segment in segments.ToArray())
        {
            var u = Math.Clamp((now - segment.Start) / segment.Length, 0, 1);
            segment.Apply(segment.Ease(u));
            if (u < 1) continue;
            segment.Over = true;
            segment.Done?.Invoke();
        }
        segments.RemoveAll(s => s.Over);
        Render();
        if (Moving) return;
        master?.Cancel();
        master = null;
    }

    // MARK: Motion

    /// <summary>
    /// Off the page at once, with a thin white edge and a soft shadow under it, which takes on
    /// <paramref name="glow"/>. A small thing pops up a little larger, like a coin flipped; others come
    /// off a little smaller, and a window or the whole screen much smaller, lower and heavier.
    /// </summary>
    public void Lift(SKColor glow)
    {
        var size = new Size(whole.Width * heldScale, whole.Height * heldScale);
        bool heavy = weight == Flight.Weight.Heavy, light = weight == Flight.Weight.Light;
        var (spring, seconds) = Ease.Spring(heavy ? LiftTime * 1.3 : LiftTime, light ? 0.45 : heavy ? 0.1 : 0.3);
        Morph(new Look
        {
            Frame = new Rect(whole.MidX - size.Width / 2, whole.MidY - size.Height / 2 - (light ? 4 : 10) * scale, size.Width, size.Height),
            Picture = new Rect(0, 0, size.Width, size.Height),
            Corner = heldCorner,
            Edge = Math.Min(1.5 * scale, heldCorner / 6),
            EdgeColor = new SKColor(255, 255, 255, 217),
            ShadeColor = glow,
            Shade = heavy ? 0.55 : 0.42,
            Blur = (heavy ? 44 : light ? 12 : 24) * scale,
            Drop = (heavy ? 22 : light ? 5 : 10) * scale,
        }, seconds, spring);
    }

    /// <summary>
    /// Over in an arc and down into <paramref name="cell"/>, leaning the way it goes, until it looks
    /// like the cell itself. <paramref name="shown"/> is where the cell draws the picture, from its
    /// top left. The later in a run, the lower the arc and the less it does. Returns how long that takes.
    /// </summary>
    public double Fly(Rect cell, Rect shown, SKColor edgeColor, Flight.Calm calm = Flight.Calm.Full)
    {
        segments.Clear();
        takeoff = Now;
        var from = look;
        var start = from.Frame.Center;
        var end = cell.Center;
        var distance = start.DistanceTo(end);
        var seconds = glideTime = Flight.Glide(distance / scale, weight, calm);
        // Slow off the mark, quick across, soft into the box. Straight in when it slides.
        var glide = Ease.Curve(calm == Flight.Calm.Slide ? 0.3 : weight == Flight.Weight.Heavy ? 0.55 : 0.45, 0, 0.2, 1);
        landing = new Look
        {
            Frame = cell, Picture = shown, Corner = CellCorner * scale, Edge = Math.Max(0.5 * scale, 1), EdgeColor = edgeColor,
            ShadeColor = SKColors.Black, Shade = 0.14, Blur = 1.5 * scale, Drop = 0.5 * scale,
        };
        // Replaces the straight line with one that comes down on the cell from above.
        var rise = Flight.Rise(distance / scale, weight, calm) * scale;
        var control = new Point(start.X + (end.X - start.X) * 0.75, Math.Min(start.Y, end.Y) - rise);
        if (shine is not null && calm == Flight.Calm.Full)
        {
            // Spread the motes over the middle of the arc, even when frames are skipped.
            var count = Math.Min(75, (int)(distance / (10 * scale)));
            for (var i = 0; i < count; i++)
            {
                var age = 0.18 + 0.62 * i / count;
                var progress = glide(age);
                var x = Quadratic(start.X, control.X, end.X, progress);
                var y = Quadratic(start.Y, control.Y, end.Y, progress);
                var at = new Point(x + 13 * scale * Math.Sin(i * 5), y + 13 * scale * Math.Cos(i * 7));
                var tint = i % 7 == 0 ? SKColors.White : i % 2 == 0 ? shine.First : shine.Second;
                motes.Add((at, takeoff + age * seconds, (1.5 + i % 4 * 0.5) * scale, tint));
            }
        }
        var most = weight == Flight.Weight.Heavy ? 0.04 : 0.09;
        var lean = calm == Flight.Calm.Slide ? 0 : Math.Max(-most, Math.Min((start.X - end.X) / (6000 * scale), most));
        var swing = Ease.InOut;
        Play(seconds, glide, u =>
        {
            var now = Look.Lerp(from, landing, u);
            var x = Quadratic(start.X, control.X, end.X, u);
            var y = Quadratic(start.Y, control.Y, end.Y, u);
            now.Frame = new Rect(x - now.Frame.Width / 2, y - now.Frame.Height / 2, now.Frame.Width, now.Frame.Height);
            look = now;
        });
        // The lean runs on its own time: out to 40% and back, each way easing.
        Play(seconds, t => t, t =>
        {
            var around = t < 0.4 ? lean * swing(t / 0.4) : lean * (1 - swing((t - 0.4) / 0.6));
            // Core Animation turns counter-clockwise on a screen that counts upward.
            rotation = -around;
        });
        return seconds;
    }

    static double Quadratic(double a, double control, double b, double u) => (1 - u) * (1 - u) * a + 2 * (1 - u) * u * control + u * u * b;

    /// <summary>
    /// Pressed into its place as it arrives, with a ripple round the cell that shows where it went. A
    /// small thing squashes and springs back, a big one settles without a bounce. One that slid in
    /// late in a run just stops.
    /// </summary>
    public void SetDown(Rect cell, Rect shown, SKColor ripple, Flight.Calm calm = Flight.Calm.Full)
    {
        // The shelf can reflow during a flight. Start the ripple at the live thumbnail,
        // even if the desktop skipped the final frame on the way there.
        segments.Clear();
        look = landing;
        look.Frame = cell;
        look.Picture = shown;
        rotation = 0;
        if (calm == Flight.Calm.Slide)
        {
            Render();
            return;
        }
        // Keys, evenly spaced over the time.
        (double X, double Y)[] keys = weight switch
        {
            Flight.Weight.Light => [(1, 1), (1.14, 0.84), (0.95, 1.06), (1, 1)],
            Flight.Weight.Heavy => [(1, 1), (0.95, 0.95), (1, 1)],
            _ => [(1, 1), (0.94, 0.94), (1.02, 1.02), (1, 1)],
        };
        Play(SetDownTime, t => t, t =>
        {
            var at = Math.Min(t * (keys.Length - 1), keys.Length - 1.0001);
            var i = (int)at;
            pressed = (keys[i].X + (keys[i + 1].X - keys[i].X) * (at - i), keys[i].Y + (keys[i + 1].Y - keys[i].Y) * (at - i));
        }, () => pressed = (1, 1));
        rippleOver = look.Frame;
        rippleStart = Now;
        rippleColor = ripple;
        // Two glints off its corners, to say it is here, and what was found.
        glints = badgeShown = calm == Flight.Calm.Full;
        Busy(SetDownTime + LeaveTime + 0.1);
    }

    bool glints;

    /// <summary>Gives way to the real cell, which is drawn by now.</summary>
    public void Leave() => Play(0.12, Ease.InOut, u => opacity = 1 - u);

    /// <summary>With nowhere to land, it sinks back and is gone.</summary>
    public void Vanish()
    {
        var fall = 1 - 0.1;
        Play(LeaveTime, Ease.In, u =>
        {
            opacity = 1 - u;
            shrunk = 1 + (fall - 1) * u;
        });
    }

    // MARK: Light

    sealed class Shining
    {
        public double Start;
        public SKColor First, Accent, Second;
        public Point From, To, Way;
        public double Length, Width;
        public List<(Rect Box, SKColor Color, double Delay)> Found = [];
        public SKPath[] Ways = [];
        /// <summary>The outline as light: bright along the line and fading to both sides, and where it lies on the picture.</summary>
        public SKImage? Halo;
        public Rect HaloPlace;
        /// <summary>The colours to go round it, and the way the hand was.</summary>
        public SKColor[] Turning = [];
        public double Angle;
    }

    /// <summary>Where what was captured is on the picture, from its top left.</summary>
    Rect Place => new(area.X - whole.X, area.Y - whole.Y, area.Width, area.Height);

    /// <summary>The corner of what was captured where the hand let go, and the one across from it.</summary>
    (Point From, Point To) Corners(Release release)
    {
        var place = Place;
        var from = new Point(release.Hand.X > area.Width / 2 ? place.MaxX : place.MinX, release.Hand.Y > area.Height / 2 ? place.MaxY : place.MinY);
        return (from, new Point(place.MinX + place.MaxX - from.X, place.MinY + place.MaxY - from.Y));
    }

    /// <summary>A rect counted from the top left of what was captured, on the picture.</summary>
    public Rect OnPicture(Rect rect) => rect.Offset(Place.X, Place.Y);

    /// <summary>A rect given as shares of the whole picture, as text recognition gives them.</summary>
    public Rect OnPictureShares(Rect rect) => rect.ScaledTo(whole.Size);

    /// <summary>The corner at the hand comes up first, and the rest follows.</summary>
    void Peel(Release release)
    {
        var (from, to) = Corners(release);
        var length = Math.Max(1, from.DistanceTo(to));
        peel = (new Point((from.X - to.X) / length, (from.Y - to.Y) / length), Now);
        Busy(ShineTime);
        Wake();
    }

    /// <summary>How far it is tilted now, in radians.</summary>
    double Tilt
    {
        get
        {
            if (peel is not { } up) return 0;
            var t = (Now - up.Start) / ShineTime;
            if (t is <= 0 or >= 1) return 0;
            return (weight == Flight.Weight.Heavy ? 0.1 : 0.2) * (t < 0.3 ? Ease.Out(t / 0.3) : 1 - Ease.InOut((t - 0.3) / 0.7));
        }
    }

    /// <summary>
    /// A highlighter runs along each line that was read, in reading order. The marks stay on in
    /// flight and fade as it lands, where the cell says Aa for a moment. <paramref name="lines"/>
    /// count from the picture's top left.
    /// </summary>
    public void Read(IReadOnlyList<Rect> lines, Release release)
    {
        badge = ("Aa", false);
        // The whole page is read in the time the light takes to cross a picture.
        var step = Math.Min(0.06, ShineTime * 0.6 / Math.Clamp(lines.Count, 1, MostThings));
        foreach (var (index, line) in lines.Take(MostThings).Index())
            marks.Add((line.Inset(-2 * Unit, -Math.Max(scale, line.Height * 0.08)), Now + index * step, false));
        Peel(release);
    }

    /// <summary>
    /// Each private detail is outlined, with a lock beside it, as the light reaches it. They are
    /// found, not hidden: the marks go as it lands, and the cell counts them for a moment.
    /// <paramref name="details"/> count from the picture's top left.
    /// </summary>
    public void Mark(IReadOnlyList<Rect> details, Release release)
    {
        badge = (details.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), true);
        var (from, _) = Corners(release);
        var reach = Math.Max(1, double.Hypot(area.Width, area.Height));
        foreach (var detail in details.Take(MostThings))
        {
            var box = detail.Inset(-3 * Unit, -Math.Max(1.5 * Unit, detail.Height * 0.15));
            // Nearer the hand first, as the light would reach it.
            marks.Add((box, Now + ShineTime * 0.6 * Math.Min(1, box.Center.DistanceTo(from) / reach), true));
        }
        Peel(release);
    }

    /// <summary>A point on the screen once the card is held, in the picture's own pixels.</summary>
    double Unit => scale / heldScale;

    /// <summary>
    /// Light runs from the hand to the far corner, and what was found in the picture shows as it
    /// passes. A bright trail runs round the picture's edge both ways.
    /// </summary>
    public void Shine(Release release, SKColor[] colors)
    {
        var place = Place;
        var (from, to) = Corners(release);
        var length = Math.Max(1, from.DistanceTo(to));
        var way = new Point((to.X - from.X) / length, (to.Y - from.Y) / length);
        var shining = new Shining
        {
            Start = Now, First = colors[0], Accent = colors[1], Second = colors[2], From = from, To = to, Way = way, Length = length,
            // As wide as it needs to be to read as light and not as a line.
            Width = Math.Max(120 * scale, length * 0.4),
        };
        foreach (var thing in (release.Things ?? []).OrderByDescending(r => r.Area).Take(MostThings))
        {
            var box = new Rect(place.X + thing.X, place.Y + thing.Y, thing.Width, thing.Height).Inset(-2 * scale, -2 * scale);
            var along = (box.MidX - from.X) * way.X + (box.MidY - from.Y) * way.Y;
            var delay = 0.8 * Math.Pow(Math.Clamp(along / length, 0, 1), 1.3);
            shining.Found.Add((box, delay < 0.3 ? shining.First : shining.Second, delay));
        }
        var edge = place.Inset(-1 * scale, -1 * scale);
        shining.Ways = Ways(edge, from, heldCorner / heldScale + 1 * scale);
        (shining.Halo, shining.HaloPlace) = Halo(edge, heldCorner / heldScale + 1 * scale);
        // Each colour twice round, with white between, and the same at both ends of the turn.
        SKColor[] once = [.. colors.SelectMany(c => new[] { SKColors.White, c })];
        shining.Turning = [.. once, .. once, SKColors.White];
        shining.Angle = Math.Atan2(from.Y - edge.MidY, from.X - edge.MidX);
        shine = shining;
        Peel(release);
    }

    /// <summary>
    /// The outline of <paramref name="box"/> with a halo, to be filled with the turning colours. Drawn once,
    /// at the size the card is held at: softening it anew for every frame would be slow.
    /// </summary>
    (SKImage?, Rect) Halo(Rect box, double corner)
    {
        double soft = 11 * Unit, margin = soft * 2.5;
        var place = box.Inset(-margin, -margin);
        var detail = Math.Min(1, heldScale);
        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Ceiling(place.Width * detail), (int)Math.Ceiling(place.Height * detail),
            SKColorType.Bgra8888, SKAlphaType.Premul));
        if (surface is null) return (null, place);
        var canvas = surface.Canvas;
        canvas.Scale((float)detail);
        var round = (float)Math.Min(corner, Math.Min(box.Width, box.Height) / 2);
        var line = new SKRect((float)margin, (float)margin, (float)(margin + box.Width), (float)(margin + box.Height));
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(2 * Unit), Color = SKColors.White };
        using (var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)(soft / 2)))
        {
            paint.MaskFilter = blur;
            // Twice, for a halo strong enough to carry colour.
            for (var i = 0; i < 2; i++) canvas.DrawRoundRect(line, round, round, paint);
            paint.MaskFilter = null;
        }
        canvas.DrawRoundRect(line, round, round, paint);
        return (surface.Snapshot(), place);
    }

    /// <summary>The two ways round a box from one corner to the one across from it.</summary>
    static SKPath[] Ways(Rect box, Point corner, double radius)
    {
        var r = (float)Math.Min(Math.Max(radius, 0.1), Math.Min(box.Width / 2, box.Height / 2));
        float w = (float)box.Width, h = (float)box.Height;
        // Drawn from the top left corner to the bottom right one, first along the top and then down the right side, and then the other way round.
        SKPath Along(bool top)
        {
            var path = new SKPath();
            var tl = new SKRect(0, 0, 2 * r, 2 * r);
            var tr = new SKRect(w - 2 * r, 0, w, 2 * r);
            var bl = new SKRect(0, h - 2 * r, 2 * r, h);
            var br = new SKRect(w - 2 * r, h - 2 * r, w, h);
            if (top)
            {
                path.ArcTo(tl, 225, 45, true);
                path.LineTo(w - r, 0);
                path.ArcTo(tr, 270, 90, false);
                path.LineTo(w, h - r);
                path.ArcTo(br, 0, 45, false);
            }
            else
            {
                path.ArcTo(tl, 225, -45, true);
                path.LineTo(0, h - r);
                path.ArcTo(bl, 180, -90, false);
                path.LineTo(w - r, h);
                path.ArcTo(br, 90, -45, false);
            }
            return path;
        }
        var right = corner.X > box.MidX;
        var low = corner.Y > box.MidY;
        var turn = SKMatrix.CreateScale(right ? -1 : 1, low ? -1 : 1, w / 2, h / 2);
        turn = turn.PostConcat(SKMatrix.CreateTranslation((float)box.X, (float)box.Y));
        var ways = new[] { Along(true), Along(false) };
        foreach (var way in ways) way.Transform(turn);
        return ways;
    }

    // MARK: Drawing

    void Render()
    {
        if (disposed) return;
        var frame = look.Frame;
        // A tilted card is larger where it comes nearer.
        var tilt = Tilt;
        var near = shrunk / (1 - Math.Sin(tilt) * double.Hypot(frame.Width, frame.Height) / 2 / (900 * scale));
        // The box the card can reach: turned a little, and with room for its shadow and the ripple.
        var cos = Math.Abs(Math.Cos(rotation));
        var sin = Math.Abs(Math.Sin(rotation));
        var reachX = (frame.Width * cos + frame.Height * sin) / 2 * near * pressed.X;
        var reachY = (frame.Width * sin + frame.Height * cos) / 2 * near * pressed.Y;
        var reach = new Rect(frame.MidX - reachX, frame.MidY - reachY, reachX * 2, reachY * 2);
        var margin = look.Blur * 1.6 + Math.Abs(look.Drop) + 4 * scale;
        if (rippleOver is Rect ripple) reach = reach.Union(ripple.Inset(-(Spread + 4) * scale, -(Spread + 4) * scale));
        if (Glow > 0) margin = Math.Max(margin, 28 * scale);
        // Keep the bitmap local to the moving card, even across a wide display.
        var now = Now;
        var tail = 210 * scale;
        foreach (var mote in motes)
        {
            if (now < mote.Birth || now - mote.Birth >= 0.4 || mote.At.DistanceTo(frame.Center) >= tail) continue;
            reach = reach.Union(new Rect(mote.At.X - 4 * scale, mote.At.Y - 4 * scale, 8 * scale, 8 * scale));
        }
        var window = reach.Inset(-margin, -margin);
        int x = (int)Math.Floor(window.X), y = (int)Math.Floor(window.Y);
        int w = Math.Max(1, (int)Math.Ceiling(window.MaxX) - x), h = Math.Max(1, (int)Math.Ceiling(window.MaxY) - y);
        layer.Draw(w, h, x, y, rippleOver is null ? opacity : 1, canvas =>
        {
            canvas.Translate(-x, -y);
            if (motes.Count > 0)
            {
                using var paint = new SKPaint { IsAntialias = true };
                foreach (var mote in motes)
                {
                    if (now < mote.Birth) continue;
                    var strength = Math.Min(1 - (now - mote.Birth) / 0.4, 2 * (1 - mote.At.DistanceTo(frame.Center) / tail));
                    if (strength <= 0) continue;
                    paint.Color = mote.Tint.WithAlpha((byte)(210 * strength));
                    canvas.DrawCircle((float)mote.At.X, (float)mote.At.Y, (float)(mote.Radius * strength), paint);
                }
            }
            Ripple(canvas);
            if (rippleOver is not null && opacity < 1)
            {
                using var fade = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * opacity)) };
                canvas.SaveLayer(fade);
                Card(canvas, tilt);
                canvas.Restore();
            }
            else Card(canvas, tilt);
            Badge(canvas);
        });
    }

    static SKRect Box(Rect r) => new((float)r.X, (float)r.Y, (float)r.MaxX, (float)r.MaxY);

    /// <summary>A ring round the cell that spreads and fades: where the card went.</summary>
    void Ripple(SKCanvas canvas)
    {
        if (rippleOver is not Rect over || rippleStart < 0) return;
        var u = Math.Clamp((Now - rippleStart) / (SetDownTime + LeaveTime), 0, 1);
        if (u >= 1) return;
        var grow = Ease.Out(u);
        var spread = Spread * scale * grow;
        var box = over.Inset(-spread, -spread);
        var corner = (float)((CellCorner + Spread * grow) * scale);
        using var paint = new SKPaint
        {
            IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(2 * scale),
            Color = rippleColor.WithAlpha((byte)(255 * 0.9 * (1 - grow))),
        };
        canvas.DrawRoundRect(Box(box.Inset(scale, scale)), corner, corner, paint);
        if (!glints) return;
        var age = Now - rippleStart;
        Glint(canvas, over.MaxX + 2 * scale, over.MinY - 2 * scale, 14 * scale, shine?.First ?? rippleColor, (age - 0.02) / 0.4);
        Glint(canvas, over.MinX - 2 * scale, over.MaxY + scale, 9 * scale, shine?.Second ?? rippleColor, (age - 0.1) / 0.34);
    }

    /// <summary>A small dark label on the cell's lower right corner, there for a moment.</summary>
    void Badge(SKCanvas canvas)
    {
        if (!badgeShown || badge is not { } says || rippleOver is not Rect cell) return;
        var t = Ease.Out(Math.Clamp((Now - rippleStart - 0.04) / (SetDownTime + LeaveTime + 0.05), 0, 1));
        var strength = Flash(t);
        if (strength <= 0) return;
        var font = Drawing.Font(10, SKFontStyleWeight.Bold);
        const double height = 16, side = 9;
        double words = Drawing.Width(says.Words, font), lead = says.Lock ? side * 0.78 + 3 : 0;
        var width = 10 + lead + words;
        var size = t < 1 / 3.0 ? 0.6 + 0.48 * t * 3 : t < 2 / 3.0 ? 1.08 - 0.08 * (t * 3 - 1) : 1;
        canvas.Save();
        canvas.Translate((float)(cell.MaxX - (width / 2 + 3) * scale), (float)(cell.MaxY - (height / 2 + 3) * scale));
        canvas.Scale((float)(size * scale));
        var pill = new SKRect((float)(-width / 2), (float)(-height / 2), (float)(width / 2), (float)(height / 2));
        using (var fill = Drawing.Fill(new SKColor(26, 26, 26).Fade(0.88 * strength))) canvas.DrawRoundRect(pill, 8, 8, fill);
        using (var edge = Drawing.Stroke(SKColors.White.Fade(0.28 * strength), 0.5)) canvas.DrawRoundRect(pill, 8, 8, edge);
        if (says.Lock) Padlock(canvas, new Point(-width / 2 + 5 + side * 0.39, 0), side, SKColors.White.Fade(strength));
        Drawing.Text(canvas, says.Words, -width / 2 + 5 + lead, Drawing.Middle(font, -height / 2, height), font, SKColors.White.Fade(strength));
        canvas.Restore();
    }

    /// <summary>A small padlock, <paramref name="side"/> tall, with its middle at <paramref name="at"/>.</summary>
    static void Padlock(SKCanvas canvas, Point at, double side, SKColor color)
    {
        double w = side * 0.78, body = side * 0.56, top = at.Y + side / 2 - body, r = w * 0.3;
        var line = Math.Max(1, side * 0.13);
        using var paint = new SKPaint { IsAntialias = true, Color = color };
        canvas.DrawRoundRect(Box(new Rect(at.X - w / 2, top, w, body)), (float)(side * 0.12), (float)(side * 0.12), paint);
        using var shackle = new SKPath();
        shackle.MoveTo((float)(at.X - r), (float)top);
        shackle.ArcTo(Box(new Rect(at.X - r, top - side * 0.04 - r, 2 * r, 2 * r)), 180, 180, false);
        shackle.LineTo((float)(at.X + r), (float)top);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)line;
        canvas.DrawPath(shackle, paint);
    }

    /// <summary>What the beat put on the picture stays for most of the way, and goes as it lands.</summary>
    void Marks(SKCanvas canvas)
    {
        var strength = Flying ? Math.Clamp((1 - (Now - takeoff) / glideTime) / 0.4, 0, 1) : 1;
        if (strength <= 0) return;
        foreach (var (box, birth, isPrivate) in marks)
        {
            var u = Ease.Out(Math.Clamp((Now - birth) / (isPrivate ? 0.2 : 0.16), 0, 1));
            if (u <= 0) continue;
            if (!isPrivate)
            {
                var round = (float)Math.Min(3 * Unit, box.Height / 4);
                using var bar = new SKPaint { IsAntialias = true, Color = new SKColor(255, 204, 41).WithAlpha((byte)(107 * strength)) };
                canvas.DrawRoundRect(Box(new Rect(box.X, box.Y, box.Width * u, box.Height)), round, round, bar);
                continue;
            }
            var grow = 0.12 * (1 - u);
            var spot = Box(box.Inset(-box.Width * grow / 2, -box.Height * grow / 2));
            var corner = (float)Math.Min(4 * Unit, box.Height / 3);
            using var paint = new SKPaint { IsAntialias = true, Color = PrivateOrange.WithAlpha((byte)(41 * strength * u)) };
            canvas.DrawRoundRect(spot, corner, corner, paint);
            paint.Style = SKPaintStyle.Stroke;
            paint.StrokeWidth = (float)(1.5 * Unit);
            paint.Color = PrivateOrange.WithAlpha((byte)(255 * strength * u));
            canvas.DrawRoundRect(spot, corner, corner, paint);
            var side = Math.Min(14 * Unit, box.Height * 0.9);
            var pop = u < 0.5 ? 0.3 + 0.95 * u * 2 : 1.25 - 0.25 * (u * 2 - 1);
            Padlock(canvas, new Point(box.MaxX + side * 0.55, box.MidY), side * pop, paint.Color);
        }
    }

    /// <summary>How strong the colours round the edge are: they come with the light and go as it takes off.</summary>
    double Glow => shine is null ? 0 : Math.Clamp((Now - shine.Start) / 0.16, 0, 1) * (Flying ? Math.Max(0, 1 - (Now - takeoff) / 0.24) : 1);

    /// <summary>The outline of what was captured in colours that keep turning, from the corner the hand was at.</summary>
    void Aura(SKCanvas canvas, Shining shining, double strength)
    {
        if (strength <= 0 || shining.Halo is not { } halo) return;
        var box = shining.HaloPlace;
        var middle = new SKPoint((float)box.MidX, (float)box.MidY);
        var turn = shining.Angle + 2 * Math.PI * (Now - shining.Start) / TurnTime;
        using var colors = SKShader.CreateSweepGradient(middle, shining.Turning, null, SKMatrix.CreateRotation((float)turn, middle.X, middle.Y));
        using var line = halo.ToShader(SKShaderTileMode.Decal, SKShaderTileMode.Decal, new SKSamplingOptions(SKFilterMode.Linear),
            SKMatrix.CreateScaleTranslation((float)(box.Width / halo.Width), (float)(box.Height / halo.Height), (float)box.X, (float)box.Y));
        using var light = SKShader.CreateCompose(colors, line, SKBlendMode.DstIn);
        using var paint = new SKPaint { Shader = light, Color = SKColors.White.WithAlpha((byte)(255 * strength)) };
        canvas.DrawRect(Box(box), paint);
    }

    /// <summary>The nearer end of a card tilted by <paramref name="tilt"/> comes up along the way of the peel, seen from 900 points off.</summary>
    SKMatrix Tilted(double tilt)
    {
        var way = peel?.Way ?? Point.Zero;
        double flat = 1 - Math.Cos(tilt), near = Math.Sin(tilt) / (900 * scale);
        return new SKMatrix((float)(1 - way.X * way.X * flat), (float)(-way.X * way.Y * flat), 0,
            (float)(-way.X * way.Y * flat), (float)(1 - way.Y * way.Y * flat), 0,
            (float)(-way.X * near), (float)(-way.Y * near), 1);
    }

    void Card(SKCanvas canvas, double tilt)
    {
        var frame = look.Frame;
        if (frame.Width < 1 || frame.Height < 1) return;
        canvas.Save();
        canvas.Translate((float)frame.MidX, (float)frame.MidY);
        if (tilt > 0) canvas.Concat(Tilted(tilt));
        canvas.RotateRadians((float)rotation);
        canvas.Scale((float)(pressed.X * shrunk), (float)(pressed.Y * shrunk));
        canvas.Translate((float)-frame.MidX, (float)-frame.MidY);
        var corner = (float)Math.Min(Math.Max(look.Corner, 0.1), Math.Min(frame.Width, frame.Height) / 2);
        using var shape = new SKRoundRect(Box(frame), corner, corner);

        // The shadow, which the clip on the picture would cut off.
        if (look.Shade > 0 && look.Blur + look.Drop > 0)
        {
            using var shadow = new SKPaint
            {
                IsAntialias = true,
                Color = look.ShadeColor.WithAlpha((byte)(255 * look.Shade)),
            };
            using var blur = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)(look.Blur / 2));
            shadow.MaskFilter = blur;
            canvas.Save();
            canvas.Translate(0, (float)look.Drop);
            canvas.DrawRoundRect(shape, shadow);
            canvas.Restore();
        }

        canvas.Save();
        canvas.ClipRoundRect(shape, SKClipOperation.Intersect, true);
        var where = look.Picture;
        var dest = new SKRect((float)(frame.X + where.X), (float)(frame.Y + where.Y), (float)(frame.X + where.MaxX), (float)(frame.Y + where.MaxY));
        // A big capture shrinks a long way, which without mipmaps shimmers.
        canvas.DrawImage(picture, dest, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        var ratio = (float)(where.Width / whole.Width);
        canvas.Translate(dest.Left, dest.Top);
        canvas.Scale(ratio);
        if (marks.Count > 0) Marks(canvas);
        if (shine is not null && Now - shine.Start < ShineTime) Light(canvas, shine, Math.Clamp((Now - shine.Start) / ShineTime, 0, 1));
        canvas.Restore();

        if (look.Edge > 0)
        {
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)look.Edge, Color = look.EdgeColor };
            var inner = frame.Inset(look.Edge / 2, look.Edge / 2);
            if (!inner.IsNull) canvas.DrawRoundRect(Box(inner), Math.Max(corner - (float)look.Edge / 2, 0), Math.Max(corner - (float)look.Edge / 2, 0), edge);
        }

        if (shine is not null)
        {
            canvas.Translate(dest.Left, dest.Top);
            canvas.Scale(ratio);
            Aura(canvas, shine, Glow);
            if (Now - shine.Start < ShineTime) Rim(canvas, shine, Math.Clamp((Now - shine.Start) / ShineTime, 0, 1));
        }
        canvas.Restore();
    }

    /// <summary>The band of light with what was found showing in it, in the picture's own space.</summary>
    void Light(SKCanvas canvas, Shining shining, double t)
    {
        // Away from the hand at once, and soft into the far corner.
        var u = Pace(t);
        var half = shining.Width / 2;
        var start = new Point(shining.From.X - shining.Way.X * half, shining.From.Y - shining.Way.Y * half);
        var end = new Point(shining.To.X + shining.Way.X * half, shining.To.Y + shining.Way.Y * half);
        var at = new Point(start.X + (end.X - start.X) * u, start.Y + (end.Y - start.Y) * u);
        var angle = (float)(Math.Atan2(shining.Way.Y, shining.Way.X) * 180 / Math.PI);
        var band = new SKRect((float)-half, (float)-shining.Length, (float)half, (float)shining.Length);

        SKShader Gradient(SKColor[] colors, float[]? places, SKShaderTileMode tiling) =>
            SKShader.CreateLinearGradient(new SKPoint(-(float)half, 0), new SKPoint((float)half, 0), colors, places, tiling);

        canvas.Save();
        canvas.Translate((float)at.X, (float)at.Y);
        canvas.RotateDegrees(angle);
        using (var shader = Gradient(
            [shining.First.WithAlpha(0), shining.First.WithAlpha(41), SKColors.White.WithAlpha(87),
                shining.Second.WithAlpha(41), shining.Second.WithAlpha(0)], null, SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader })
            canvas.DrawRect(band, paint);
        canvas.Restore();

        // A brief outline as the light reaches each object. This also avoids a full-size mask.
        using var spot = new SKPaint { IsAntialias = true };
        using var line = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(1.2 * scale * whole.Width / look.Picture.Width) };
        foreach (var (box, color, delay) in shining.Found)
        {
            var strength = Flash((t - delay) * ShineTime / 0.3);
            if (strength <= 0) continue;
            var round = (float)Math.Min(6 * scale, box.Height / 3);
            spot.Color = color.WithAlpha((byte)(33 * strength));
            line.Color = SKColors.White.WithAlpha((byte)(230 * strength));
            canvas.DrawRoundRect(Box(box), round, round, spot);
            canvas.DrawRoundRect(Box(box), round, round, line);
        }
    }

    static double Flash(double t) => Math.Clamp(Math.Min(t / 0.25, (1 - t) / 0.45), 0, 1);

    static void Glint(SKCanvas canvas, double x, double y, double size, SKColor color, double t)
    {
        if (t <= 0 || t >= 1) return;
        var u = Ease.Out(t);
        var alpha = (byte)(255 * Flash(u));
        float r = (float)(size * (0.5 - 0.4 * Math.Abs(2 * u - 1)));
        canvas.Save();
        canvas.Translate((float)x, (float)y);
        canvas.RotateRadians((float)(0.7 * (u - 0.5)));
        using var star = new SKPath();
        star.MoveTo(0, r);
        star.QuadTo(0, 0, r, 0);
        star.QuadTo(0, 0, 0, -r);
        star.QuadTo(0, 0, -r, 0);
        star.QuadTo(0, 0, 0, r);
        star.Close();
        using var paint = new SKPaint { Color = SKColors.White.WithAlpha(alpha), IsAntialias = true };
        canvas.DrawPath(star, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)(size / 13);
        paint.Color = color.WithAlpha(alpha);
        canvas.DrawPath(star, paint);
        canvas.Restore();
    }

    static readonly Func<double, double> PaceCurve = Ease.Curve(0.3, 0.1, 0.4, 1);
    static double Pace(double t) => PaceCurve(t);

    /// <summary>
    /// A wide soft trail with a bright one on it, and a white head, round the picture both ways from
    /// the hand's corner: each runs out ahead and then lets go behind.
    /// </summary>
    void Rim(SKCanvas canvas, Shining shining, double t)
    {
        var unit = scale * whole.Width / look.Picture.Width;
        var dx = shining.From.X < shining.To.X ? -4 * unit : 4 * unit;
        var dy = shining.From.Y < shining.To.Y ? -4 * unit : 4 * unit;
        Glint(canvas, shining.From.X + dx, shining.From.Y + dy, 18 * unit, shining.First, t);
        Glint(canvas, shining.To.X - dx, shining.From.Y + dy, 13 * unit, shining.Accent, (t - 0.2) / 0.8);
        Glint(canvas, shining.From.X + dx, shining.To.Y - dy, 11 * unit, shining.First, (t - 0.35) / 0.65);
        Glint(canvas, shining.To.X - dx, shining.To.Y - dy, 21 * unit, shining.Second, (t - 0.55) / 0.45);
        var colors = new[] { shining.First, shining.Second };
        for (var i = 0; i < shining.Ways.Length; i++)
        {
            using var measure = new SKPathMeasure(shining.Ways[i], false);
            var total = measure.Length;
            if (total <= 0) continue;
            foreach (var (thick, tint, strength, tail) in new[]
                     { (7.0, colors[i], 0.35, 0.45), (3.0, colors[i], 1.0, 0.4), (2.0, SKColors.White, 1.0, 0.12) })
            {
                var end = Keys(t, [0, 1, 1], [0, 1 - tail * 0.6, 1]);
                var begin = Keys(t, [0, 0, 1], [0, tail * 0.6, 1]);
                if (end - begin <= 0.0005) continue;
                using var piece = new SKPath();
                if (!measure.GetSegment((float)(begin * total), (float)(end * total), piece, true)) continue;
                using var stroke = new SKPaint
                {
                    IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(thick * scale), StrokeCap = SKStrokeCap.Round,
                    Color = tint.WithAlpha((byte)(255 * strength)),
                };
                canvas.DrawPath(piece, stroke);
            }
        }
    }

    /// <summary>A keyframe animation's value: each stretch between two keys follows the light's pace.</summary>
    static double Keys(double t, double[] values, double[] times)
    {
        for (var i = 0; i + 1 < times.Length; i++)
        {
            if (t > times[i + 1] && i + 2 < times.Length) continue;
            var span = times[i + 1] - times[i];
            var u = span <= 0 ? 1 : Math.Clamp((t - times[i]) / span, 0, 1);
            return values[i] + (values[i + 1] - values[i]) * Pace(u);
        }
        return values[^1];
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        master?.Cancel();
        picture.Dispose();
        foreach (var way in shine?.Ways ?? []) way.Dispose();
        shine?.Halo?.Dispose();
        layer.Dispose();
    }
}
