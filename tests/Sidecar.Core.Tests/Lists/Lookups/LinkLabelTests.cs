using Sidecar.Core.Lists.Lookups;

namespace Sidecar.Core.Tests.Lists.Lookups;

public sealed class LinkLabelTests
{
    [Theory]
    [InlineData("Marathon Perimeter Map (POIs, Loot, Collectibles)", "Perimeter Map")]
    [InlineData("Marathon: Keys | TauCeti", "Keys")]
    [InlineData("Marathoners guide", "Marathoners guide")]
    [InlineData("Marathon", "Marathon")]
    [InlineData("Guide", "Guide")]
    [InlineData("Marathon's best weapons", "Marathon's best weapons")]
    [InlineData("Marathon’s best weapons", "Marathon’s best weapons")]
    [InlineData("Marathon | Keys", "Keys")]
    [InlineData("(old)", "(old)")]
    [InlineData("https://www.w.example/a/b", "w.example")]
    public void Keeps_the_part_that_tells_links_apart(string label, string shown) => Assert.Equal(shown, LinkLabel.Short(label, "Marathon"));
}
