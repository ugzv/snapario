namespace Snapario.Core.Tests;

public class RecordingSizeTests
{
    /// Points recorded, pixels to a point, and the pixels expected.
    [Theory]
    // Prevents: shrinking by an odd share, which blurred text and doubled the file.
    [InlineData(1280, 800, 2.0, 2560, 1600)]
    [InlineData(800, 1400, 2.0, 1600, 2800)]
    // Prevents: a size the encoder refuses, so nothing is recorded.
    [InlineData(3200, 1350, 2.0, 3200, 1350)]
    [InlineData(5120, 2880, 2.0, 4096, 2304)]
    // Prevents: an odd number of pixels, which the video format cannot hold.
    [InlineData(333, 211, 1.0, 332, 210)]
    public void RecordingPixels(double width, double height, double scale, double expectedWidth, double expectedHeight)
    {
        Assert.Equal(new Size(expectedWidth, expectedHeight), RecordingSize.Pixels(new Size(width, height), scale));
    }
}
