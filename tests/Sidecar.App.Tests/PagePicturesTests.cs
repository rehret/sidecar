using System.Net;
using System.Text.Json;
using Sidecar.App.Services;
using SkiaSharp;

namespace Sidecar.App.Tests;

public sealed class PagePicturesTests : IDisposable
{
    private sealed class Web(Func<string, byte[]?> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel) => Task.FromResult(
            answer(request.RequestUri!.AbsoluteUri) is { } data ? new HttpResponseMessage { Content = new ByteArrayContent(data) } : new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    private static readonly SKColor Page = SKColors.Blue, Spot = SKColors.Red, Banner = SKColors.Lime;
    private readonly string folder = Path.Combine(Path.GetTempPath(), "sidecar-pictures-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> web = [];
    private readonly PagePictures pictures;

    public PagePicturesTests() => pictures = new PagePictures(folder, new Web(web.GetValueOrDefault));
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    /// <summary>One color with a small white corner, so it isn't blank, and a spot on the right half.</summary>
    private static byte[] Image(SKColor color, SKColor? right = null)
    {
        using var image = new SKBitmap(400, 200);
        image.Erase(color);
        if (right is { } spot) image.Erase(spot, SKRectI.Create(200, 0, 200, 200));
        image.Erase(SKColors.White, SKRectI.Create(0, 0, 30, 30));
        image.Erase(SKColors.White, SKRectI.Create(200, 0, 30, 30));
        return image.Encode(SKEncodedImageFormat.Png, 100).ToArray();
    }

    private static string Answer(string? declared = null, double[]? best = null) =>
        JsonSerializer.Serialize(JsonSerializer.Serialize(new { Width = 200, Declared = declared, Best = best }));   // a script's answer comes quoted

    /// <summary>The color a kept picture has in its middle.</summary>
    private SKColor Kept(string url)
    {
        using var image = SKBitmap.Decode(pictures.Find(url));
        var color = image.GetPixel(image.Width / 2 + 5, image.Height / 2);
        return new[] { Page, Spot, Banner }.MinBy(c => Math.Abs(c.Red - color.Red) + Math.Abs(c.Green - color.Green) + Math.Abs(c.Blue - color.Blue));
    }

    [Fact]
    public async Task What_stands_out_is_cut_from_the_snapshot_at_any_scale()
    {
        web["https://a.example/banner.png"] = Image(Banner);
        Assert.True(await pictures.Take("https://a.example/one", Answer("https://a.example/banner.png", [100, 0, 100, 100]), Image(Page, Spot)));
        Assert.Equal(Spot, Kept("https://a.example/one#:~:text=some%20words"));
        using var image = SKBitmap.Decode(pictures.Find("https://a.example/one"));
        Assert.Equal((200, 200), (image.Width, image.Height));
    }

    [Fact]
    public async Task A_declared_picture_is_used_until_another_page_of_the_site_has_it_too()
    {
        web["https://a.example/one.png"] = web["https://a.example/two.png"] = Image(Banner);   // the same one under two addresses
        await pictures.Take("https://a.example/one", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal(Banner, Kept("https://a.example/one"));
        await pictures.Take("https://a.example/one#part", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal(Banner, Kept("https://a.example/one#part"));   // the same page
        await pictures.Take("https://b.example/", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal((Banner, Banner), (Kept("https://b.example/"), Kept("https://a.example/one")));   // another site

        await pictures.Take("https://a.example/two", Answer("https://a.example/two.png"), Image(Page));
        Assert.Equal((Page, Page, Page), (Kept("https://a.example/one"), Kept("https://a.example/one#part"), Kept("https://a.example/two")));
        await pictures.Take("https://a.example/three", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal(Page, Kept("https://a.example/three"));
    }

    [Fact]
    public async Task Without_either_there_is_the_snapshot_and_an_empty_one_is_nothing()
    {
        await pictures.Take("https://a.example/gone", Answer("https://a.example/missing.png"), Image(Page));
        Assert.Equal(Page, Kept("https://a.example/gone"));
        using var white = new SKBitmap(50, 50);
        white.Erase(SKColors.White);
        Assert.False(await pictures.Take("https://a.example/white", Answer(), white.Encode(SKEncodedImageFormat.Png, 100).ToArray()));
        Assert.False(await pictures.Take("https://a.example/odd", "nonsense", Image(Page)));
        Assert.Null(pictures.Find("https://a.example/white"));
    }

    [Fact]
    public async Task A_forgotten_one_is_asked_for_again()
    {
        await pictures.Take("https://a.example/one", Answer(), Image(Page));
        Assert.Equal(0, pictures.AskedAgain("https://a.example/one"));
        pictures.Forget("https://a.example/one");
        Assert.Null(pictures.Find("https://a.example/one"));
        Assert.Equal(1, pictures.AskedAgain("https://a.example/one"));
    }
}
