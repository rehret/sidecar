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

    [Fact]
    public void Nothing_newer_is_null() => Assert.Null(ChromeStore.ReadAnswer(Current, Id));

    [Fact]
    public void An_extension_the_store_doesnt_know_is_said() =>
        Assert.Contains("error-unknownApplication", Assert.Throws<InvalidDataException>(() => ChromeStore.ReadAnswer(Unknown, Id)).Message);
}
