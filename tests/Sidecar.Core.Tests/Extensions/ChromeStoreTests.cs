using Sidecar.Core.Extensions;

namespace Sidecar.Core.Tests.Extensions;

public sealed class ChromeStoreTests
{
    private const string Id = "ddkjiahejlhfcafbddmgiahcphecmpfh";

    // As the store answered on 2026-12-28, shortened.
    private const string Offered = """<?xml version="1.0" encoding="UTF-8"?><gupdate xmlns="http://www.google.com/update2/response" protocol="2.0" server="prod"><app appid="ddkjiahejlhfcafbddmgiahcphecmpfh" status="ok"><updatecheck codebase="https://clients2.googleusercontent.com/crx/blobs/x/U.crx" hash_sha256="f3f9e7" status="ok" version="2026.1223.54"/></app></gupdate>""";
    private const string Current = """<?xml version="1.0" encoding="UTF-8"?><gupdate xmlns="http://www.google.com/update2/response" protocol="2.0"><app appid="ddkjiahejlhfcafbddmgiahcphecmpfh" status="ok"><updatecheck status="noupdate"/></app></gupdate>""";
    private const string Unknown = """<?xml version="1.0" encoding="UTF-8"?><gupdate xmlns="http://www.google.com/update2/response" protocol="2.0"><app appid="ddkjiahejlhfcafbddmgiahcphecmpfh" status="error-unknownApplication"/></gupdate>""";

    [Fact]
    public void A_newer_version_comes_with_its_address_and_hash() =>
        Assert.Equal(new StoreRelease("2026.1223.54", "https://clients2.googleusercontent.com/crx/blobs/x/U.crx", "f3f9e7"), ChromeStore.ReadAnswer(Offered, Id));

    private sealed class Answering(string answer) : HttpMessageHandler
    {
        public List<Uri> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(answer) });
        }
    }

    [Fact]
    public async Task The_store_is_told_the_browsers_version_and_the_one_there_is()
    {
        // The store offers nothing to a browser older than an extension's minimum, as Bitwarden's was for 130.0.
        var handler = new Answering(Offered);

        var release = await new ChromeStore(new HttpClient(handler), "159.0.4402.78").FindNewerAsync(Id, "2026.1.1");

        Assert.Equal("2026.1223.54", release?.Version);
        var asked = Uri.UnescapeDataString(Assert.Single(handler.Asked).Query);
        Assert.Contains("prodversion=159.0.4402.78", asked);
        Assert.Contains($"x=id={Id}&v=2026.1.1&uc", asked);
    }

    [Fact]
    public void Nothing_newer_is_null() => Assert.Null(ChromeStore.ReadAnswer(Current, Id));

    [Fact]
    public void An_extension_the_store_doesnt_know_is_said() =>
        Assert.Contains("error-unknownApplication", Assert.Throws<InvalidDataException>(() => ChromeStore.ReadAnswer(Unknown, Id)).Message);
}
