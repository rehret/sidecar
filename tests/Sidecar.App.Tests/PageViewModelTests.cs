using Sidecar.App.ViewModels;

namespace Sidecar.App.Tests;

public class PageViewModelTests
{
    [Theory]
    [InlineData("https://www.example.com/", "example.com")]
    [InlineData("https://eldenring.wiki.fextralife.com/Margit?x=1#top", "eldenring.wiki.fextralife.com/Margit?x=1#top")]
    [InlineData("http://localhost:8080/a%20b", "localhost:8080/a b")]
    public void Shows_the_address_without_the_parts_nobody_reads(string url, string shown)
    {
        var page = new PageViewModel("T", new Uri("https://start.example")) { Current = new Uri(url) };
        Assert.Equal(shown, page.Address);
    }

    [Fact]
    public void Starts_at_its_own_address() => Assert.Equal("x.example/y", new PageViewModel("T", new Uri("https://x.example/y")).Address);
}
