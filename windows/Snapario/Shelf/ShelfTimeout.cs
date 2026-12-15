namespace Snapario.Shelf;

/// <summary>When the shelf leaves by itself. STUB: the shelf port replaces this file, keeping this API.</summary>
sealed class ShelfTimeout(ShelfPanel panel, Core.ShelfStore store)
{
    /// <summary>How long the shelf stays after something was dropped or copied out of it.</summary>
    public static readonly TimeSpan AfterUse = TimeSpan.FromSeconds(6);
    /// <summary>The same for a shelf the person opened.</summary>
    public static readonly TimeSpan AskedFor = TimeSpan.FromSeconds(300);
    /// <summary>How long a shelf that opened by itself stays while nothing on it gets used.</summary>
    public static TimeSpan Unused => TimeSpan.FromSeconds(Setting.Get<int?>(Setting.ShelfDelay) is int s and > 0 ? s : 30);

    public void HideAfter(TimeSpan wait) { }
    public void Restart() { }
    /// <summary>Keeps the shelf up until the next HideAfter, as while its menu is open.</summary>
    public void Hold() { }
    internal ShelfPanel Panel => panel;
    internal Core.ShelfStore Store => store;
}
