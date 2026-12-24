namespace Snapario.Core;

/// <summary>
/// Turns the pilot's steady pushes into turns of a mouse wheel. Windows has no way to push a page
/// by so many points: it takes wheel turns, and each app decides how far one of them goes. So this
/// starts from what browsers do and then goes by how far the page was seen to move.
/// The Mac scrolls by points, and has no such thing.
/// </summary>
public sealed class WheelPacer
{
    /// <summary>One turn of a wheel, as Windows counts it.</summary>
    public const int Notch = 120;
    /// <summary>What browsers move a page by for one notch, in points.</summary>
    const double Usual = 100;

    /// <summary>A low place gets half notches, or one turn would take most of it out of sight.</summary>
    public int Delta { get; }
    /// <summary>Points one turn of <see cref="Delta"/> is taken to move the page.</summary>
    public double Step { get; private set; }

    /// <summary>Points pushed and not yet turned. Below zero after a turn, which goes ahead of them.</summary>
    double owed;
    /// <summary>
    /// The furthest a turn may go ahead. The pilot stops pushing when nothing moves for so much of
    /// what is in sight, so a turn that stood for more would never be followed by another.
    /// </summary>
    readonly double ahead;
    int way;
    int turns;
    double from;

    public WheelPacer(double height)
    {
        Delta = height >= 360 ? Notch : Notch / 2;
        Step = Usual * Delta / Notch;
        ahead = height * 0.25;
    }

    /// <summary>
    /// The wheel to turn now for a push of <paramref name="points"/>: <see cref="Delta"/> to go on down the
    /// page, its negative to go back up, or nothing. <paramref name="place"/> is how far down the page is
    /// known to be, in points.
    /// </summary>
    public int Turn(int points, double place)
    {
        if (points == 0) return 0;
        var now = Math.Sign(points);
        if (now != way)
        {
            // Turned round, so what was counted says nothing about this way.
            (way, owed, turns, from) = (now, 0, 0, place);
        }
        // How far one turn has been going; the last one may still be on its way. It is told twice
        // near the start and then kept, or the turns into the end of a page would shrink it.
        var moved = Math.Abs(place - from);
        if (turns is 3 or 8 && moved > 0) Step = Math.Clamp(moved / (turns - 1), Usual / 5, Usual * 6);
        owed += Math.Abs(points);
        if (owed <= 0) return 0;
        owed = Math.Max(owed - Step, -ahead);
        turns++;
        return now * Delta;
    }
}
