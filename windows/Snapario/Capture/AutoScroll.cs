using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Snapario.Core;
using Snapario.Platform;
using static Snapario.Platform.Native;

namespace Snapario.Capture;

/// <summary>
/// Turns the wheel for the person, for as long as the pointer is on the page. Windows gives a
/// turn to what is under the pointer and leaves the pointer where it is, so moving off the page,
/// to press Done for one, holds it. Each turn is marked, to tell it from the person's own.
/// </summary>
sealed class AutoScroll : IDisposable
{
    public enum End { PageEnd, Stuck }

    /// <summary>The pointer is somewhere else, so the page stands still.</summary>
    public bool IsHeld { get; private set; }

    readonly ScrollPilot pilot;
    readonly WheelPacer pacer;
    readonly Func<(int Place, bool IsLost)> whereabouts;
    readonly Func<bool> isOnPage;
    readonly Action onHold;
    readonly Action<End> onEnd;
    readonly DispatcherQueueTimer timer;
    /// <summary>Time spent held does not count.</summary>
    double clock;
    double? last;
    /// <summary>Windows still has the last turn.</summary>
    volatile bool turning;

    /// <summary><paramref name="whereabouts"/> says how far down the page is known to be, in points, and whether that was lost.</summary>
    public AutoScroll(double height, IntPtr window, Func<(int Place, bool IsLost)> whereabouts, Func<bool> isOnPage, Action onHold, Action<End> onEnd)
    {
        (pilot, pacer) = (new ScrollPilot(height), new WheelPacer(height));
        (this.whereabouts, this.isOnPage, this.onHold, this.onEnd) = (whereabouts, isOnPage, onHold, onEnd);
        // With "scroll inactive windows" off, the wheel goes to the window that has the keyboard.
        var routing = 0u;
        if (window != IntPtr.Zero && SystemParametersInfo(GetWheelRouting, 0, ref routing, 0) && routing == 0) SetForegroundWindow(window);
        timer = App.Current!.Queue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) => Tick();
        timer.Start();
    }

    void Tick()
    {
        var now = Clock.Now;
        var passed = Math.Min(now - (last ?? now), 0.05);
        last = now;
        var held = !isOnPage();
        if (held != IsHeld)
        {
            IsHeld = held;
            onHold();
        }
        if (held || turning) return;
        clock += passed;
        var (place, lost) = whereabouts();
        var step = pilot.Next(clock, place, lost);
        switch (step.Kind)
        {
            case ScrollPilot.Step.Kinds.Push:
                var turn = pacer.Turn(step.Points, place);
                // Down the page is the wheel turned toward the hand, which Windows counts below zero.
                if (turn != 0) Wheel(-turn);
                break;
            case ScrollPilot.Step.Kinds.Ended:
            case ScrollPilot.Step.Kinds.Stuck:
                timer.Stop();
                onEnd(step.Kind == ScrollPilot.Step.Kinds.Ended ? End.PageEnd : End.Stuck);
                break;
        }
    }

    /// <summary>
    /// Not on the UI thread. Windows may hold a turn back, and lets the timer in meanwhile: the turn
    /// inside the turn then never came back, and Snapario stopped answering.
    /// </summary>
    void Wheel(int delta)
    {
        turning = true;
        _ = Task.Run(() =>
        {
            var input = new Input { Type = 0 /* mouse */, Mouse = new() { Data = delta, Flags = 0x800 /* MOUSEEVENTF_WHEEL */, Extra = RawInput.Own } };
            if (SendInput(1, ref input, Marshal.SizeOf<Input>()) == 0) Trail.Note("[scroll] The wheel could not be turned.");
            turning = false;
        });
    }

    public void Dispose() => timer.Stop();

    const uint GetWheelRouting = 0x201C;

    [StructLayout(LayoutKind.Sequential)]
    struct MouseInput
    {
        public int X, Y, Data;
        public uint Flags, Time;
        public nuint Extra;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Input
    {
        public uint Type;
        public MouseInput Mouse;
    }

    [DllImport("user32.dll")] static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, ref uint value, uint change);
}
