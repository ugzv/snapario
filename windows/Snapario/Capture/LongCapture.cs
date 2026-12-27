using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Platform;
using Snapario.Record;
using static Snapario.Capture.CaptureNative;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// Makes a screenshot longer while the page under it is scrolled. It starts in one of two ways:
/// <list type="bullet">
/// <item>Scrolling on right after a screenshot. That one is on the shelf as always, and nothing
/// shows until the page has really moved.</item>
/// <item>Asked for, with the Scroll button or its shortcut. Then it says at once what to do, and
/// the screenshot is kept back until it ends.</item>
/// </list>
/// It lives on the UI thread. <see cref="ScrollReader"/> follows the page on threads of its own.
/// </summary>
sealed class LongCapture
{
    /// <summary>Waiting is for the page to move for the first time.</summary>
    public enum Phase { Waiting, Growing, Lost, Full, Saving }

    /// <summary>The finished picture, and the small one as it was last shown, with where.</summary>
    public sealed record Result(PixelImage Image, byte[] Png, PixelImage? Small, Rect Place);

    /// <summary>How long after a screenshot scrolling still belongs to it, in seconds.</summary>
    const double Grace = 2.5;
    /// <summary>Without a scroll for this long, the page is being read, not captured.</summary>
    const double Idle = 20;
    /// <summary>The same where it was asked for. Then what there is gets kept.</summary>
    const double AskedIdle = 90;
    /// <summary>The page has to move this many points before anything shows.</summary>
    const double Least = 40;
    /// <summary>The first few screenshots say that it can be done.</summary>
    const int Hints = 5;
    /// <summary>Scrolling by itself is offered this many times in all.</summary>
    const int Offers = 3;
    const int ReturnKey = 0x100, EscapeKey = 0x101;

    /// <summary>In desktop pixels.</summary>
    readonly Rect area;
    readonly double scale;
    /// <summary>The window the page is in, and the one captured by itself, if one was picked.</summary>
    readonly IntPtr window;
    readonly IntPtr? alone;
    readonly uint process;
    readonly Rect bounds;
    readonly Action<Result> onDone;
    /// <summary>Keeps the screenshot as it was, where it was held back.</summary>
    readonly Action onShort;
    readonly ScrollReader reader;
    readonly DispatcherQueueTimer watch;
    RawInput? input;
    AutoScroll? auto;
    /// <summary>True when the screenshot it grows from was not put on the shelf.</summary>
    readonly bool heldBack;
    bool follows, growsUp;
    LongCaptureStrip? strip;
    RecordingOutline? outline;
    LongCaptureHint? hint;
    string? hintText;

    double began = Clock.Now;
    double? scrolledAt, lostAt;
    int grown, place;
    bool started, looked, over;
    /// <summary>The window in front when it was last looked at.</summary>
    IntPtr? front;

    public Phase State { get; private set; } = Phase.Waiting;
    public PixelImage? Preview { get; private set; }
    /// <summary>The person asked for it, with the Scroll button or its shortcut, so only they end it.</summary>
    public bool WasAsked { get; private set; }
    /// <summary>Enter and Escape belong to it, until something else is typed.</summary>
    public bool TakesKeys { get; private set; }
    /// <summary>Snapario is turning the wheel.</summary>
    public bool ScrollsItself => auto is not null;
    /// <summary>It tried, and the page would not move for it.</summary>
    public bool CannotScroll { get; private set; }
    /// <summary>The strip offers to scroll, to someone who has come a long way by hand.</summary>
    public bool OffersItself { get; private set; }

    /// <summary>Whether Snapario scrolls a page asked for by itself.</summary>
    public static bool StartsItself => Setting.Get<bool>(Setting.AutoScroll);

    /// <summary>Never to one who has answered already, by switching it on or off.</summary>
    static bool MayOffer => !Setting.Has(Setting.AutoScroll) && Setting.Get<int>(Setting.AutoScrollOffers) < Offers;

    /// <summary>True while it shows, or puts the picture together.</summary>
    public bool IsBusy => !over && (WasAsked || State != Phase.Waiting);

    /// <summary>Whether a screenshot of this place could go on. One of a whole screen has no page to follow.</summary>
    public static bool Fits(Taken taken, bool asked)
    {
        var area = taken.Area;
        return (asked || Setting.On(Setting.KeepScrolling)) && taken.Batch is null && taken.Marks.Length == 0 && taken.Hidden.Length == 0
            && Math.Min(area.Width, area.Height) >= SmartSelect.LeastFollowed * taken.Scale
            && !Screen.All().Any(s => s.Bounds.Width == area.Width && s.Bounds.Height == area.Height)
            // A menu or a floating panel goes away once the page is touched.
            && (taken.Source is null || taken.Source.IsOrdinary && WindowProbe.AppWindows().Any(w => w.Handle == taken.Source.Handle));
    }

    /// <summary>
    /// Watches a screenshot just taken. <paramref name="first"/> is the picture of the place as it
    /// was, square corners and all. Null when it cannot be followed.
    /// </summary>
    public static LongCapture? After(Taken taken, PixelImage first, bool asked, Action<Result> onDone, Action onShort)
    {
        if (!LongPicture.Fits(first.Width, first.Height)) return null;
        try { return new LongCapture(taken, first, asked, onDone, onShort); }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException or InvalidOperationException)
        {
            Trail.Note($"[scroll] Not following: {e.Message}");
            return null;
        }
    }

    LongCapture(Taken taken, PixelImage first, bool asked, Action<Result> onDone, Action onShort)
    {
        (area, scale) = (new Rect(taken.Area.X, taken.Area.Y, first.Width, first.Height), taken.Scale);
        alone = taken.WindowId is uint id ? Hwnd.Of(id) : null;
        window = alone ?? taken.Source?.Handle ?? IntPtr.Zero;
        GetWindowThreadProcessId(window, out process);
        bounds = window == IntPtr.Zero ? Rect.Null : WindowProbe.Frame(window);
        (WasAsked, heldBack, this.onDone, this.onShort) = (asked, asked, onDone, onShort);
        reader = new ScrollReader(first, scale, area, LongCaptureStrip.Room(area));
        reader.Updated += update => App.Current!.Queue.TryEnqueue(() => Take(update));
        reader.Stopped += () => App.Current!.Queue.TryEnqueue(() => LeaveOff());
        reader.Prepare(alone);

        input = new RawInput();
        input.Wheel += own => { if (!own) Scrolled(); };
        input.Touch += Scrolled;
        input.Button += Clicked;
        input.Key += Typed;
        MessageWindow.Shared.HotKey += Pressed;

        watch = App.Current!.Queue.CreateTimer();
        watch.Interval = TimeSpan.FromMilliseconds(150);
        watch.Tick += (_, _) => Look();
        watch.Start();
        Trail.Note("[scroll] Watching");
        if (asked)
        {
            Show();
            Start();
        }
    }

    // Watching

    bool PointerOnPage
    {
        get
        {
            GetCursorPos(out var at);
            return area.Contains(new Point(at.X, at.Y));
        }
    }

    void Scrolled()
    {
        if (over || State == Phase.Saving || !PointerOnPage) return;
        // The hand takes over.
        if (auto is not null)
        {
            StopScrolling();
            SetHint(null);
            strip?.Update();
        }
        if (scrolledAt is null && !WasAsked)
        {
            if (Clock.Now - began > Grace) return;
            Trail.Note("[scroll] The wheel turned");
            Start();
        }
        scrolledAt = Clock.Now;
    }

    /// <summary>The page is being scrolled, or is about to be.</summary>
    void Start()
    {
        if (started) return;
        started = true;
        SetHint(null);
        _ = Follow();

        async Task Follow()
        {
            try { await reader.Start(); }
            catch (Exception e)
            {
                Trail.Note($"[scroll] Could not follow the page: {e.Message}");
                LeaveOff();
                return;
            }
            follows = true;
            if (over || !WasAsked) return;
            SetHint(StartsItself ? "Scrolling for you. Press Enter to stop." : "Now scroll down the page");
            if (StartsItself) ScrollItself();
        }
    }

    /// <summary>A click in the same window may open a thread or press “Show more”. Anywhere else it is over.</summary>
    void Clicked()
    {
        if (over || WasAsked) return;
        GetCursorPos(out var at);
        GetWindowThreadProcessId(GetAncestor(WindowFromPoint(at), 2 /* GA_ROOT */), out var owner);
        if (owner == Environment.ProcessId) return;
        if (bounds.IsNull || !bounds.Contains(new Point(at.X, at.Y)) || State == Phase.Waiting) Cancel();
    }

    /// <summary>
    /// Typing before the page has moved means something else is being done. Later it means Enter is
    /// wanted elsewhere: in a chat it sends the message. Where it was asked for, keys scroll the page.
    /// </summary>
    void Typed(int key)
    {
        if (over || WasAsked) return;
        if (key is VK_SHIFT or VK_CONTROL or VK_MENU or VK_LWIN or VK_RWIN or (>= VK_LSHIFT and <= VK_RMENU)) return;
        if (State == Phase.Waiting) Cancel();
        else if (TakesKeys && key is not (VK_RETURN or VK_ESCAPE))
        {
            ReleaseKeys();
            strip?.Update();
        }
    }

    void Look()
    {
        if (over || State == Phase.Saving) return;
        // While the picture was being lifted the app may not have heard the wheel, so the wait begins here.
        if (!looked) (looked, began) = (true, Clock.Now);
        // Another app came to the front: what was asked for is kept as far as it got.
        var now = GetForegroundWindow();
        if (now != IntPtr.Zero && now != front)
        {
            var first = front is null;
            front = now;
            GetWindowThreadProcessId(now, out var owner);
            if (!first && owner != process && owner != Environment.ProcessId)
            {
                LeaveOff();
                return;
            }
        }
        var time = Clock.Now;
        if (auto is { IsHeld: false }) scrolledAt = time;
        // One frame that is not followed is often made good by the next.
        if (strip is not null && auto is null && lostAt is double since && time - since > 0.3) SetHint(TooFast);
        if (strip is not null && State == Phase.Growing && !OffersItself && auto is null && grown > area.Height * 3 && MayOffer)
        {
            OffersItself = true;
            Setting.Set(Setting.AutoScrollOffers, Setting.Get<int>(Setting.AutoScrollOffers) + 1);
            strip.Update();
        }
        if ((scrolledAt ?? (WasAsked ? began : null)) is not double at)
        {
            if (time - began > Grace) Cancel();
            else if (hint is null && time - began > 0.4 && HintsLeft > 0)
            {
                HintsLeft--;
                SetHint("Scroll on for a longer picture");
            }
            return;
        }
        // A page that never moved has nothing to add.
        if (time - at > (WasAsked ? AskedIdle : State == Phase.Waiting ? 2 : Idle)) LeaveOff();
        else if (!WasAsked && auto is null && lostAt is double lost && time - lost > 8) Cancel();
        else if (window != IntPtr.Zero && WindowProbe.Bounds(window) != bounds) LeaveOff();
    }

    static int HintsLeft
    {
        get => Hints - Setting.Get<int>(Setting.ScrollHints);
        set => Setting.Set(Setting.ScrollHints, Hints - value);
    }

    void Take(ScrollReader.Update update)
    {
        if (over || State == Phase.Saving) return;
        if (State == Phase.Waiting && !WasAsked)
        {
            if (scrolledAt is null || update.Grown < Least * scale) return;
            Show();
        }
        Preview = update.Preview;
        (grown, place, growsUp) = (update.Grown, update.Place, update.GrowsUp);
        // Still where it began. A page already lost from sight is told of below.
        if (grown == 0 && update.Progress != LongPicture.Progress.Lost)
        {
            if (State == Phase.Lost) SetHint(null);
            (State, lostAt) = (Phase.Waiting, null);
            strip?.Update();
            return;
        }
        switch (update.Progress)
        {
            case LongPicture.Progress.Lost:
                State = Phase.Lost;
                lostAt ??= Clock.Now;
                break;
            case LongPicture.Progress.Full:
                (State, lostAt) = (Phase.Full, null);
                // The page goes on, so the person gets to see that this is where it was cut.
                StopScrolling();
                break;
            default:
                (State, lostAt) = (Phase.Growing, null);
                break;
        }
        // Scrolling by itself starts before there was time to read what it says. A page lost
        // is told of a moment later, by the watch.
        if (State != Phase.Lost && (auto is null || Clock.Now - began > 3.5))
            SetHint(State == Phase.Full
                ? TakesKeys ? "That’s as long as it gets. Press Enter to save it." : "That’s as long as it gets. Click Done to save it."
                : null);
        strip?.Update();
    }

    /// <summary>The way back to what was last seen.</summary>
    string Back => growsUp ? "down" : "up";
    string TooFast => $"Too fast. Scroll back {Back} a little.";

    /// <summary>One line on what to do next.</summary>
    public string Message => State switch
    {
        Phase.Saving => "Putting it together…",
        _ when auto is { IsHeld: true } => "Point at the page to go on.",
        Phase.Full => "One picture can’t get longer. " + (TakesKeys ? "Press Enter to save it." : "Click Done to save it."),
        _ when auto is not null => TakesKeys ? "Scrolling to the end. Enter stops here." : "Scrolling to the end.",
        Phase.Lost => $"Too fast to follow. Scroll back {Back} a little.",
        _ when CannotScroll => "This page has to be scrolled by hand.",
        Phase.Waiting => "Scroll down the page.",
        _ => TakesKeys ? "Keep scrolling, then press Enter." : "Keep scrolling, then click Done.",
    };

    void Show()
    {
        if (!WasAsked) State = Phase.Growing;
        outline = new RecordingOutline(area, Drawing.Orange);
        outline.Draw(dashed: false);
        TakeKeys();
        strip = LongCaptureStrip.Show(area, this);
    }

    // Scrolling by itself

    /// <summary>The button in the strip.</summary>
    public void ToggleScrolling()
    {
        // From here on it is theirs to end.
        WasAsked = true;
        // Taking up the offer switches it on for good.
        if (OffersItself)
        {
            OffersItself = false;
            Setting.Set(Setting.AutoScroll, true);
        }
        scrolledAt = Clock.Now;
        if (auto is not null) StopScrolling();
        else
        {
            // Enter and Escape are wanted again, if something had been typed.
            if (!TakesKeys) TakeKeys();
            PointAtPage();
            ScrollItself();
        }
        strip?.Update();
    }

    void ScrollItself()
    {
        if (over || !follows || auto is not null || State is Phase.Saving or Phase.Full) return;
        CannotScroll = false;
        auto = new AutoScroll(area.Height / scale, window,
            whereabouts: () => ((int)(place / scale), State == Phase.Lost),
            isOnPage: IsOnPage,
            onHold: () => strip?.Update(),
            onEnd: end =>
            {
                if (end == AutoScroll.End.PageEnd)
                {
                    _ = Done();
                    return;
                }
                StopScrolling();
                CannotScroll = true;
                SetHint(null);
                strip?.Update();
            });
        strip?.Update();
    }

    void StopScrolling()
    {
        auto?.Dispose();
        auto = null;
    }

    /// <summary>The pointer is on the page itself, with nothing of Snapario's or of another app over it.</summary>
    /// <summary>Only what is under the pointer scrolls, and it was just on the strip's button.</summary>
    void PointAtPage()
    {
        if (IsOnPage()) return;
        SetCursorPos((int)area.MidX, (int)area.MidY);
        // The shelf may lie over the middle.
        if (!IsOnPage()) SetCursorPos((int)(area.MinX + area.Width / 4), (int)area.MidY);
    }

    bool IsOnPage()
    {
        GetCursorPos(out var at);
        // A drag ends on the very corner of its area.
        if (!area.Inset(-2, -2).Contains(new Point(at.X, at.Y))) return false;
        GetWindowThreadProcessId(GetAncestor(WindowFromPoint(at), 2 /* GA_ROOT */), out var owner);
        return owner != Environment.ProcessId && (window == IntPtr.Zero || owner == process);
    }

    void SetHint(string? text)
    {
        if (text == hintText && (hint is not null) == (text is not null)) return;
        hint?.Dispose();
        (hint, hintText) = (text is null ? null : new LongCaptureHint(area, text, text == TooFast && !growsUp), text);
    }

    // Keys

    void TakeKeys()
    {
        var target = MessageWindow.Shared.Handle;
        var enter = RegisterHotKey(target, ReturnKey, MOD_NOREPEAT, VK_RETURN);
        var escape = RegisterHotKey(target, EscapeKey, MOD_NOREPEAT, VK_ESCAPE);
        TakesKeys = enter && escape;
    }

    void ReleaseKeys()
    {
        UnregisterHotKey(MessageWindow.Shared.Handle, ReturnKey);
        UnregisterHotKey(MessageWindow.Shared.Handle, EscapeKey);
        TakesKeys = false;
    }

    void Pressed(int id)
    {
        if (id == ReturnKey) _ = Done();
        else if (id == EscapeKey) Cancel();
    }

    // Ending

    public async Task Done()
    {
        if (over || State == Phase.Saving) return;
        if (grown <= 0)
        {
            Close();
            if (heldBack) onShort();
            return;
        }
        State = Phase.Saving;
        StopScrolling();
        ReleaseKeys();
        SetHint(null);
        outline?.Dispose();
        outline = null;
        strip?.Update();
        // It has been found, so it need not be pointed out again.
        if (!WasAsked) HintsLeft = 0;
        ScrollReader.Finished? made = null;
        try { made = await reader.Finish(); }
        catch (Exception e) when (e is InvalidOperationException or OutOfMemoryException)
        {
            Trail.Note($"[scroll] The long picture could not be made: {e.Message}");
        }
        var from = strip?.PicturePlace ?? Rect.Null;
        Close();
        if (made is null)
        {
            App.Beep();
            if (heldBack) onShort();
            return;
        }
        onDone(new Result(made.Image, made.Png, from.IsNull ? null : Preview, from));
    }

    /// <summary>Something else is going on now. What was asked for is kept as far as it got.</summary>
    public void LeaveOff()
    {
        if (WasAsked) _ = Done();
        else Cancel();
    }

    /// <summary>Drops the long picture. A screenshot that is on the shelf stays there.</summary>
    public void Cancel()
    {
        if (over || State == Phase.Saving) return;
        Close();
    }

    void Close()
    {
        over = true;
        watch.Stop();
        StopScrolling();
        input?.Dispose();
        input = null;
        MessageWindow.Shared.HotKey -= Pressed;
        ReleaseKeys();
        SetHint(null);
        outline?.Dispose();
        strip?.Leave(this);
        (outline, strip) = (null, null);
        reader.Dispose();
    }
}
