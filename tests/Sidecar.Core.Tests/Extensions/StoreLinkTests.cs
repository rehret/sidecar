using Sidecar.Core.Extensions;

namespace Sidecar.Core.Tests.Extensions;

public sealed class StoreLinkTests
{
    [Theory]
    [InlineData("https://chromewebstore.google.com/detail/ublock-origin-lite/ddkjiahejlhfcafbddmgiahcphecmpfh", "ddkjiahejlhfcafbddmgiahcphecmpfh")]
    [InlineData("https://chromewebstore.google.com/detail/ddkjiahejlhfcafbddmgiahcphecmpfh?hl=en", "ddkjiahejlhfcafbddmgiahcphecmpfh")]
    [InlineData("https://chrome.google.com/webstore/detail/dark-reader/eimadpbcbfnmbkopoojfekhnkhdbieeh", "eimadpbcbfnmbkopoojfekhnkhdbieeh")]
    [InlineData("  eimadpbcbfnmbkopoojfekhnkhdbieeh ", "eimadpbcbfnmbkopoojfekhnkhdbieeh")]
    [InlineData("https://example.com/detail/x/eimadpbcbfnmbkopoojfekhnkhdbieeh", null)]
    [InlineData("https://chromewebstore.google.com/category/extensions", null)]
    [InlineData("not a link", null)]
    public void The_id_is_read_from_a_store_page(string text, string? id) => Assert.Equal(id, StoreLink.ReadId(text));
}
