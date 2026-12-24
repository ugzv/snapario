namespace Snapario.Core;

/// <summary>
/// Decides how to scroll a page to its end for someone: how far to push it next, when to wait and
/// when it is over. It only ever goes by what the page was seen to do, so it works for an app
/// that scrolls slowly, loads more as it goes, or takes scrolling the other way round.
/// </summary>
public sealed class ScrollPilot
{
    public readonly record struct Step(Step.Kinds Kind, int Points = 0)
    {
        public enum Kinds
        {
            /// <summary>Push the page on by <see cref="Step.Points"/>, or back when below zero.</summary>
            Push,
            Wait,
            /// <summary>The page does not go on any further.</summary>
            Ended,
            /// <summary>It never moved, or lost its place for good. Someone has to do it by hand.</summary>
            Stuck,
        }

        public static Step Wait => new(Kinds.Wait);
        public static Step Ended => new(Kinds.Ended);
        public static Step Stuck => new(Kinds.Stuck);
        public static Step Push(int points) => new(Kinds.Push, points);
    }

    /// <summary>
    /// Points a second. A thing on the page stays in sight for most of a second, so that what loads
    /// late has loaded.
    /// </summary>
    readonly double speed;
    readonly double height;
    /// <summary>Less than one after it went too fast.</summary>
    double care = 1;
    /// <summary>Below zero where the page goes the other way than pushed.</summary>
    double way = 1;
    double? before;
    /// <summary>Part of a point still to push.</summary>
    double rest;
    double? began;
    int place;
    bool hasMoved;
    double movedAt;
    /// <summary>Pushed since the page last moved.</summary>
    double pushed;
    /// <summary>Since when nothing came of pushing, and how many times it was tried again.</summary>
    double? restingSince;
    int tries;
    double? lostSince;
    int losses;

    /// <summary>It takes a moment to reach full speed.</summary>
    const double Start = 0.35;
    /// <summary>Nothing moving for this long is a page at its end, or one that loads more.</summary>
    const double Patience = 0.4;
    /// <summary>The time it then gets to load.</summary>
    const double Loading = 0.8;

    /// <summary><paramref name="height"/> is how much of the page is in sight, in points.</summary>
    public ScrollPilot(double height)
    {
        this.height = height;
        speed = Math.Min(Math.Max(height * 1.15, 320), 1400);
    }

    /// <summary>What to do now. <paramref name="now"/> is how far down the page is known to be, in points.</summary>
    public Step Next(double time, int now, bool isLost)
    {
        var passed = Math.Min(time - (before ?? time), 0.05);
        before = time;
        if (began == null) (began, movedAt, place) = (time, time, now);
        if (now != place)
        {
            // Wheels and tools can turn scrolling round. The first move tells.
            if (!hasMoved && now < place) way = -way;
            (place, movedAt, hasMoved, pushed, restingSince, tries) = (now, time, true, 0, null, 0);
        }
        if (isLost) return FindBack(time, passed);
        if (lostSince != null)
        {
            // Found again. From here on it goes more slowly for a while.
            (lostSince, movedAt, pushed, care, began) = (null, time, 0, 0.5, time);
        }
        if (hasMoved) losses = time - movedAt < 0.2 && care >= 1 ? 0 : losses;
        care = Math.Min(1, care + passed * 0.15);

        if (restingSince is double since)
        {
            if (time - since < Loading) return Step.Wait;
            if (tries >= 2) return hasMoved ? Step.Ended : Step.Stuck;
            (restingSince, movedAt, pushed) = (null, time, 0);
        }
        if (time - movedAt > Patience && pushed > 24)
        {
            (restingSince, tries) = (time, tries + 1);
            return Step.Wait;
        }
        // A slow app gets to catch up, or it would jump past what has been seen.
        if (pushed >= height * 0.35) return Step.Wait;
        var eased = Math.Min(1, 0.15 + (time - (began ?? time)) / Start);
        return Push(speed * care * eased * passed);
    }

    /// <summary>Goes back a little to what is known.</summary>
    Step FindBack(double time, double passed)
    {
        if (lostSince == null) (lostSince, losses, rest, pushed) = (time, losses + 1, 0, 0);
        if (losses > 4 || lostSince is not double since || time - since >= 3) return Step.Stuck;
        // Often the next frame is one it knows.
        if (time - since <= 0.25 || pushed >= height * 0.8) return Step.Wait;
        return Push(-speed * 0.6 * passed);
    }

    Step Push(double distance)
    {
        rest += distance;
        var whole = Math.Truncate(rest);
        rest -= whole;
        pushed += Math.Abs(whole);
        return whole == 0 ? Step.Wait : Step.Push((int)(whole * way));
    }
}
