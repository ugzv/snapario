using System.Diagnostics;
using SkiaSharp;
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
sealed record Release(Point Hand, IReadOnlyList<Rect>? Things = null, double Corner = 0);

/// <summary>
/// A captured picture as a card: it comes off the page, flies into its cell and is set down
/// there. The card is drawn with SkiaSharp into a see-through window that follows it, so it moves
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
    const double Spread = 9;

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
    double rotation, pressed = 1, shrunk = 1, opacity = 1;
    Rect? rippleOver;
    double rippleStart = -1, takeoff = -1;
    SKColor rippleColor;
    readonly List<(Point At, double Birth, double Radius, SKColor Tint)> motes = [];
    Shining? shine;
    bool disposed;
    double heldScale, heldCorner;

    /// <summary>
    /// Puts the card exactly over what was captured, looking like the page itself. <paramref name="whole"/>
    /// is the picture's rect there, which is larger than <paramref name="area"/> when it has wallpaper
    /// round it: that margin comes into view as the card lifts.
    /// </summary>
    public FlightCard(LayeredWindow layer, PixelImage image, Rect area, Rect whole, double scale, double corner = 0)
    {
        this.layer = layer;
        this.area = area;
        this.whole = whole;
        this.scale = Math.Max(scale, 1);
        picture = image.ToSkImage();
        heldScale = Math.Min(0.9, HeldSide * this.scale / Math.Max(Math.Max(whole.Width, whole.Height), 1));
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
        // Wake once per flight stage. A slow save leaves the lifted card still, without redrawing it.
        if (master is null || master.Over) master = Animator.Run(2, t => { if (t > 0) Tick(); });
    }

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
        if (segments.Count == 0 && (shine is null || now - shine.Start >= ShineTime)
            && (rippleStart < 0 || now - rippleStart >= SetDownTime + LeaveTime))
        {
            master?.Cancel();
            master = null;
        }
    }

    // MARK: Motion

    /// <summary>
    /// Off the page at once: a little smaller, much smaller for a big capture, with a thin white edge
    /// and a soft shadow under it, which takes on <paramref name="glow"/>.
    /// </summary>
    public void Lift(SKColor glow)
    {
        var size = new Size(whole.Width * heldScale, whole.Height * heldScale);
        var (spring, seconds) = Ease.Spring(LiftTime, 0.3);
        Morph(new Look
        {
            Frame = new Rect(whole.MidX - size.Width / 2, whole.MidY - size.Height / 2 - 10 * scale, size.Width, size.Height),
            Picture = new Rect(0, 0, size.Width, size.Height),
            Corner = heldCorner,
            Edge = Math.Min(1.5 * scale, heldCorner / 6),
            EdgeColor = new SKColor(255, 255, 255, 217),
            ShadeColor = glow,
            Shade = 0.42,
            Blur = 24 * scale,
            Drop = 10 * scale,
        }, seconds, spring);
    }

    /// <summary>
    /// Over in an arc and down into <paramref name="cell"/>, leaning the way it goes, until it looks
    /// like the cell itself. <paramref name="shown"/> is where the cell draws the picture, from its
    /// top left. Returns how long that takes.
    /// </summary>
    public double Fly(Rect cell, Rect shown, SKColor edgeColor)
    {
        segments.Clear();
        takeoff = Now;
        var from = look;
        var start = from.Frame.Center;
        var end = cell.Center;
        var distance = start.DistanceTo(end);
        // Longer the farther it goes, or a flight across a wide screen reads as a jump.
        var seconds = Math.Min(0.42 + distance / 10_000 / scale, 0.65);
        // Slow off the mark, quick across, soft into the box.
        var glide = Ease.Curve(0.45, 0, 0.2, 1);
        landing = new Look
        {
            Frame = cell, Picture = shown, Corner = CellCorner * scale, Edge = Math.Max(0.5 * scale, 1), EdgeColor = edgeColor,
            ShadeColor = SKColors.Black, Shade = 0.14, Blur = 1.5 * scale, Drop = 0.5 * scale,
        };
        // Replaces the straight line with one that comes down on the cell from above.
        var rise = Math.Min(150 * scale, distance * 0.3);
        var control = new Point(start.X + (end.X - start.X) * 0.75, Math.Min(start.Y, end.Y) - rise);
        if (shine is not null)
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
        var lean = Math.Max(-0.09, Math.Min((start.X - end.X) / (6000 * scale), 0.09));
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

    /// <summary>Pressed into its place as it arrives, with a ripple round the cell that shows where it went.</summary>
    public void SetDown(Rect cell, Rect shown, SKColor ripple)
    {
        // The shelf can reflow during a flight. Start the ripple at the live thumbnail,
        // even if the desktop skipped the final frame on the way there.
        segments.Clear();
        look = landing;
        look.Frame = cell;
        look.Picture = shown;
        rotation = 0;
        Play(SetDownTime, t => t, t =>
        {
            // Four keys, evenly spaced: 1, 0.94, 1.02, 1.
            var keys = new[] { 1, 0.94, 1.02, 1 };
            var at = Math.Min(t * 3, 2.9999);
            var i = (int)at;
            pressed = keys[i] + (keys[i + 1] - keys[i]) * (at - i);
        }, () => pressed = 1);
        rippleOver = look.Frame;
        rippleStart = Now;
        rippleColor = ripple;
    }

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
    }

    /// <summary>
    /// Light runs from the hand to the far corner, and what was found in the picture shows as it
    /// passes. A bright trail runs round the picture's edge both ways.
    /// </summary>
    public void Shine(Release release, SKColor[] colors)
    {
        // Where the capture sits in the picture, counting from the picture's top left.
        var place = new Rect(area.X - whole.X, area.Y - whole.Y, area.Width, area.Height);
        var right = release.Hand.X > area.Width / 2;
        var low = release.Hand.Y > area.Height / 2;
        var from = new Point(right ? place.MaxX : place.MinX, low ? place.MaxY : place.MinY);
        var to = new Point(place.MinX + place.MaxX - from.X, place.MinY + place.MaxY - from.Y);
        var length = Math.Max(1, from.DistanceTo(to));
        var way = new Point((to.X - from.X) / length, (to.Y - from.Y) / length);
        var shining = new Shining
        {
            Start = Now, First = colors[0], Accent = colors[1], Second = colors[2], From = from, To = to, Way = way, Length = length,
            // As wide as it needs to be to read as light and not as a line.
            Width = Math.Max(120 * scale, length * 0.4),
        };
        foreach (var thing in (release.Things ?? []).OrderByDescending(r => r.Area).Take(24))
        {
            var box = new Rect(place.X + thing.X, place.Y + thing.Y, thing.Width, thing.Height).Inset(-2 * scale, -2 * scale);
            var along = (box.MidX - from.X) * way.X + (box.MidY - from.Y) * way.Y;
            var delay = 0.8 * Math.Pow(Math.Clamp(along / length, 0, 1), 1.3);
            shining.Found.Add((box, delay < 0.3 ? shining.First : shining.Second, delay));
        }
        shining.Ways = Ways(place.Inset(-1 * scale, -1 * scale), from, heldCorner / heldScale + 1 * scale);
        shine = shining;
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
        var scaleNow = pressed * shrunk;
        var frame = look.Frame;
        // The box the card can reach: turned a little, and with room for its shadow and the ripple.
        var cos = Math.Abs(Math.Cos(rotation));
        var sin = Math.Abs(Math.Sin(rotation));
        var reachX = (frame.Width * cos + frame.Height * sin) / 2 * scaleNow;
        var reachY = (frame.Width * sin + frame.Height * cos) / 2 * scaleNow;
        var reach = new Rect(frame.MidX - reachX, frame.MidY - reachY, reachX * 2, reachY * 2);
        var margin = look.Blur * 1.6 + Math.Abs(look.Drop) + 4 * scale;
        if (rippleOver is Rect ripple) reach = reach.Union(ripple.Inset(-(Spread + 4) * scale, -(Spread + 4) * scale));
        if (shine is not null && Now - shine.Start < ShineTime) margin = Math.Max(margin, 16 * scale);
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
                if (opacity <= 0) return;
                using var fade = new SKPaint { Color = SKColors.White.WithAlpha((byte)(255 * opacity)) };
                canvas.SaveLayer(fade);
                Card(canvas, scaleNow);
                canvas.Restore();
            }
            else Card(canvas, scaleNow);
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
        var age = Now - rippleStart;
        Glint(canvas, over.MaxX + 2 * scale, over.MinY - 2 * scale, 14 * scale, shine?.First ?? rippleColor, (age - 0.02) / 0.4);
        Glint(canvas, over.MinX - 2 * scale, over.MaxY + scale, 9 * scale, shine?.Second ?? rippleColor, (age - 0.1) / 0.34);
    }

    void Card(SKCanvas canvas, double scaleNow)
    {
        var frame = look.Frame;
        if (frame.Width < 1 || frame.Height < 1) return;
        canvas.Save();
        canvas.Translate((float)frame.MidX, (float)frame.MidY);
        canvas.RotateRadians((float)rotation);
        canvas.Scale((float)scaleNow);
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
        if (shine is not null && Now - shine.Start < ShineTime)
        {
            canvas.Save();
            canvas.Translate(dest.Left, dest.Top);
            var ratio = (float)(where.Width / whole.Width);
            canvas.Scale(ratio);
            Light(canvas, shine, Math.Clamp((Now - shine.Start) / ShineTime, 0, 1));
            canvas.Restore();
        }
        canvas.Restore();

        if (look.Edge > 0)
        {
            using var edge = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)look.Edge, Color = look.EdgeColor };
            var inner = frame.Inset(look.Edge / 2, look.Edge / 2);
            if (!inner.IsNull) canvas.DrawRoundRect(Box(inner), Math.Max(corner - (float)look.Edge / 2, 0), Math.Max(corner - (float)look.Edge / 2, 0), edge);
        }

        if (shine is not null)
        {
            var alpha = Math.Clamp((Now - shine.Start) / 0.16, 0, 1) * (takeoff < 0 ? 1 : Math.Max(0, 1 - (Now - takeoff) / 0.24));
            if (alpha > 0)
            {
                using var sweep = SKShader.CreateSweepGradient(new SKPoint((float)frame.MidX, (float)frame.MidY),
                    [shine.First, SKColors.White, shine.Accent, shine.Second, SKColors.White, shine.First]);
                using var aura = new SKPaint
                {
                    IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = (float)(2 * scale),
                    Shader = sweep, Color = SKColors.White.WithAlpha((byte)(alpha * 255)),
                };
                canvas.DrawRoundRect(shape, aura);
            }
        }
        if (shine is not null && Now - shine.Start < ShineTime)
        {
            canvas.Save();
            canvas.Translate(dest.Left, dest.Top);
            canvas.Scale((float)(where.Width / whole.Width));
            Rim(canvas, shine, Math.Clamp((Now - shine.Start) / ShineTime, 0, 1));
            canvas.Restore();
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
        layer.Dispose();
    }
}
