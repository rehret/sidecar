using Sidecar.Core.Reference;

namespace Sidecar.Core.Tests.Reference;

public sealed class TextFragmentTests
{
    [Theory]
    [InlineData("https://a.example/p", "two words", "https://a.example/p#:~:text=two%20words")]
    [InlineData("https://a.example/p#part", "a-b, c", "https://a.example/p#part:~:text=a-b%2C%20c")]
    [InlineData("https://a.example/p", "- one -", "https://a.example/p#:~:text=one")]
    [InlineData("https://a.example/p#:~:text=old", "new", "https://a.example/p#:~:text=new")]
    [InlineData("https://a.example/p", "  \n ", "https://a.example/p")]
    public void A_text_becomes_part_of_the_address(string url, string text, string expected) => Assert.Equal(expected, TextFragment.For(url, text));

    [Fact]
    public void A_long_text_is_named_by_its_ends() =>
        Assert.Equal("https://a.example/#:~:text=a%20b%20c%20d%20e,g%20h%20i%20j%20k", TextFragment.For("https://a.example/", "a b c d e\nf\ng h i j k"));
}
