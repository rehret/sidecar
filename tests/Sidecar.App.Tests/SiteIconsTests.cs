using System.Net;
using System.Text.Json;
using Sidecar.App.Services.Pictures;

namespace Sidecar.App.Tests;

public sealed class SiteIconsTests : IDisposable
{
    private sealed class Web(Func<Uri, byte[]?> answer) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(answer(request.RequestUri) is { } data ? new HttpResponseMessage { Content = new ByteArrayContent(data) } : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1];
    private static readonly Uri Page = new("https://www.w.example/wiki/start");
    private readonly string folder = Directory.CreateTempSubdirectory("sidecar-icons").FullName;
    public void Dispose() => Directory.Delete(folder, true);

    private static string Named(params string[][] icons) => JsonSerializer.Serialize(JsonSerializer.Serialize(icons));   // as a page's script answers

    [Fact]
    public void Prefers_the_smallest_that_is_large_enough()
    {
        var named = Named(["https://w.example/a.svg", "any", "image/svg+xml"], ["https://w.example/180.png", "180x180", ""], ["https://w.example/16.png", "16x16", ""],
            ["https://w.example/48.png", "48x48", ""], ["data:image/png;base64,AA", "", ""]);
        Assert.Equal(["https://w.example/48.png", "https://w.example/a.svg", "https://w.example/180.png", "https://w.example/16.png"], SiteIcons.ListIconAddresses(named, Page).Select(a => a.AbsoluteUri));
        foreach (var bad in new[] { null, "", "null", "{}", "[[1]]", "[[\"x\"]]", "\"oops" }) Assert.Equal("/favicon.ico", Assert.Single(SiteIcons.ListIconAddresses(bad, Page)).AbsolutePath);
    }

    [Fact]
    public async Task Keeps_the_first_that_works_and_asks_once()
    {
        var web = new Web(a => a.AbsolutePath == "/favicon.ico" ? Png : "<html>"u8.ToArray());
        var icons = new SiteIcons(folder, web);
        Assert.True(icons.TryClaimFetch(Page));
        var path = await icons.FetchIcon(Page, Named(["https://w.example/page.png", "32x32", ""]), _ => true, _ => throw new InvalidOperationException());
        Assert.Equal(Png, File.ReadAllBytes(path!));
        Assert.Equal(2, web.Asked.Count);
        Assert.False(icons.TryClaimFetch(new Uri("https://w.example/other")));   // the same site
        Assert.Equal(path, new SiteIcons(folder).FindIcon(new Uri("https://w.example/")));
        Assert.False(new SiteIcons(folder).TryClaimFetch(Page));                 // still fresh in the next run
    }

    [Fact]
    public async Task A_site_without_one_is_not_asked_again_in_this_run()
    {
        var icons = new SiteIcons(folder, new Web(_ => null));
        Assert.True(icons.TryClaimFetch(Page));
        Assert.Null(await icons.FetchIcon(Page, null, _ => true, _ => throw new InvalidOperationException()));
        Assert.False(icons.TryClaimFetch(Page));
        Assert.Null(icons.FindIcon(Page));
    }

    [Fact]
    public void Knows_which_page_answered()
    {
        var named = Named(["https://other.example/x"], ["https://other.example/48.png", "48x48", ""]);
        Assert.Equal("other.example", SiteIcons.ReadAnsweringPage(named)!.Host);
        Assert.Equal(["/48.png", "/favicon.ico"], SiteIcons.ListIconAddresses(named, Page).Select(a => a.AbsolutePath));
        Assert.Null(SiteIcons.ReadAnsweringPage(null));
        Assert.NotEqual(SiteIcons.DrawScript(new Uri("https://w.example/a.svg")).Split('\n')[1], SiteIcons.DrawScript(new Uri("https://w.example/b.svg")).Split('\n')[1]);
    }

    [Fact]
    public async Task An_SVG_is_drawn_by_the_page()
    {
        var web = new Web(_ => null);
        var icons = new SiteIcons(folder, web);
        var named = Named(["https://w.example/logo.svg?v=2", "", ""]);
        var path = await icons.FetchIcon(Page, named, _ => true, a => Task.FromResult(a.AbsolutePath == "/logo.svg" ? SiteIcons.ReadDrawnIcon($"\"data:image/png;base64,{Convert.ToBase64String(Png)}\"") : null));
        Assert.Equal(Png, File.ReadAllBytes(path!));
        Assert.Empty(web.Asked);
        foreach (var bad in new[] { null, "", "none", "\"none\"", "data:image/png;base64,***", "data:text/html,x" }) Assert.Null(SiteIcons.ReadDrawnIcon(bad));
    }
}
