using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sidecar.Core.Config;
using Sidecar.Core.IO;
using SkiaSharp;

namespace Sidecar.App.Services;

/// <summary>
/// Pictures for web page cards, kept on this computer. One is only taken while the card's own page is open in
/// Sidecar, from what the page shows or names, so no site hears from Sidecar that wasn't opened.
/// </summary>
public sealed class PagePictures(string folder, HttpMessageHandler? handler = null)
{
    /// <summary>
    /// Run in a page that has settled: how large its view is, the picture it declares for previews, and where the
    /// largest picture is that stands out. Menus and headers don't count, nor does one among equals, such as a
    /// gallery or the tiles of a map. Answers nothing while the page loads, and "none" where it asks to sign in.
    /// </summary>
    public const string Script = """
        (() => {
          if (document.readyState !== 'complete') return '';
          if ([...document.querySelectorAll('input[type=password]')].some(i => i.getClientRects().length > 0)) return 'none';
          const wide = innerWidth, high = innerHeight, found = [];
          const add = e => {
            const r = e.getBoundingClientRect();
            const x = Math.max(r.left, 0), y = Math.max(r.top, 0), w = Math.min(r.right, wide) - x, h = Math.min(r.bottom, high) - y;
            if (w < 160 || h < 110 || w * h < r.width * r.height * .7 || w / h > 3.5 || w / h < .3 || w * h < wide * high * .04) return;
            if (e.closest('header,nav,footer,[role=banner],[role=navigation]') || e.closest('a')?.pathname === '/') return;
            const over = document.elementFromPoint(x + w / 2, y + h / 2);
            if (!over || over !== e && !e.contains(over) && !over.contains(e) && !e.parentElement?.contains(over)) return;
            found.push({ x, y, w, h });
          };
          for (const i of document.images) if (i.complete && i.naturalWidth >= 160) add(i);
          for (const e of document.querySelectorAll('canvas,video')) add(e);
          for (const e of [...document.querySelectorAll('div,section,figure,a,span')].slice(0, 5000))
            if (getComputedStyle(e).backgroundImage.includes('url(')) add(e);
          found.sort((a, b) => b.w * b.h - a.w * a.h);
          const best = found[0], inside = (a, b) => a.x >= b.x - 2 && a.y >= b.y - 2 && a.x + a.w <= b.x + b.w + 2 && a.y + a.h <= b.y + b.h + 2;
          const next = best && found.find(f => f !== best && !inside(f, best));
          const alone = best && (!next || best.w * best.h >= next.w * next.h * 1.4);
          const declared = document.querySelector('meta[property="og:image"],meta[name="og:image"],meta[name="twitter:image"]')?.content;
          let address = null;
          try { if (declared) address = new URL(declared, location.href).href; } catch { }
          return JSON.stringify({ Width: wide, Declared: address, Best: alone ? [best.x, best.y, best.w, best.h] : null });
        })()
        """;

    private sealed record Answer(double Width, string? Declared, double[]? Best);

    /// <summary>What's remembered of a page that a picture was taken of.</summary>
    /// <param name="Declared">The address and the contents of the picture it declares, if that was looked at.</param>
    private sealed record Taken(string Site, string Page, string? Declared, string? Contents);

    private const int Widest = 960, MostBytes = 10_000_000;
    private readonly HttpClient web = new(handler ?? new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MostBytes };
    private readonly Dictionary<string, int> again = [];

    public static PagePictures ForThisMachine { get; } = new(AppSettings.BrowserProfileFolder + " pictures");

    /// <summary>An address without the text it goes to, which isn't part of where the page is.</summary>
    public static string AddressOf(string url)
    {
        var address = Uri.TryCreate(url, UriKind.Absolute, out var page) ? page.AbsoluteUri : url;
        var at = address.IndexOf(":~:", StringComparison.Ordinal);
        return (at < 0 ? address : address[..at]).TrimEnd('#');
    }

    private string PathOf(string url, string extension) => Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(AddressOf(url))))[..32] + extension);

    public string? Find(string url) => PathOf(url, ".jpg") is var path && File.Exists(path) ? path : null;

    /// <summary>How many times the page's picture was asked for again.</summary>
    public int AskedAgain(string url) => again.GetValueOrDefault(AddressOf(url));

    /// <summary>Forgets the page's picture, so it's taken again.</summary>
    public void Forget(string url)
    {
        again[AddressOf(url)] = AskedAgain(url) + 1;
        try { File.Delete(PathOf(url, ".jpg")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // being read: the new one replaces it
    }

    /// <summary>Keeps a picture for a page: what stands out on it, else what it declares, else the snapshot.</summary>
    /// <param name="answered">What the script answered.</param>
    /// <param name="snapshot">The page as it's shown.</param>
    public async Task<bool> Take(string url, string? answered, byte[] snapshot)
    {
        if (Read(answered) is not { } page || !Uri.TryCreate(url, UriKind.Absolute, out var address)) return false;
        try
        {
            var taken = new Taken(SiteIcons.SiteOf(address), address.GetLeftPart(UriPartial.Query), page.Declared, null);
            byte[]? picture = null;
            var whole = await Task.Run(() => Cut(snapshot, null, page.Width));
            if (page.Best is [_, _, _, _] best) picture = await Task.Run(() => Cut(snapshot, best, page.Width));
            var stands = picture is not null;
            if (!stands && page.Declared is { } declared && GameLibrary.IsWebUrl(declared) && await Download(declared) is { } data)
            {
                taken = taken with { Contents = Convert.ToHexString(SHA256.HashData(data)) };
                if (!IsShared(taken)) picture = await Task.Run(() => Cut(data, null, 0));
            }
            if ((picture ?? whole) is not { } kept) return false;
            WholeFile.Write(PathOf(url, ".jpg"), kept);
            // Another page of the site can turn out to declare the same one, and then this takes its place.
            if (picture is not null && !stands && whole is not null) WholeFile.Write(PathOf(url, ".page"), whole);
            else File.Delete(PathOf(url, ".page"));
            WholeFile.Write(PathOf(url, ".json"), JsonSerializer.SerializeToUtf8Bytes(taken));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }   // there's a card without a picture then
    }

    private static Answer? Read(string? answered)
    {
        try
        {
            if (answered is ['"', ..]) answered = JsonSerializer.Deserialize<string>(answered);
            return string.IsNullOrEmpty(answered) ? null : JsonSerializer.Deserialize<Answer>(answered);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Whether another page of the site declares the same picture. If so, that says nothing about the other page either, so that one gets its snapshot.</summary>
    private bool IsShared(Taken mine)
    {
        var shared = false;
        if (!Directory.Exists(folder)) return false;
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            Taken? other = null;
            try { other = JsonSerializer.Deserialize<Taken>(File.ReadAllBytes(file)); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
            if (other is null || other.Site != mine.Site || other.Page == mine.Page || other.Declared != mine.Declared && (other.Contents is null || other.Contents != mine.Contents)) continue;
            shared = true;
            var page = Path.ChangeExtension(file, ".page");
            if (File.Exists(page)) File.Move(page, Path.ChangeExtension(file, ".jpg"), overwrite: true);
        }
        return shared;
    }

    private async Task<byte[]?> Download(string address)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
            using var answer = await web.SendAsync(request);
            return answer.IsSuccessStatusCode ? await answer.Content.ReadAsByteArrayAsync() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    /// <summary>Part of a picture, or all of it, no larger than a card needs. Null when it can't be read or is all one color.</summary>
    /// <param name="part">Left, top, width and height, in the units of <paramref name="width"/>.</param>
    private static byte[]? Cut(byte[] data, double[]? part, double width)
    {
        if (ImageSize.Of(data) is not { } size || size.Width * size.Height > ImageSize.MostPixels) return null;
        using var image = SKBitmap.Decode(data);
        if (image is null) return null;
        var from = SKRectI.Create(image.Width, image.Height);
        if (part is not null)
        {
            var scale = image.Width / width;
            from = SKRectI.Round(SKRect.Create((float)(part[0] * scale), (float)(part[1] * scale), (float)(part[2] * scale), (float)(part[3] * scale)));
            if (!from.IntersectsWith(SKRectI.Create(image.Width, image.Height))) return null;
            from.Intersect(SKRectI.Create(image.Width, image.Height));
        }
        if (from.Width < 2 || from.Height < 2 || IsBlank(image, from)) return null;
        var smaller = Math.Min(1, (double)Widest / from.Width);
        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Max(1, from.Width * smaller), (int)Math.Max(1, from.Height * smaller)));
        surface.Canvas.Clear(SKColors.White);
        using var whole = SKImage.FromBitmap(image);
        surface.Canvas.DrawImage(whole, from, SKRect.Create(surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var cut = surface.Snapshot();
        using var encoded = cut.Encode(SKEncodedImageFormat.Jpeg, 88);
        return encoded.ToArray();
    }

    private static bool IsBlank(SKBitmap image, SKRectI part)
    {
        const int Steps = 24;
        var first = image.GetPixel(part.Left, part.Top);
        for (var y = 0; y < Steps; y++)
            for (var x = 0; x < Steps; x++)
                if (image.GetPixel(part.Left + part.Width * x / Steps, part.Top + part.Height * y / Steps) != first) return false;
        return true;
    }
}
