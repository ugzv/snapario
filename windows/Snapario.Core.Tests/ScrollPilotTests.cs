namespace Snapario.Core.Tests;

public class ScrollPilotTests
{
    /// <summary>A page that does what it is told a moment later, as an app does.</summary>
    sealed class Page
    {
        public int Length = 4000;
        public int Delay = 3;
        /// <summary>It grows by so much each time its end has been in sight for half a second.</summary>
        public int Grows, Times;
        public int? LosesAt;
        /// <summary>Points one turn of the wheel moves it. None where it is pushed by points.</summary>
        public int? PerNotch;
        public int Place { get; private set; }
        public int Fastest { get; private set; }
        readonly Queue<int> queue = new();
        int atEnd, lost;

        void Move(int push)
        {
            queue.Enqueue(push);
            if (queue.Count <= Delay) return;
            var next = Math.Clamp(Place + queue.Dequeue(), 0, Length);
            Fastest = Math.Max(Fastest, Math.Abs(next - Place));
            Place = next;
            atEnd = Place == Length ? atEnd + 1 : 0;
            if (atEnd > 30 && Times > 0) (Length, Times, atEnd) = (Length + Grows, Times - 1, 0);
            if (LosesAt is int at && Place > at) (LosesAt, lost) = (null, Place);
            if (lost > 0 && Place < lost - 60) lost = 0;
        }

        bool IsLost => lost > 0;

        /// <summary>Runs it to its end. Returns how it ended and after how many seconds.</summary>
        public (ScrollPilot.Step.Kinds, double) Run(double height = 800)
        {
            var pilot = new ScrollPilot(height);
            var pacer = new WheelPacer(height);
            var known = 0;
            for (var tick = 0; tick < 60 * 120; tick++)
            {
                var time = tick / 60.0;
                if (!IsLost) known = Place;
                var step = pilot.Next(time, known, IsLost);
                switch (step.Kind)
                {
                    case ScrollPilot.Step.Kinds.Push:
                        if (PerNotch is int notch)
                            Move(pacer.Turn(step.Points, known) * notch / WheelPacer.Notch);
                        else Move(step.Points);
                        break;
                    case ScrollPilot.Step.Kinds.Wait: Move(0); break;
                    default: return (step.Kind, time);
                }
            }
            return (ScrollPilot.Step.Kinds.Wait, 120);
        }
    }

    [Fact]
    public void GoesToTheEndAndStops()
    {
        var page = new Page();
        var (end, seconds) = page.Run();
        Assert.Equal((ScrollPilot.Step.Kinds.Ended, 4000), (end, page.Place));
        Assert.True(seconds < 8 && page.Fastest < 60, $"{seconds}s, {page.Fastest}");
    }

    // Prevents: a feed cut off at the first stretch that had not loaded yet.
    [Fact]
    public void WaitsForWhatLoadsLate()
    {
        var page = new Page { Grows = 1500, Times = 3 };
        Assert.Equal(ScrollPilot.Step.Kinds.Ended, page.Run().Item1);
        Assert.Equal(8500, page.Place);
    }

    // Prevents: going up the page for ever where a mouse tool turns scrolling round.
    [Fact]
    public void TurnsRoundWhereScrollingIsReversed()
    {
        var pilot = new ScrollPilot(800);
        int place = 1000, down = 0;
        for (var tick = 0; tick < 120; tick++)
        {
            var step = pilot.Next(tick / 60.0, place, false);
            if (step.Kind != ScrollPilot.Step.Kinds.Push) continue;
            place -= step.Points;
            down = -step.Points;
        }
        Assert.True(place > 1500 && down > 0, $"{place}, {down}");
    }

    [Fact]
    public void GivesUpWhereNothingMoves()
    {
        var page = new Page { Length = 0 };
        var (end, seconds) = page.Run();
        Assert.True(end == ScrollPilot.Step.Kinds.Stuck && seconds < 5, $"{end}, {seconds}s");
    }

    // Prevents: a page left half done after one jump, or pushed on while its place is not known.
    [Fact]
    public void GoesBackForItsPlace()
    {
        var page = new Page { LosesAt = 1500 };
        Assert.Equal(ScrollPilot.Step.Kinds.Ended, page.Run().Item1);
        Assert.Equal(4000, page.Place);
    }

    // Prevents: a slow app being sent so far ahead that it jumps past a whole screen.
    [Fact]
    public void WaitsForASlowApp()
    {
        var page = new Page { Delay = 25 };
        Assert.Equal(ScrollPilot.Step.Kinds.Ended, page.Run().Item1);
        Assert.Equal(4000, page.Place);
    }

    // Prevents: an app that goes further for a turn of the wheel being raced past what it shows,
    // and one that goes less far crawling.
    [Theory]
    [InlineData(40)]
    [InlineData(100)]
    [InlineData(300)]
    public void TurnsTheWheelAtAnyAppsPace(int perNotch)
    {
        var page = new Page { Length = 12_000, PerNotch = perNotch };
        var (end, seconds) = page.Run();
        Assert.Equal((ScrollPilot.Step.Kinds.Ended, 12_000), (end, page.Place));
        // At 920 points a second it is about 13 seconds of scrolling. A turn that goes a long way
        // gets there somewhat sooner.
        Assert.InRange(seconds, 8, 19);
    }
}
