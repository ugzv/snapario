using System.Diagnostics;
using Microsoft.UI.Xaml.Media;
using Snapario.Capture;
using Microsoft.UI.Dispatching;

namespace Snapario.Shelf;

/// <summary>The curves the shelf's motion follows: CoreAnimation's timing functions, which are cubic beziers.</summary>
static class Ease
{
    public static readonly Func<double, double> Out = Curve(0, 0, 0.58, 1);
    public static readonly Func<double, double> In = Curve(0.42, 0, 1, 1);
    public static readonly Func<double, double> InOut = Curve(0.42, 0, 0.58, 1);

    /// <summary>The curve through (0,0) and (1,1) with these two control points, as CAMediaTimingFunction.</summary>
    public static Func<double, double> Curve(double x1, double y1, double x2, double y2) => t =>
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        // Find the bezier's own parameter for this x, by bisection, then read y there.
        double lo = 0, hi = 1, s = t;
        for (var i = 0; i < 24; i++)
        {
            s = (lo + hi) / 2;
            var x = At(s, x1, x2);
            if (x < t) lo = s; else hi = s;
        }
        return At(s, y1, y2);
    };

    static double At(double s, double p1, double p2) => 3 * (1 - s) * (1 - s) * s * p1 + 3 * (1 - s) * s * s * p2 + s * s * s;

    /// <summary>
    /// A spring that settles on 1, like CASpringAnimation(perceptualDuration:, bounce:), and how long
    /// it takes to settle. A bounce of 0.3 overshoots a little.
    /// </summary>
    public static (Func<double, double> Curve, double Seconds) Spring(double perceptual, double bounce)
    {
        var damping = 1 - bounce;
        var omega = 2 * Math.PI / perceptual;
        var damped = omega * Math.Sqrt(Math.Max(1 - damping * damping, 1e-6));
        var settle = Math.Log(1000) / (damping * omega);
        double Of(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            var seconds = t * settle;
            var decay = Math.Exp(-damping * omega * seconds);
            return 1 - decay * (Math.Cos(damped * seconds) + damping * omega / damped * Math.Sin(damped * seconds));
        }
        return (Of, settle);
    }
}

/// <summary>
/// Runs the shelf's motions together on the next WinUI frame. A timer covers a flight over
/// the desktop while there is no XAML window to draw.
/// </summary>
static class Animator
{
    public sealed class Job
    {
        internal double Start, Length;
        internal Action<double> Step = null!;
        internal Action? Done;
        internal bool Over;
        /// <summary>Stops it where it is. Its end is not run.</summary>
        public void Cancel() => Over = true;
    }

    static readonly List<Job> jobs = [];
    static readonly Stopwatch clock = Stopwatch.StartNew();
    static DispatcherQueueTimer? fallback;
    static double lastWinUIFrame;

    /// <summary>Calls <paramref name="step"/> with 0 to 1 over <paramref name="seconds"/>, then <paramref name="done"/>.</summary>
    public static Job Run(double seconds, Action<double> step, Action? done = null)
    {
        var job = new Job { Start = clock.Elapsed.TotalSeconds, Length = Math.Max(seconds, 0.001), Step = step, Done = done };
        if (Calm.On)
        {
            step(1);
            job.Over = true;
            done?.Invoke();
            return job;
        }
        jobs.Add(job);
        step(0);
        if (fallback is null)
        {
            lastWinUIFrame = clock.Elapsed.TotalSeconds;
            CompositionTarget.Rendering += Frame;
            fallback = App.Current!.Queue.CreateTimer();
            fallback.Interval = TimeSpan.FromMilliseconds(16);
            fallback.Tick += Fallback;
            fallback.Start();
        }
        return job;
    }

    /// <summary>Runs <paramref name="run"/> after a wait, on the UI thread.</summary>
    public static Job After(double seconds, Action run) => Run(seconds, _ => { }, run);

    static void Frame(object? sender, object args)
    {
        lastWinUIFrame = clock.Elapsed.TotalSeconds;
        Tick();
    }

    static void Fallback(DispatcherQueueTimer timer, object args)
    {
        if (clock.Elapsed.TotalSeconds - lastWinUIFrame >= 0.024) Tick();
    }

    static void Tick()
    {
        var now = clock.Elapsed.TotalSeconds;
        foreach (var job in jobs.ToArray())
        {
            if (!job.Over)
            {
                var t = Math.Clamp((now - job.Start) / job.Length, 0, 1);
                try
                {
                    job.Step(t);
                    if (t >= 1)
                    {
                        job.Over = true;
                        job.Done?.Invoke();
                    }
                }
                catch (Exception)
                {
                    job.Over = true;
                }
            }
            if (job.Over) jobs.Remove(job);
        }
        if (jobs.Count > 0 || fallback is null) return;
        CompositionTarget.Rendering -= Frame;
        fallback.Stop();
        fallback.Tick -= Fallback;
        fallback = null;
    }
}
