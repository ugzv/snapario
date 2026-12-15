namespace Snapario.Core;

/// <summary>Which stills of a recording are worth showing.</summary>
public static class Moments
{
    /// <summary>
    /// From <paramref name="count"/> samples: the first, each that differs from the one chosen last, and the
    /// last. More than <paramref name="most"/> are thinned evenly, keeping both ends.
    /// </summary>
    public static List<int> WorthShowing(int count, int most, Func<int, int, bool> differs)
    {
        if (!(count > 0 && most > 0)) return [];
        var chosen = new List<int> { 0 };
        for (var sample = 1; sample < Math.Max(count, 1); sample++)
        {
            if (differs(chosen[^1], sample)) chosen.Add(sample);
        }
        // How it ended matters even when little changed on the way there.
        if (chosen[^1] != count - 1) chosen.Add(count - 1);
        if (chosen.Count <= most) return chosen;
        if (most <= 1) return [chosen[0]];
        return Enumerable.Range(0, most).Select(i => chosen[i * (chosen.Count - 1) / (most - 1)]).ToList();
    }
}
