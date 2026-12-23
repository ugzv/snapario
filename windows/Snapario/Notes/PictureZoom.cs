using Microsoft.UI.Dispatching;
using Snapario.Core;
using Windows.System;

namespace Snapario.Notes;

/// <summary>
/// How far the picture in the editor is zoomed and moved, and the wheel, pinch and key input that
/// does it. Sizes are view points in the room the picture has in the window.
/// </summary>
sealed class PictureZoom
{
    const double Lowest = 1, Highest = 8;
    /// <summary>One click of a mouse wheel zooms by this factor, one press of Ctrl+ or Ctrl- too.</summary>
    const double Step = 1.25;
    /// <summary>A wheel notch reports this much. A touchpad reports less, and moves smoothly.</summary>
    const int Notch = 120;

    /// <summary>
    /// How much larger than "fits the window" the picture is shown. 1 shows all of it. While a zoom
    /// is under way this is where it ends; <see cref="ShownScale"/> is where it is now.
    /// </summary>
    public double Scale { get; private set; } = 1;
    /// <summary>How far the zoomed picture is moved off centre, where it ends.</summary>
    public Size Pan { get; private set; } = Size.Zero;
    public double ShownScale { get; private set; } = 1;
    public Size ShownPan { get; private set; } = Size.Zero;
    /// <summary>The picture's own size, once it is read.</summary>
    public Size Picture
    {
        get => picture;
        set
        {
            picture = value;
            SettleHome();
        }
    }
    /// <summary>The zoom it opens at: all of it, or for a long page as wide as it is read, from its top.</summary>
    public double Home { get; private set; } = 1;
    /// <summary>A long page is no wider than this many points at first.</summary>
    const double ReadingWidth = 900;
    Size picture = Size.Zero;
    /// <summary>The room the picture has in the window.</summary>
    public Size Room { get; private set; } = Size.Zero;
    /// <summary>Where the pointer is in that room, or null when it is elsewhere. Zooming aims here.</summary>
    public Point? Pointer { get; set; }
    /// <summary>True while Space is held: a drag then moves the picture instead of marking a part.</summary>
    public bool SpaceDown { get; private set; }
    /// <summary>True while the picture is being dragged around, by Space-drag or the wheel button.</summary>
    public bool Grabbing { get; private set; }
    /// <summary>Called when anything the picture is drawn from changed.</summary>
    public event Action? Changed;

    Size? panFrom;
    readonly Microsoft.UI.Dispatching.DispatcherQueueTimer timer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
    DateTimeOffset started;
    (double Scale, Size Pan) from;

    public PictureZoom()
    {
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) => Tick();
    }

    public void Stop() => timer.Stop();

    public void Fit(Size room)
    {
        Room = room;
        Settle(Scale, Clamped(Pan, Scale));
        SettleHome();
    }

    /// <summary>Works out where it opens, and goes there if it has not been zoomed since.</summary>
    void SettleHome()
    {
        var fit = FitSize(Room);
        var before = Home;
        if (Picture == Size.Zero || Room == Size.Zero || fit.Width <= 0) return;
        Home = TallPicture.IsTall(Picture) ? Math.Max(1, Math.Min(Room.Width, ReadingWidth) / fit.Width) : 1;
        if (Home == before || Scale != before) return;
        Settle(Home, Clamped(before == 1 ? new Size(0, double.MaxValue) : Pan, Home));
    }

    /// <summary>
    /// The pixels the picture's longer side needs to look sharp: what the room shows, in steps so
    /// that resizing the window asks for few, or all there are once zoomed in.
    /// </summary>
    public int Pixels(double density)
    {
        if (Scale != 1) return int.MaxValue;
        return Math.Max((int)Math.Ceiling(Math.Max(Room.Width, Room.Height) * density / 512), 2) * 512;
    }

    /// <summary>The largest size at which the whole picture fits the room.</summary>
    public Size FitSize(Size room)
    {
        if (!(Picture.Width > 0 && Picture.Height > 0 && room.Width > 0 && room.Height > 0)) return room;
        var scale = Math.Min(room.Width / Picture.Width, room.Height / Picture.Height);
        return new Size(Picture.Width * scale, Picture.Height * scale);
    }

    /// <summary>Keeps the picture from being moved further than its own edges.</summary>
    Size Clamped(Size pan, double scale)
    {
        var fit = FitSize(Room);
        var reachX = Math.Max((fit.Width * scale - Room.Width) / 2, 0);
        var reachY = Math.Max((fit.Height * scale - Room.Height) / 2, 0);
        return new Size(Math.Min(Math.Max(pan.Width, -reachX), reachX), Math.Min(Math.Max(pan.Height, -reachY), reachY));
    }

    /// <summary>Moves to a state at once, with no zoom under way.</summary>
    void Settle(double scale, Size pan)
    {
        timer.Stop();
        (Scale, Pan, ShownScale, ShownPan) = (scale, pan, scale, pan);
        Changed?.Invoke();
    }

    void Move(double x, double y) => Settle(Scale, Clamped(new Size(Pan.Width + x, Pan.Height + y), Scale));

    /// <summary>Zooms so that the spot under <paramref name="point"/> stays under it. With no point, the middle stays.</summary>
    public void ZoomTo(double wanted, Point? point = null, bool animated = false)
    {
        var scale = Math.Min(Math.Max(wanted, Lowest), Math.Max(Highest, Home * 4));
        if (scale == Scale || Room == Size.Zero) return;
        var middle = new Point(Room.Width / 2, Room.Height / 2);
        var at = point ?? middle;
        var ratio = scale / Scale;
        // The picture's centre moves away from the fixed spot by the same factor it grows.
        var centre = new Point(at.X - (at.X - middle.X - Pan.Width) * ratio, at.Y - (at.Y - middle.Y - Pan.Height) * ratio);
        var moved = Clamped(new Size(centre.X - middle.X, centre.Y - middle.Y), scale);
        if (!animated)
        {
            Settle(scale, moved);
            return;
        }
        from = (ShownScale, ShownPan);
        (Scale, Pan) = (scale, moved);
        started = DateTimeOffset.Now;
        timer.Start();
        Changed?.Invoke();
    }

    void Tick()
    {
        var t = Math.Min((DateTimeOffset.Now - started).TotalSeconds / 0.18, 1);
        // Ease out: quick at first, then settling.
        var eased = 1 - Math.Pow(1 - t, 3);
        ShownScale = from.Scale + (Scale - from.Scale) * eased;
        ShownPan = new Size(from.Pan.Width + (Pan.Width - from.Pan.Width) * eased, from.Pan.Height + (Pan.Height - from.Pan.Height) * eased);
        if (t >= 1)
        {
            timer.Stop();
            (ShownScale, ShownPan) = (Scale, Pan);
        }
        Changed?.Invoke();
    }

    // Dragging with Space held

    /// <summary>The picture follows a drag that began <paramref name="translation"/> ago.</summary>
    public void Drag(Size translation)
    {
        var start = panFrom ?? Pan;
        panFrom = start;
        Grabbing = true;
        Settle(Scale, Clamped(new Size(start.Width + translation.Width, start.Height + translation.Height), Scale));
    }

    public void EndDrag()
    {
        panFrom = null;
        Grabbing = false;
        Changed?.Invoke();
    }

    /// <summary>Pressing the wheel and dragging moves the picture, as in most viewers.</summary>
    public void Grab(bool on)
    {
        Grabbing = on;
        panFrom = null;
        Changed?.Invoke();
    }

    /// <summary>Moves the picture by a few points, as a wheel or a touchpad scroll does when zoomed in.</summary>
    public void Nudge(double x, double y) => Move(x, y);

    // Events. Each returns true when it took the event.

    /// <summary>Space turns a drag into moving the picture; Ctrl with 0, + or - zooms.</summary>
    public bool KeyDown(VirtualKey key, bool ctrl)
    {
        if (key == VirtualKey.Space && !ctrl)
        {
            var was = SpaceDown;
            SpaceDown = true;
            // Key repeat keeps coming while Space is held.
            if (!was) Changed?.Invoke();
            return true;
        }
        if (!ctrl) return false;
        switch ((int)key)
        {
            case (int)VirtualKey.Number0 or (int)VirtualKey.NumberPad0: ZoomTo(Home, animated: true); break;
            // The plus key on a main keyboard is the = key without Shift: OemPlus. Also the numpad's.
            case 187 or (int)VirtualKey.Add: ZoomTo(Scale * Step, Pointer, true); break;
            case 189 or (int)VirtualKey.Subtract: ZoomTo(Scale / Step, Pointer, true); break;
            default: return false;
        }
        return true;
    }

    public bool KeyUp(VirtualKey key)
    {
        if (key != VirtualKey.Space || !SpaceDown) return false;
        SpaceDown = false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Forgets keys that were let go while another window had them.</summary>
    public void ReleaseKeys()
    {
        if (!SpaceDown) return;
        SpaceDown = false;
        Changed?.Invoke();
    }

    /// <summary>
    /// The wheel over the picture. With Ctrl it zooms: a wheel that clicks moves a step at a time, eased
    /// so it does not jump, and a touchpad, which reports fine movement, is followed as it goes.
    /// Without Ctrl it moves a picture that is zoomed in, up and down, or sideways with Shift.
    /// </summary>
    public bool Wheel(int delta, bool ctrl, bool shift)
    {
        if (Pointer is not Point pointer || Picture == Size.Zero || delta == 0) return false;
        if (ctrl)
        {
            if (delta % Notch == 0) ZoomTo(Scale * Math.Pow(Step, delta / Notch), pointer, true);
            else ZoomTo(Scale * Math.Exp(delta * 0.0015), pointer);
            return true;
        }
        if (Scale <= 1) return false;
        var points = delta / (double)Notch * 60;
        if (shift) Move(points, 0); else Move(0, points);
        return true;
    }

    /// <summary>Two fingers: the picture grows by <paramref name="ratio"/> about the middle between them.</summary>
    public void Pinch(double ratio, Point middle, Size moved)
    {
        if (Picture == Size.Zero) return;
        ZoomTo(Scale * ratio, middle);
        if (moved != Size.Zero) Move(moved.Width, moved.Height);
    }
}
