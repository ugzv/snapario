using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Snapario.Core;
using Windows.UI.ViewManagement;

namespace Snapario.Capture;

/// <summary>Seconds on a clock that only runs forward, for animations and for the pace of a hand.</summary>
static class Clock
{
    static readonly Stopwatch watch = Stopwatch.StartNew();
    public static double Now => watch.Elapsed.TotalSeconds;
}

/// <summary>Something to do once a moment has passed, unless something else comes first.</summary>
sealed class Pause
{
    // Asked for with each move of the pointer, so one timer rather than a task to cancel each time.
    DispatcherQueueTimer? timer;
    Action? next;

    public void Cancel() => timer?.Stop();

    public void Then(int milliseconds, Action act)
    {
        if (timer is null)
        {
            timer = App.Current!.Queue.CreateTimer();
            timer.IsRepeating = false;
            timer.Tick += (_, _) =>
            {
                try { next?.Invoke(); }
                catch (Exception e) { Trail.Note($"What was to follow failed: {e}"); }
            };
        }
        timer.Stop();
        next = act;
        timer.Interval = TimeSpan.FromMilliseconds(milliseconds);
        timer.Start();
    }
}

/// <summary>Whether the person has turned animations off in Windows.</summary>
static class Calm
{
    static bool value;
    static double askedAt = double.NegativeInfinity;

    public static bool On
    {
        get
        {
            // Asked once a second at most: the answer rarely changes, and asking is not free.
            if (Clock.Now - askedAt < 1) return value;
            askedAt = Clock.Now;
            try { value = !new UISettings().AnimationsEnabled; }
            catch (Exception) { value = false; }
            return value;
        }
    }
}

static class Easing
{
    /// <summary>SwiftUI's easeOut, near enough: quick at first, then settling.</summary>
    public static double Out(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return 1 - (1 - t) * (1 - t) * (1 - t);
    }

    /// <summary>How far a spring has come after so many seconds: a little past its end, and back. It rests after <see cref="SpringTime"/>.</summary>
    public static double Spring(double seconds)
    {
        const double damping = 0.62, omega = 2 * Math.PI / 0.28;
        if (seconds <= 0) return 0;
        if (seconds >= SpringTime) return 1;
        var turning = omega * Math.Sqrt(1 - damping * damping);
        return 1 - Math.Exp(-damping * omega * seconds) * (Math.Cos(turning * seconds) + damping * omega / turning * Math.Sin(turning * seconds));
    }

    public const double SpringTime = 0.5;
}

/// <summary>A number that moves to its next value over a short time and can be turned round on the way.</summary>
sealed class Eased(double value = 0)
{
    double from = value, to = value, start, duration;

    public double Target => to;

    public double At(double now)
    {
        if (duration <= 0 || now >= start + duration) return to;
        return from + (to - from) * Easing.Out((now - start) / duration);
    }

    public bool Active(double now) => duration > 0 && now < start + duration;

    /// <summary>Goes to <paramref name="target"/>; with no duration it is there at once.</summary>
    public void To(double target, double now, double seconds = 0)
    {
        if (target == to) return;
        from = seconds > 0 ? At(now) : target;
        to = target;
        start = now;
        duration = seconds;
    }
}

/// <summary>A box that glides to its next place: its outline, its corner and its label travel together.</summary>
sealed class EasedRect
{
    Rect from, to;
    double fromRadius, toRadius, start, duration;
    bool has;

    public bool Has => has;
    public Rect Target => to;

    public (Rect Rect, double Radius) At(double now)
    {
        if (duration <= 0 || now >= start + duration) return (to, toRadius);
        var p = Easing.Out((now - start) / duration);
        double L(double a, double b) => a + (b - a) * p;
        return (new Rect(L(from.MinX, to.MinX), L(from.MinY, to.MinY), L(from.Width, to.Width), L(from.Height, to.Height)),
            L(fromRadius, toRadius));
    }

    public bool Active(double now) => duration > 0 && now < start + duration;

    public void To(Rect rect, double radius, double now, double seconds)
    {
        if (has && rect == to && radius == toRadius) return;
        (from, fromRadius) = has && seconds > 0 ? At(now) : (rect, radius);
        (to, toRadius, start, duration, has) = (rect, radius, now, seconds, true);
    }

    public void Clear() => has = false;
}
