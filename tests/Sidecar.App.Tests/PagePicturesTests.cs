using System.Net;
using System.Text.Json;
using Sidecar.App.Services.Pictures;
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

    private static string Answer(string? declared = null, double[]? best = null, double[]? part = null) =>
        JsonSerializer.Serialize(JsonSerializer.Serialize(new { Width = 200, Declared = declared, Best = best, Part = part }));   // a script's answer comes quoted

    /// <summary>The color a kept picture has in its middle.</summary>
    private SKColor Kept(string url)
    {
        using var image = SKBitmap.Decode(pictures.FindPicture(url));
        var color = image.GetPixel(image.Width / 2 + 5, image.Height / 2);
        return new[] { Page, Spot, Banner }.MinBy(c => Math.Abs(c.Red - color.Red) + Math.Abs(c.Green - color.Green) + Math.Abs(c.Blue - color.Blue));
    }

    [Fact]
    public async Task What_stands_out_is_cut_from_the_snapshot_at_any_scale()
    {
        Assert.True(await pictures.TakePicture("https://a.example/one", Answer(null, [100, 0, 100, 100], [0, 0, 100, 50]), Image(Page, Spot)));
        Assert.Equal(Spot, Kept("https://a.example/one#:~:text=some%20words"));
        using var image = SKBitmap.Decode(pictures.FindPicture("https://a.example/one"));
        Assert.Equal((480, 270), (image.Width, image.Height));   // small and square, so whole, with room beside it
        await pictures.TakePicture("https://a.example/wide", Answer(null, [0, 0, 200, 100]), Image(Page, Spot));
        using var wide = SKBitmap.Decode(pictures.FindPicture("https://a.example/wide"));
        Assert.Equal((400, 200), (wide.Width, wide.Height));
    }

    [Fact]
    public async Task A_declared_picture_is_used_until_another_page_of_the_site_has_it_too()
    {
        web["https://a.example/one.png"] = web["https://a.example/two.png"] = Image(Banner);   // the same one under two addresses
        await pictures.TakePicture("https://a.example/one", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal(Banner, Kept("https://a.example/one"));
        await pictures.TakePicture("https://a.example/one#part", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal(Banner, Kept("https://a.example/one#part"));   // the same page
        await pictures.TakePicture("https://b.example/", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal((Banner, Banner), (Kept("https://b.example/"), Kept("https://a.example/one")));   // another site

        await pictures.TakePicture("https://a.example/two", Answer("https://a.example/two.png"), Image(Page));
        Assert.Equal((Page, Page, Page), (Kept("https://a.example/one"), Kept("https://a.example/one#part"), Kept("https://a.example/two")));
        await pictures.TakePicture("https://a.example/three", Answer("https://a.example/one.png"), Image(Page));
        Assert.Equal(Page, Kept("https://a.example/three"));
    }

    [Fact]
    public async Task The_same_declared_address_is_shared_even_when_the_site_changes_what_is_there()
    {
        web["https://a.example/cover.png"] = Image(Banner);
        await pictures.TakePicture("https://a.example/one", Answer("https://a.example/cover.png"), Image(Page));
        Assert.Equal(Banner, Kept("https://a.example/one"));

        web["https://a.example/cover.png"] = Image(Spot);   // a picture of the day, under one address
        await pictures.TakePicture("https://a.example/two", Answer("https://a.example/cover.png"), Image(Page));
        Assert.Equal((Page, Page), (Kept("https://a.example/one"), Kept("https://a.example/two")));
    }

    [Fact]
    public async Task What_the_page_declares_beats_what_stands_out_unless_it_is_the_logo()
    {
        web["https://a.example/banner.png"] = web["https://a.example/site-logo.png"] = Image(Banner);
        await pictures.TakePicture("https://a.example/one", Answer("https://a.example/banner.png", [100, 0, 100, 100]), Image(Page, Spot));
        Assert.Equal(Banner, Kept("https://a.example/one"));
        await pictures.TakePicture("https://a.example/two", Answer("https://a.example/site-logo.png", [100, 0, 100, 100]), Image(Page, Spot));
        Assert.Equal(Spot, Kept("https://a.example/two"));
    }

    [Fact]
    public async Task A_page_loads_its_picture_itself_when_the_site_refuses_it()
    {
        var asked = new List<string>();
        await pictures.TakePicture("https://a.example/one", Answer("https://a.example/refused.png"), Image(Page), address => { asked.Add(address); return Task.FromResult<byte[]?>(Image(Banner)); });
        Assert.Equal(Banner, Kept("https://a.example/one"));
        Assert.Equal(["https://a.example/refused.png"], asked);
        Assert.Equal([1, 2, 3], PageLayoutScript.ReadLoadedPicture("\"data:image/webp;base64,AQID\"")!);
        Assert.Null(PageLayoutScript.ReadLoadedPicture("\"none\""));
    }

    [Fact]
    public async Task A_small_one_goes_in_the_middle_of_a_plate_and_the_heading_is_next_best()
    {
        using var icon = new SKBitmap(128, 128);
        icon.Erase(Banner);
        icon.Erase(SKColors.White, SKRectI.Create(0, 0, 20, 20));
        web["https://a.example/icon.webp"] = icon.Encode(SKEncodedImageFormat.Webp, 100).ToArray();
        await pictures.TakePicture("https://a.example/one", Answer("https://a.example/icon.webp"), Image(Page));
        Assert.Equal(Banner, Kept("https://a.example/one"));
        using (var image = SKBitmap.Decode(pictures.FindPicture("https://a.example/one"))) Assert.Equal((480, 270), (image.Width, image.Height));
        await pictures.TakePicture("https://a.example/two", Answer(part: [100, 0, 100, 50]), Image(Page, Spot));
        Assert.Equal(Spot, Kept("https://a.example/two"));
    }

    [Fact]
    public async Task One_taken_by_older_rules_is_outdated()
    {
        await pictures.TakePicture("https://a.example/one", Answer(), Image(Page));
        Assert.False(pictures.IsOutdated("https://a.example/one"));
        var about = Directory.GetFiles(folder, "*.json").Single();
        File.WriteAllText(about, """{"Site":"a.example","Page":"https://a.example/one","Declared":null,"Contents":null}""");
        Assert.True(pictures.IsOutdated("https://a.example/one"));
        Assert.False(pictures.IsOutdated("https://a.example/never"));
    }

    [Fact]
    public async Task Without_either_there_is_the_snapshot_and_an_empty_one_is_nothing()
    {
        await pictures.TakePicture("https://a.example/gone", Answer("https://a.example/missing.png"), Image(Page));
        Assert.Equal(Page, Kept("https://a.example/gone"));
        using var white = new SKBitmap(50, 50);
        white.Erase(SKColors.White);
        Assert.False(await pictures.TakePicture("https://a.example/white", Answer(), white.Encode(SKEncodedImageFormat.Png, 100).ToArray()));
        Assert.False(await pictures.TakePicture("https://a.example/odd", "nonsense", Image(Page)));
        Assert.Null(pictures.FindPicture("https://a.example/white"));
    }

    [Fact]
    public async Task A_forgotten_one_is_asked_for_again()
    {
        await pictures.TakePicture("https://a.example/one", Answer(), Image(Page));
        Assert.Equal(0, pictures.CountAskedAgain("https://a.example/one"));
        pictures.ForgetPicture("https://a.example/one");
        Assert.Null(pictures.FindPicture("https://a.example/one"));
        Assert.Equal(1, pictures.CountAskedAgain("https://a.example/one"));
    }
}
