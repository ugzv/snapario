using SkiaSharp;
using Snapario.Core;
using Snapario.Platform;

namespace Snapario.Capture;

/// <summary>
/// Draws the selection: the dimmed screen with a clear cut-out, the highlight that glides to
/// whatever is under the pointer, the frame of a drag, and small dark labels. It takes no input;
/// <see cref="SelectionView"/> does, and writes <see cref="SelectionState"/> for this to draw from.
/// Everything is drawn in the screen's points.
/// </summary>
sealed class SelectionOverlay
{
    readonly SelectionState state;
    readonly Screen screen;
    /// <summary>The frozen screen as it is shown, without what has vanished.</summary>
    public SKImage? Still { get; set; }
    readonly Func<uint, Task<Shot?>> picture;
    readonly Action invalidate;
    bool animating;

    // What has been seen on the way, to animate from.
    readonly double openedAt = Clock.Now;
    readonly EasedRect focus = new();
    readonly Eased dim = new(0.3);
    double focusPulse;
    int glideTurn;
    double glideStart = double.NegativeInfinity;
    Rect? lastArea;
    double areaSince;

    // The window picture shown in place of the cut-out.
    SelectionState.Pointed? requested;
    /// <summary>What had vanished then: a window's picture is asked for again when something goes from it.</summary>
    HiddenArea[] requestedWithout = [];
    (SelectionState.Pointed Target, Shot Shot, SKImage Image, double At)? preview;
    CancellationTokenSource? loading;

    const double LoupeSize = 96;

    public SelectionOverlay(SelectionState state, Screen screen, SKImage? still, Func<uint, Task<Shot?>> picture, Action invalidate)
    {
        this.state = state;
        this.screen = screen;
        Still = still;
        this.picture = picture;
        this.invalidate = invalidate;
    }

    public bool IsAnimating(double now) => animating;

    /// <summary>The screen dims in as the selection opens, so the freeze is felt and not a jolt.</summary>
    public double Fade(double now) => Calm.On ? 1 : Easing.Out((now - openedAt) / 0.12);

    public void Close()
    {
        loading?.Cancel();
        preview?.Image.Dispose();
        preview = null;
    }

    public void Draw(SKCanvas canvas, double now)
    {
        var calm = Calm.On;
        animating = !calm && now < openedAt + 0.12;
        var bounds = new Rect(Point.Zero, screen.Points);
        if (state.Marking is not null) return;
        Picking(canvas, bounds, now, calm);
    }

    void Picking(SKCanvas canvas, Rect bounds, double now, bool calm)
    {
        var target = state.Target;
        var asked = target?.Source is null ? null : target;
        Track(asked);
        var shot = asked is not null && preview is { } p && p.Target == asked ? preview : null;
        var radius = shot?.Shot.CornerRadius ?? target?.OutlineRadius ?? 0;
        var focused = !state.Recording && target is not null;
        // Grey until the screen without it is ready, so it never looks as if nothing happened.
        foreach (var part in state.Vanished.Hidden)
        {
            if (state.Vanished.Covered?.Areas.Contains(part) == true) continue;
            using var wait = Drawing.Fill(MarkingOverlay.Grey.WithAlpha(140));
            canvas.DrawRoundRect(Drawing.R(part.Rect.ScaledTo(bounds.Size)), 3, 3, wait);
        }

        // The cut-out, outline and label travel together. Only a deliberate step can glide across a large gap.
        if (target is null) focus.Clear();
        else
        {
            var glides = !calm && focus.Has && (target.Stepped || SmartSelect.CanGlide(focus.Target, target.Rect));
            var moved = !focus.Has || focus.Target != target.Rect;
            focus.To(target.Rect, radius, now, glides ? (target.Stepped ? 0.18 : 0.14) : 0);
            // One ripple after the pointer rests: a new rect starts the wait again.
            if (moved) focusPulse = now + 0.12;
        }
        var (rect, corner) = focus.Has ? focus.At(now) : (Rect.Zero, 0);
        animating |= focus.Active(now);

        dim.To(focused ? (target!.Window is null ? 0.48 : 0.66) : 0.3, now, calm ? 0 : 0.14);
        animating |= dim.Active(now);

        // A drag keeps the dark of what was pointed at before it, with a hole of its own.
        if (state.Area is null)
            Drawing.Dim(canvas, bounds, shot is null ? rect : Rect.Zero, corner, Drawing.Black(dim.At(now)));
        if (shot is { } window && target is not null)
        {
            var fade = calm ? 1 : Easing.Out((now - window.At) / 0.12);
            animating |= fade < 1;
            Drawing.Shadowed(canvas, rect, 0, Drawing.Black(0.35 * fade), 12, 4);
            using var paint = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)(255 * fade)) };
            canvas.DrawImage(window.Image, Drawing.R(rect), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
        if (target is not null) Highlight(canvas, target, rect, corner, bounds, now, calm);

        // Keep the drag guides off the content once an element is in focus.
        if (!state.WindowMode && !state.OverBar && state.Area is null
            && (target is null || (state.Recording && target.Window is not null)) && state.Pointer is Point pointer)
            Guides(canvas, pointer, bounds, labelled: target is null);

        if (state.Area is Rect area)
        {
            DragFrame(canvas, area, now, calm);
            if (state.Suggestion is Point end) SuggestedCorner(canvas, end, area);
        }
        var picks = state.Batch.Picks.Items;
        for (var index = 0; index < picks.Count; index++)
        {
            var pick = picks[index];
            if (pick.Screen != state.Display) continue;
            using (var fill = Drawing.Fill(Drawing.Orange.Fade(0.13)))
                canvas.DrawRoundRect(Drawing.R(pick.Rect), (float)(pick.Radius ?? 0), (float)(pick.Radius ?? 0), fill);
            using (var edge = Drawing.Stroke(Drawing.Orange, 2))
                canvas.DrawRoundRect(Drawing.R(pick.Rect.Inset(1)), (float)(pick.Radius ?? 0), (float)(pick.Radius ?? 0), edge);
            Drawing.Badge(canvas, index + 1, new Point(pick.Rect.MinX + 11, pick.Rect.MinY + 11), 11, Drawing.Orange);
        }
        if (state.Area is Rect sized && !sized.IsEmpty && state.Pointer is Point hand) Callout(canvas, sized, hand, bounds);
        if (state.ScrollChosen && state.Area is null && state.Bar is Rect bar) ScrollSteps(canvas, bar, bounds);
    }

    /// <summary>What to do with the Scroll button on, from the pick to the finished picture.</summary>
    static void ScrollSteps(SKCanvas canvas, Rect bar, Rect bounds)
    {
        var itself = LongCapture.StartsItself;
        (string What, string More)[] steps =
        [
            ("Click the page", "or drag over part of it"),
            itself ? ("Snapario scrolls it", "keep the pointer on the page") : ("Scroll down", "not too fast"),
            itself ? ("Saved at the end", "Enter stops sooner") : ("Press Enter", "when it has it all"),
        ];
        var head = Drawing.Font(13, SKFontStyleWeight.SemiBold);
        var small = Drawing.Font(11);
        var number = Drawing.Font(13, SKFontStyleWeight.Bold);
        const double circle = 24, inside = 9, between = 34, side = 16, height = 54;
        var widths = steps.Select(s => circle + inside + Math.Max(Drawing.Width(s.What, head), Drawing.Width(s.More, small))).ToList();
        var width = widths.Sum() + between * (steps.Length - 1) + 2 * side;
        var scale = Math.Min(1, (bounds.Width - 16) / width);
        var middle = bar.MinY > bounds.MidY ? bar.MinY - height / 2 : bar.MaxY + height / 2;

        canvas.Save();
        canvas.Translate((float)bar.MidX, (float)middle);
        canvas.Scale((float)scale);
        var card = new Rect(-width / 2, -height / 2, width, height);
        Drawing.Shadowed(canvas, card, 18, Drawing.Black(0.32), 14, 4);
        using (var fill = Drawing.Fill(new SKColor(26, 27, 31, 237)))
            canvas.DrawRoundRect(Drawing.R(card), 18, 18, fill);
        using (var edge = Drawing.Stroke(Drawing.White.Fade(0.2), 1))
            canvas.DrawRoundRect(Drawing.R(card.Inset(0.5)), 17.5f, 17.5f, edge);

        var x = card.MinX + side;
        for (var index = 0; index < steps.Length; index++)
        {
            using (var dot = Drawing.Fill(Drawing.Orange))
                canvas.DrawCircle((float)(x + circle / 2), 0, (float)circle / 2, dot);
            Drawing.Text(canvas, $"{index + 1}", x + circle / 2, Drawing.Middle(number, -10, 20), number, Drawing.White, centered: true);
            var words = x + circle + inside;
            Drawing.Text(canvas, steps[index].What, words, Drawing.Middle(head, -17, 18), head, Drawing.White);
            Drawing.Text(canvas, steps[index].More, words, Drawing.Middle(small, 1, 16), small, Drawing.White.Fade(0.65));
            x += widths[index];
            if (index == steps.Length - 1) break;
            using (var arrow = Drawing.Stroke(Drawing.White.Fade(0.4), 1.6, round: true))
            {
                var at = (float)(x + between / 2);
                canvas.DrawLine(at - 2.5f, -5, at + 2.5f, 0, arrow);
                canvas.DrawLine(at + 2.5f, 0, at - 2.5f, 5, arrow);
            }
            x += between;
        }
        canvas.Restore();
    }

    // What a click takes

    void Highlight(SKCanvas canvas, SelectionState.Pointed target, Rect rect, double radius, Rect bounds, double now, bool calm)
    {
        var frame = rect.Inset(-2).Intersection(bounds);
        if (frame.IsNull) return;
        var margin = (target.Window is null ? 62 : 90) + (state.Recording || state.VanishNext ? 66 : state.ScrollChosen ? 100 : 0);
        Drawing.FocusOutline(canvas, frame, radius + 2);
        if (target.Points is { } part) Drawing.FocusOutline(canvas, part.Rect, part.CornerRadius ?? 7);
        if (!calm)
        {
            var progress = (now - focusPulse) / 0.36;
            animating |= progress < 1;
            Drawing.Pulse(canvas, frame, radius + 2, Drawing.Orange, progress);
        }

        var name = Drawing.Font(11.5, SKFontStyleWeight.SemiBold);
        var plain = Drawing.Font(11.5, SKFontStyleWeight.Medium);
        var parts = new List<(double Width, Action<SKCanvas, double, double> Draw)>();
        if (target.Window is { } window)
        {
            var icon = AppIcons.Of(window.Path, invalidate);
            if (icon is not null) parts.Add((18, (c, x, y) => c.DrawImage(icon, new SKRect((float)x, (float)y - 9, (float)x + 18, (float)y + 9),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear))));
            var title = window.Name ?? "Window";
            parts.Add((Drawing.Width(title, name), (c, x, y) => Drawing.Text(c, title, x, Drawing.Middle(name, y - 10, 20), name, Drawing.White)));
        }
        else
        {
            var glyph = Glyphs.Of(state.Thing);
            var title = state.Thing.ToString();
            parts.Add((16, (c, x, y) => Icons.Draw(c, glyph, x + 8, y, 16, Drawing.White)));
            parts.Add((Drawing.Width(title, name), (c, x, y) => Drawing.Text(c, title, x, Drawing.Middle(name, y - 10, 20), name, Drawing.White)));
        }
        if (state.ScrollChosen)
        {
            var hint = target.IsColumn ? "Click to capture from here down" : "Click to capture its whole page";
            parts.Add((Drawing.Width(hint, plain), (c, x, y) => Drawing.Text(c, hint, x, Drawing.Middle(plain, y - 10, 20), plain, Drawing.White.Fade(0.7))));
        }
        if (state.Recording)
        {
            const string hint = "Click or Enter to select";
            parts.Add((Drawing.Width(hint, plain), (c, x, y) => Drawing.Text(c, hint, x, Drawing.Middle(plain, y - 10, 20), plain, Drawing.White.Fade(0.7))));
        }
        if (state.VanishNext)
        {
            const string hint = "Click to make it vanish";
            parts.Add((Drawing.Width(hint, plain), (c, x, y) => Drawing.Text(c, hint, x, Drawing.Middle(plain, y - 10, 20), plain, Drawing.White.Fade(0.7))));
        }
        if (target.Learned) parts.Add((16, (c, x, y) => Icons.Draw(c, Glyph.Learned, x + 8, y, 16, Drawing.Orange)));
        if (state.HasLevels) parts.Add((10, (c, x, y) => Icons.Draw(c, Glyph.Levels, x + 5, y, 16, Drawing.White.Fade(0.6))));
        Label(canvas, parts, LabelSpot(rect, bounds, margin));
    }

    /// <summary>A dark capsule round a row of parts, centred on a point.</summary>
    static void Label(SKCanvas canvas, List<(double Width, Action<SKCanvas, double, double> Draw)> parts, Point centre)
    {
        var width = parts.Sum(p => p.Width) + 7 * (parts.Count - 1) + 22;
        var capsule = new Rect(centre.X - width / 2, centre.Y - 13, width, 26);
        Drawing.Capsule(canvas, capsule);
        var x = capsule.MinX + 11;
        foreach (var (w, draw) in parts)
        {
            draw(canvas, x, centre.Y);
            x += w + 7;
        }
    }

    /// <summary>A capsule that holds one line of text.</summary>
    static void TextLabel(SKCanvas canvas, string text, Point centre)
    {
        var font = Drawing.Font(11.5, SKFontStyleWeight.Medium);
        Label(canvas, [(Drawing.Width(text, font), (c, x, y) => Drawing.Text(c, text, x, Drawing.Middle(font, y - 10, 20), font, Drawing.White))], centre);
    }

    /// <summary>Below it, or above where the screen ends or the choices are, or else inside.</summary>
    Point LabelSpot(Rect rect, Rect bounds, double margin)
    {
        var x = Math.Min(Math.Max(rect.MidX, margin), bounds.MaxX - margin);
        var below = rect.MaxY + 38 < bounds.MaxY
            && state.Bar?.Intersects(new Rect(x - margin, rect.MaxY, margin * 2, 38)) != true;
        return new Point(x, below ? rect.MaxY + 24 : rect.MinY - 38 > bounds.MinY ? rect.MinY - 24 : rect.MaxY - 22);
    }

    // The window picture

    /// <summary>Starts or drops the look at a window's own picture when what is pointed at changes.</summary>
    void Track(SelectionState.Pointed? asked)
    {
        if (asked == requested && ReferenceEquals(requestedWithout, state.Vanished.Hidden)) return;
        (requested, requestedWithout) = (asked, state.Vanished.Hidden);
        loading?.Cancel();
        preview?.Image.Dispose();
        preview = null;
        if (asked?.Source is not { } source || asked.SourceRect is not Rect window) return;
        var turn = loading = new CancellationTokenSource();
        _ = Load(asked, source.Id, window, turn.Token);
    }

    async Task Load(SelectionState.Pointed asked, uint source, Rect window, CancellationToken token)
    {
        try
        {
            // Don't fetch a window for every control crossed on the way.
            if (!state.WindowMode) await Task.Delay(110, token);
            var shot = await picture(source);
            if (token.IsCancellationRequested || shot is null) return;
            var portion = shot.Portion(Pick.Pixels(screen.ToDesktop(asked.Rect)), Pick.Pixels(screen.ToDesktop(window)));
            if (portion is null || token.IsCancellationRequested) return;
            var shown = asked.Window is null ? portion.Isolated(asked.Frame) : portion;
            preview = (asked, shown, shown.Image.ToSkImage(), Clock.Now);
            invalidate();
        }
        catch (OperationCanceledException) { }
    }

    // A drag

    /// <summary>One quiet corner on the dimmed screen, without a second selection outline.</summary>
    static void SuggestedCorner(SKCanvas canvas, Point end, Rect area)
    {
        double dx = end.X > area.MidX ? -1 : 1, dy = end.Y > area.MidY ? -1 : 1;
        using var corner = new SKPath();
        corner.MoveTo((float)(end.X + 23 * dx), (float)end.Y);
        corner.LineTo((float)end.X, (float)end.Y);
        corner.LineTo((float)end.X, (float)(end.Y + 23 * dy));
        using (var shadow = Drawing.Stroke(Drawing.Black(0.35), 4, round: true).Blurred(1))
        {
            canvas.Save();
            canvas.Translate(0, 1);
            canvas.DrawPath(corner, shadow);
            canvas.Restore();
        }
        using (var white = Drawing.Stroke(Drawing.White.Fade(0.85), 4, round: true)) canvas.DrawPath(corner, white);
        using var orange = Drawing.Stroke(Drawing.Orange, 2, round: true);
        canvas.DrawPath(corner, orange);
    }

    /// <summary>
    /// The frame of a drag: a plain white line under the hand, and the orange outline once it has
    /// caught on a clean fit, with the even room it leaves lightly tinted.
    /// </summary>
    void DragFrame(SKCanvas canvas, Rect area, double now, bool calm)
    {
        var bounds = new Rect(Point.Zero, screen.Points);
        if (state.Glide.Turn != glideTurn)
        {
            glideTurn = state.Glide.Turn;
            glideStart = now;
        }
        if (lastArea != area)
        {
            lastArea = area;
            areaSince = now;
        }
        var left = calm ? 0 : 1 - Easing.Out((now - glideStart) / 0.16);
        animating |= left > 0;
        var glide = state.Glide;
        var shown = new Rect(area.MinX + glide.Origin.X * left, area.MinY + glide.Origin.Y * left,
            Math.Max(0, area.Width + glide.Size.Width * left), Math.Max(0, area.Height + glide.Size.Height * left));
        var radius = state.Fit?.CornerRadius ?? 0;
        Drawing.Dim(canvas, bounds, shown, radius, Drawing.Black(0.48));
        if (state.Fit is { } fit)
        {
            // The room round what is held is tinted for a moment, to show that it is even.
            var tint = calm ? 0 : 0.16 * (1 - Easing.Out((now - areaSince - 0.3) / 0.4));
            animating |= !calm && now - areaSince < 0.7;
            var held = fit.Held.Intersection(shown);
            if (tint > 0 && !held.IsNull)
            {
                using var room = new SKPath { FillType = SKPathFillType.EvenOdd };
                room.AddRect(Drawing.R(shown));
                room.AddRect(Drawing.R(held));
                using var paint = Drawing.Fill(Drawing.Orange.Fade(tint));
                canvas.DrawPath(room, paint);
            }
            var frame = shown.Inset(-2);
            Drawing.FocusOutline(canvas, frame, radius + 2);
            if (!calm)
            {
                var progress = (now - areaSince - 0.12) / 0.36;
                animating |= progress < 1;
                Drawing.Pulse(canvas, frame, radius + 2, Drawing.Orange, progress);
            }
        }
        else
        {
            var frame = shown.Inset(-1.5);
            using (var shadow = Drawing.Stroke(Drawing.Black(0.5), 1.5).Blurred(1))
                canvas.DrawRect(Drawing.R(frame.Inset(0.75)), shadow);
            using var line = Drawing.Stroke(Drawing.White, 1.5);
            canvas.DrawRect(Drawing.R(frame.Inset(0.75)), line);
        }
    }

    /// <summary>
    /// The size, and the corner up close. Both stay beside the hand and off what is being taken,
    /// unless the screen ends there. Once it has caught, the size goes where it is for a click.
    /// </summary>
    void Callout(SKCanvas canvas, Rect area, Point pointer, Rect bounds)
    {
        var pixels = Pick.Pixels(screen.ToDesktop(area));
        var text = $"{pixels.Width} × {pixels.Height}";
        if (state.Fit is not null)
        {
            TextLabel(canvas, text, LabelSpot(area, bounds, 62));
            return;
        }
        var right = pointer.X >= area.MidX;
        var down = pointer.Y >= area.MidY;
        var sample = Setting.On(Setting.Magnifier) && !state.Recording && Still is { } still
            ? SmartSelect.Loupe(area, pointer, bounds.Size, new Size(still.Width, still.Height), LoupeSize / 2 / 4)
            : null;
        var size = sample is null ? new Size(76, 26) : new Size(LoupeSize, LoupeSize + 34);
        var edge = new Point(right ? Math.Max(pointer.X, area.MaxX) : Math.Min(pointer.X, area.MinX),
            down ? Math.Max(pointer.Y, area.MaxY) : Math.Min(pointer.Y, area.MinY));
        var spots = new[] { (true, true), (true, false), (false, true), (false, false) }.Select(s =>
            new Rect(right == s.Item1 ? edge.X + 12 : edge.X - 12 - size.Width,
                down == s.Item2 ? edge.Y + 12 : edge.Y - 12 - size.Height, size.Width, size.Height)).ToList();
        var best = spots.FirstOrDefault(s => bounds.Inset(8, 8).Contains(s));
        if (best.IsNull || best.Width == 0) best = spots[3];
        if (sample is { } loupe) Loupe(canvas, area, pointer, bounds, loupe, new Point(best.MidX, best.MinY + LoupeSize / 2));
        TextLabel(canvas, text, new Point(best.MidX, best.MaxY - 13));
    }

    /// <summary>
    /// The moving corner of the frame, four times as large, as it lies on the picture. Only the
    /// small patch around it is resampled. The saved screenshot still comes directly from the
    /// frozen screen.
    /// </summary>
    void Loupe(SKCanvas canvas, Rect area, Point pointer, Rect bounds, (Rect Crop, Point Offset) sample, Point centre)
    {
        if (Still is not { } still) return;
        const double zoom = 4;
        var middle = LoupeSize / 2;
        var circle = new Rect(centre.X - middle, centre.Y - middle, LoupeSize, LoupeSize);
        // Shares of a point to a pixel on each side.
        double sx = still.Width / bounds.Width, sy = still.Height / bounds.Height;

        using (var shadow = Drawing.Fill(Drawing.Black(0.35)).Blurred(3))
            canvas.DrawCircle((float)centre.X, (float)centre.Y + 2, (float)middle, shadow);
        canvas.Save();
        using (var clip = new SKPath())
        {
            clip.AddCircle((float)centre.X, (float)centre.Y, (float)middle);
            canvas.ClipPath(clip, antialias: true);
        }
        using (var black = Drawing.Fill(SKColors.Black)) canvas.DrawRect(Drawing.R(circle), black);
        var patch = new Rect(circle.MinX + sample.Offset.X * zoom, circle.MinY + sample.Offset.Y * zoom,
            sample.Crop.Width * zoom / sx, sample.Crop.Height * zoom / sy);
        canvas.DrawImage(still, Drawing.R(sample.Crop), Drawing.R(patch), new SKSamplingOptions(SKFilterMode.Nearest, SKMipmapMode.None), null);
        // What the frame takes is clear, and the rest is dimmed.
        var inside = new Rect(centre.X + (pointer.X >= area.MidX ? -middle : middle) - middle,
            centre.Y + (pointer.Y >= area.MidY ? -middle : middle) - middle, LoupeSize, LoupeSize);
        Drawing.Dim(canvas, circle, inside, 0, Drawing.Black(0.48));
        using (var shadow = Drawing.Stroke(Drawing.Black(0.6), 1.5).Blurred(1)) canvas.DrawRect(Drawing.R(inside), shadow);
        using (var line = Drawing.Stroke(Drawing.White, 1.5)) canvas.DrawRect(Drawing.R(inside), line);
        canvas.Restore();
        using var edge = Drawing.Stroke(Drawing.White, 2);
        canvas.DrawCircle((float)centre.X, (float)centre.Y, (float)(middle - 1), edge);
    }

    // Before a drag

    void Guides(SKCanvas canvas, Point pointer, Rect bounds, bool labelled)
    {
        var alpha = labelled ? 0.45 : 0.22;
        using (var line = Drawing.Fill(Drawing.White.Fade(alpha)))
        {
            canvas.DrawRect(0, (float)pointer.Y.Rounded(), (float)bounds.Width, 1, line);
            canvas.DrawRect((float)pointer.X.Rounded(), 0, 1, (float)bounds.Height, line);
        }
        if (!labelled) return;
        var right = pointer.X + 110 < bounds.MaxX;
        var down = pointer.Y + 44 < bounds.MaxY;
        const string text = "Drag an area";
        var width = Drawing.Width(text, Drawing.Font(11.5, SKFontStyleWeight.Medium)) + 22;
        var x = right ? pointer.X + 14 : pointer.X - 96;
        var y = down ? pointer.Y + 14 : pointer.Y - 38;
        TextLabel(canvas, text, new Point(x + width / 2, y + 13));
    }
}
