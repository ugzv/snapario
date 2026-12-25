using Calm = Snapario.Core.Flight.Calm;
using Weight = Snapario.Core.Flight.Weight;

namespace Snapario.Core.Tests;

public class FlightTests
{
    /// Two beats at once is what the flight must never do: private details always win, so the
    /// user sees them noticed, then text.
    [Fact]
    public void OneBeatInOrderOfWhatMattersMost()
    {
        Assert.Equal(Flight.Beat.PrivateDetails, Flight.BeatFor(privateDetails: 1, lines: 9));
        Assert.Equal(Flight.Beat.Reading, Flight.BeatFor(privateDetails: 0, lines: 2));
        // A button's label is one line: that is no reading.
        Assert.Equal(Flight.Beat.Ring, Flight.BeatFor(privateDetails: 0, lines: 1));
    }

    [Fact]
    public void WeightFollowsSize()
    {
        var screen = new Size(1512, 982);
        Assert.Equal(Weight.Light, Flight.WeightOf(new Size(140, 40), screen));
        Assert.Equal(Weight.Normal, Flight.WeightOf(new Size(300, 200), screen));
        Assert.Equal(Weight.Heavy, Flight.WeightOf(new Size(1200, 800), screen));
    }

    /// A flight that grows slower than the shelf takes to come up makes every capture wait.
    [Fact]
    public void NoFlightOutlastsTheLongestGlide()
    {
        for (var distance = 0.0; distance <= 6000; distance += 250)
        {
            foreach (var weight in Enum.GetValues<Weight>())
            {
                var full = Flight.Glide(distance, weight, Calm.Full);
                var brief = Flight.Glide(distance, weight, Calm.Short);
                Assert.True(full <= Flight.LongestGlide);
                Assert.True(Flight.Glide(distance, weight, Calm.Slide) <= brief && brief <= Math.Max(full, 0.45));
                Assert.Equal(0, Flight.Rise(distance, weight, Calm.Slide));
            }
            double Of(Weight weight) => Flight.Glide(distance, weight, Calm.Full);
            Assert.True(Of(Weight.Light) <= Of(Weight.Normal) && Of(Weight.Normal) <= Of(Weight.Heavy));
        }
    }

    [Fact]
    public void TheShowCalmsDuringARunAndComesBackAfterAPause()
    {
        var pace = new FlightPace();
        var start = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(Calm.Full, pace.Next(start));
        Assert.Equal(Calm.Short, pace.Next(start.AddSeconds(3)));
        Assert.Equal(Calm.Slide, pace.Next(start.AddSeconds(5)));
        Assert.Equal(Calm.Slide, pace.Next(start.AddSeconds(9)));
        Assert.Equal(Calm.Full, pace.Next(start.AddSeconds(9) + FlightPace.RunGap));
        // A clock set back does not make a run.
        Assert.Equal(Calm.Full, pace.Next(start));
    }

    [Fact]
    public void LinesComeOnceEachInReadingOrder()
    {
        static ScreenBox Written(double x, double y, double width, double height) =>
            new(new Rect(x, y, width, height), ScreenBox.Kinds.Content) { IsWriting = true };
        ScreenBox[] boxes =
        [
            // A paragraph, its lines, and the words of each line.
            Written(120, 120, 300, 60),
            Written(120, 160, 280, 18), Written(120, 160, 60, 18), Written(200, 160, 80, 18),
            Written(120, 120, 300, 18), Written(120, 120, 70, 18),
            Written(120, 140, 250, 18),
            // A label on the same row as the first line, to its right.
            Written(500, 121, 90, 16),
            // Not writing, and writing outside the area.
            new(new Rect(120, 250, 200, 18), ScreenBox.Kinds.Content),
            Written(800, 120, 90, 16),
        ];
        Assert.Equal(
            [new Rect(20, 20, 300, 18), new Rect(400, 21, 90, 16), new Rect(20, 40, 250, 18), new Rect(20, 60, 280, 18)],
            SmartSelect.Lines(new Rect(100, 100, 600, 300), boxes));
    }
}
