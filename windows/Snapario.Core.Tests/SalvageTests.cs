namespace Snapario.Core.Tests;

public class SalvageTests
{
    /// Prevents one unreadable entry emptying the whole shelf, or a partly read list being taken
    /// for a whole one and written over.
    [Theory(DisplayName = "A saved list keeps what can be read and says when something could not")]
    [InlineData("""[{"x":0,"y":0,"note":"a","id":"6F1B1C1E-0000-0000-0000-000000000001"}]""", 1, true)]
    [InlineData("""[{"x":0,"y":0,"note":"a","id":"6F1B1C1E-0000-0000-0000-000000000001"},{"kind":"from a later version"}]""", 1, false)]
    [InlineData("[]", 0, true)]
    [InlineData("""[{"x":0,"y":0,"y""", 0, false)]
    public void Salvage(string json, int kept, bool complete)
    {
        var read = Core.Salvage.Salvaged<Marker>(System.Text.Encoding.UTF8.GetBytes(json));
        Assert.Equal(kept, read.Kept.Count);
        Assert.Equal(complete, read.Complete);
    }
}
