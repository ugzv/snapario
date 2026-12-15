namespace Snapario.Core;

/// <summary>
/// When the trackpad gives a tap while something is picked. A tap says "this is it": once as a
/// thing is found, once for each change asked for, and once as it is taken.
/// </summary>
public record struct Feel
{
    public enum Moment
    {
        /// <summary>The hand stopped on a thing, or a drag caught on it.</summary>
        Found,
        /// <summary>The wheel or a key changed the selection.</summary>
        Stepped,
        /// <summary>The button was let go on it.</summary>
        Taken,
    }

    readonly record struct Felt(Rect Rect, double? Left);

    /// <summary>What was felt, and when the selection left it, if it did. Replaced, never changed, so a copy stays a copy.</summary>
    Felt[] felt = [];
    double last = double.NegativeInfinity;
    /// <summary>A thing left for less than this was only slipped off.</summary>
    const double Slip = 1.0;

    public Feel() { }

    /// <summary>
    /// Whether to tap now that the selection is on <paramref name="rect"/>. One refused for coming too soon
    /// after another can be asked for again.
    /// </summary>
    public bool Taps(Rect rect, double time, Moment moment)
    {
        var index = Array.FindIndex(felt, f => f.Rect.IsClose(rect, 4));
        var known = index >= 0 && (felt[index].Left is double left ? time - left < Slip : true);
        if (known) Set(index, null);
        var since = time - last;
        var taps = moment switch
        {
            // Shorter than the wait for a hand to stop, so stopping right after a step is felt.
            Moment.Found => !known && since >= 0.13,
            Moment.Stepped => since >= 0.08,
            // Finding it and taking it in one go is one thing to feel, not two.
            _ => since >= (known ? 0.4 : 0.08),
        };
        if (!taps) return false;
        if (index >= 0) Set(index, null); else felt = [.. felt, new Felt(rect, null)];
        last = time;
        return true;
    }

    void Set(int index, double? left)
    {
        var items = (Felt[])felt.Clone();
        items[index] = items[index] with { Left = left };
        felt = items;
    }

    /// <summary>The selection has gone from <paramref name="rect"/> to something else, or to nothing.</summary>
    public void Leaves(Rect rect, double time)
    {
        var index = Array.FindIndex(felt, f => f.Rect.IsClose(rect, 4));
        if (index >= 0) Set(index, time);
    }

    /// <summary>A drag has begun or ended, so what was felt before can be felt again.</summary>
    public void StartAgain() => felt = [];
}

public static partial class SmartSelect
{
    /// <summary>Whether what is picked was clearly seen: something with an edge, or writing that was read.</summary>
    public static bool IsSure(ScreenBox box) =>
        box.Kind == ScreenBox.Kinds.Surface || box.Kind == ScreenBox.Kinds.Picture || box.Room != null;
}
