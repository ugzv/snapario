using Microsoft.UI.Dispatching;
using Snapario.Core;

namespace Snapario.Shelf;

/// <summary>
/// When the shelf leaves by itself. Showing it starts a wait, and a newer reason to hide, or to
/// stay, replaces the one waiting. A shelf in use stays: under the pointer, during a drag, with a
/// menu or a preview open, or while a notes window is open.
/// </summary>
sealed class ShelfTimeout
{
    /// <summary>How long the shelf stays after something was dropped or copied out of it, so it can be grabbed again for a second drop.</summary>
    public static readonly TimeSpan AfterUse = TimeSpan.FromSeconds(6);
    /// <summary>Long enough to undo.</summary>
    public static readonly TimeSpan AfterClearing = TimeSpan.FromSeconds(10);
    /// <summary>The same for a shelf the person opened: they wanted it there, so it gets much longer.</summary>
    public static readonly TimeSpan AskedFor = TimeSpan.FromSeconds(300);
    /// <summary>How long a shelf that opened by itself stays while nothing on it gets used.</summary>
    public static TimeSpan Unused => TimeSpan.FromSeconds(Setting.Get<int?>(Setting.ShelfDelay) is int s and (10 or 30 or 60 or 120) ? s : 30);

    /// <summary>A shelf about to leave unused fades for this long first, so it never just vanishes.</summary>
    static readonly TimeSpan Warning = TimeSpan.FromSeconds(4);
    /// <summary>How often to look again while the shelf is in use.</summary>
    static readonly TimeSpan InUseRecheck = TimeSpan.FromSeconds(1.5);

    readonly ShelfPanel panel;
    readonly ShelfStore store;
    readonly DispatcherQueueTimer hide;
    readonly DispatcherQueueTimer fade;
    /// <summary>The wait that is running, and what comes after it.</summary>
    TimeSpan delay;
    TimeSpan? rest;
    TimeSpan lastDelay = Unused;

    public ShelfTimeout(ShelfPanel panel, ShelfStore store)
    {
        this.panel = panel;
        this.store = store;
        var queue = App.Current!.Queue;
        hide = queue.CreateTimer();
        hide.IsRepeating = false;
        hide.Tick += (_, _) => Leave();
        fade = queue.CreateTimer();
        fade.IsRepeating = false;
        fade.Tick += (_, _) =>
        {
            if (panel.IsShown && !InUse) panel.Fade(true);
        };
    }

    internal ShelfPanel Panel => panel;
    internal ShelfStore Store => store;

    /// <summary>
    /// Hides the shelf after <paramref name="wait"/>, in place of any hide already waiting. Once a
    /// shelf in use is free again it gets the same wait anew (<paramref name="then"/>), so it never
    /// leaves the moment the pointer does.
    /// </summary>
    public void HideAfter(TimeSpan wait, TimeSpan? then = null)
    {
        Hold();
        delay = wait;
        rest = then;
        lastDelay = then ?? wait;
        // The long waits end with a fade. The short one after a drop needs none.
        if (wait > Warning * 2)
        {
            fade.Interval = wait - Warning;
            fade.Start();
        }
        hide.Interval = wait;
        hide.Start();
    }

    void Leave()
    {
        if (!panel.IsShown) return;
        if (InUse) HideAfter(InUseRecheck, rest ?? delay);
        else if (rest is TimeSpan again) HideAfter(again);
        else panel.Hide();
    }

    /// <summary>
    /// Pointing at the shelf, and leaving it again, starts its wait anew. So it never fades right
    /// after you looked at it.
    /// </summary>
    public void Restart()
    {
        if (panel.IsShown) HideAfter(lastDelay);
    }

    /// <summary>Stops the clock, as while the shelf's menu is open.</summary>
    public void Hold()
    {
        hide.Stop();
        fade.Stop();
        panel.Fade(false);
    }

    bool InUse =>
        panel.ContainsCursor() || store.Dragging.Count != 0 || panel.Previewer.IsOpen || panel.MenuIsOpen || Notes.MarkerEditor.HasOpen;
}
