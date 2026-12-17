using Sidecar.Core.Config;

namespace Sidecar.Core.Tests.Config;

public class SlugTests
{
    [Theory]
    [InlineData("Elden Ring", "elden-ring")]
    [InlineData("  Elden Ring: Nightreign!  ", "elden-ring-nightreign")]
    [InlineData("Pokémon Légendes", "pokemon-legendes")]
    [InlineData("???", "game")]
    [InlineData("Half-Life 2", "half-life-2")]
    public void FromName(string name, string expected) => Assert.Equal(expected, Slug.FromName(name));

    [Fact]
    public void Unique_appends_a_number_when_taken()
    {
        var taken = new HashSet<string> { "elden-ring", "elden-ring-2" };
        Assert.Equal("elden-ring-3", Slug.Unique("Elden Ring", taken.Contains));
    }

    [Fact]
    public void Unique_allows_the_game_being_renamed_to_keep_its_own_folder()
    {
        var taken = new HashSet<string> { "elden-ring" };
        Assert.Equal("elden-ring", Slug.Unique("Elden Ring", taken.Contains, ignore: "elden-ring"));
    }
}
