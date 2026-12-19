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
    /// Run in a page that has settled: how large its view is, the picture it declares for previews, where the
    /// largest picture is that stands out, and where its own heading and what follows are. Menus and headers don't
    /// count, nor does what's behind text, nor one among equals, such as a gallery or the tiles of a map, nor ads. Answers nothing while the page loads, and "none" where it asks to sign in.
    /// </summary>
    public const string Script = """
        (() => {
          // Ads can keep a page loading for good, so one that has been there for a while will do.
          if (document.readyState !== 'complete' && (document.readyState === 'loading' || performance.now() < 8000)) return '';
          if (performance.getEntriesByType('navigation')[0]?.responseStatus >= 400) return 'none';
          if ([...document.querySelectorAll('input[type=password]')].some(i => i.getClientRects().length > 0)) return 'none';
          const wide = innerWidth, high = innerHeight, found = [];
          // A header with the page's own heading in it is part of what the page is about.
          const isMenu = e => { const h = e.closest('header,nav,footer,[role=banner],[role=navigation]'); return h && !(h.tagName === 'HEADER' && h.querySelector('h1')); };
          // What floats over the page, such as a video that follows along, or leads to another site is mostly ads.
          const isAd = e => {
            const link = e.closest('a[href]');
            const isPicture = link && /\.(png|jpe?g|webp|gif|avif)$/i.test(link.pathname);   // itself, only larger
            if (link && !isPicture && link.hostname && link.hostname.split('.').slice(-2).join('.') !== location.hostname.split('.').slice(-2).join('.')) return true;
            if (e.closest('ins,[id*=google_ads],[class*=advert],[id*=advert],[aria-label*=dvertisement]')) return true;
            for (let p = e; p && p !== document.body; p = p.parentElement) if (getComputedStyle(p).position === 'fixed') return true;
            return false;
          };
          const add = (e, behind) => {
            const r = e.getBoundingClientRect();
            const x = Math.max(r.left, 0), y = Math.max(r.top, 0), w = Math.min(r.right, wide) - x, h = Math.min(r.bottom, high) - y;
            if (w < 160 || h < 110 || w * h < r.width * r.height * .7 || w / h > 3.5 || w / h < .3 || w * h < wide * high * .04) return;
            if (isMenu(e) || e.closest('a')?.pathname === '/' || behind && w * h > wide * high * .6 || isAd(e)) return;
            const over = document.elementFromPoint(x + w / 2, y + h / 2);
            if (!over || over !== e && !e.contains(over) && (behind || !over.contains(e) && !e.parentElement?.contains(over))) return;
            found.push({ x, y, w, h });
          };
          for (const i of document.images) if (i.complete && i.naturalWidth >= 160) add(i);
          for (const e of document.querySelectorAll('canvas,video')) add(e);
          for (const e of [...document.querySelectorAll('div,section,figure,a,span')].slice(0, 5000))
            if (getComputedStyle(e).backgroundImage.includes('url(') && e.innerText.trim().length < 40) add(e, true);
          found.sort((a, b) => b.w * b.h - a.w * a.h);
          const best = found[0], inside = (a, b) => a.x >= b.x - 2 && a.y >= b.y - 2 && a.x + a.w <= b.x + b.w + 2 && a.y + a.h <= b.y + b.h + 2;
          const next = best && found.find(f => f !== best && !inside(f, best));
          let part = null;
          for (const e of document.querySelectorAll('h1')) {
            const r = e.getBoundingClientRect();
            if (r.width < 40 || r.height < 12 || r.top < 0 || r.left < 0 || r.top > high / 2 || isMenu(e) || e.closest('a')?.pathname === '/') continue;
            const x = Math.max(r.left - 16, 0), y = Math.max(r.top - 16, 0), w = Math.min(wide - x, 800), h = Math.min(high - y, w * 9 / 16);
            if (w >= 320 && h >= w / 3) { part = [x, y, w, h]; break; }
          }
          const alone = best && (!next || best.w * best.h >= next.w * next.h * 1.4);
          const declared = document.querySelector('meta[property="og:image"],meta[name="og:image"],meta[name="twitter:image"]')?.content;
          let address = null;
          try { if (declared) address = new URL(declared, location.href).href; } catch { }
          return JSON.stringify({ Width: wide, Declared: address, Best: alone ? [best.x, best.y, best.w, best.h] : null, Part: part });
        })()
        """;

    /// <summary>Run in a page: has it load a picture of its own, for a site that only gives them to its pages. Answers nothing until
    /// it's there, so it's run again; then the picture as a data address, or "none".</summary>
    public static string LoadScript(string address) => $$"""
        (() => {
          const key = Symbol.for('sidecar picture ' + {{JsonSerializer.Serialize(address)}});
          if (window[key] !== undefined) return window[key];
          window[key] = '';
          const image = new Image();
          image.onerror = () => window[key] = 'none';
          image.onload = () => {
            try {
              const canvas = document.createElement('canvas'), scale = Math.min(1, {{Widest}} / image.naturalWidth);
              canvas.width = image.naturalWidth * scale;
              canvas.height = image.naturalHeight * scale;
              canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
              window[key] = canvas.toDataURL('image/webp', .9);
            } catch { window[key] = 'none'; }
          };
          image.src = {{JsonSerializer.Serialize(address)}};
          return '';
        })()
        """;

    /// <summary>The picture in what the script above answered.</summary>
    public static byte[]? Loaded(string? answer)
    {
        if (answer?.Trim('"') is not { } text || !text.StartsWith("data:image/") || text.Length > MostBytes) return null;
        var data = new byte[text.Length];
        return Convert.TryFromBase64String(text[(text.IndexOf(',') + 1)..], data, out var length) ? data[..length] : null;
    }

    private sealed record Answer(double Width, string? Declared, double[]? Best, double[]? Part = null);

    /// <summary>What's remembered of a page that a picture was taken of.</summary>
    /// <param name="Declared">The address and the contents of the picture it declares, if that was looked at.</param>
    /// <param name="Rules">Which way of choosing it was taken by.</param>
    private sealed record Taken(string Site, string Page, string? Declared, string? Contents, int Rules = 0);

    /// <summary>One more each time what's chosen gets better. Pictures from before are taken again when their page is next open.</summary>
    private const int Rules = 2;

    private const int Widest = 960, Small = 320, MostBytes = 10_000_000;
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

    /// <summary>Whether there's a better way to choose the page's picture since it was taken.</summary>
    public bool IsOutdated(string url)
    {
        try { return JsonSerializer.Deserialize<Taken>(File.ReadAllBytes(PathOf(url, ".json")))?.Rules < Rules; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>How many times the page's picture was asked for again.</summary>
    public int AskedAgain(string url) => again.GetValueOrDefault(AddressOf(url));

    /// <summary>Forgets the page's picture, so it's taken again.</summary>
    public void Forget(string url)
    {
        again[AddressOf(url)] = AskedAgain(url) + 1;
        try { File.Delete(PathOf(url, ".jpg")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // being read: the new one replaces it
    }

    /// <summary>
    /// Keeps a picture for a page: the one it declares for previews, else what stands out on it, else its heading and
    /// what follows. What a site says is the picture of a page beats a guess, unless it says so of every page.
    /// </summary>
    /// <param name="answered">What the script answered.</param>
    /// <param name="snapshot">The page as it's shown.</param>
    /// <param name="load">Has the page itself load a picture.</param>
    public async Task<bool> Take(string url, string? answered, byte[] snapshot, Func<string, Task<byte[]?>>? load = null)
    {
        if (Read(answered) is not { } page || !Uri.TryCreate(url, UriKind.Absolute, out var address)) return false;
        try
        {
            var taken = new Taken(SiteIcons.SiteOf(address), address.GetLeftPart(UriPartial.Query), page.Declared, null, Rules);
            var seen = await Task.Run(() => (page.Best is [_, _, _, _] best ? Cut(snapshot, best, page.Width) : null)
                ?? (page.Part is [_, _, _, _] part ? Cut(snapshot, part, page.Width) : null) ?? Cut(snapshot, null, page.Width));
            byte[]? picture = null;
            if (page.Declared is { } declared && GameLibrary.IsWebUrl(declared) && !IsLogo(declared) && (await Download(declared) is { } data && CanRead(data) ? data : load is null ? null : await load(declared)) is { } found)
            {
                taken = taken with { Contents = Convert.ToHexString(SHA256.HashData(found)) };
                if (!IsShared(taken)) picture = await Task.Run(() => Cut(found, null, 0));
            }
            if ((picture ?? seen) is not { } kept) return false;
            WholeFile.Write(PathOf(url, ".jpg"), kept);
            // Another page of the site can turn out to declare the same one, and then this takes its place.
            if (picture is not null && seen is not null) WholeFile.Write(PathOf(url, ".page"), seen);
            else File.Delete(PathOf(url, ".page"));
            WholeFile.Write(PathOf(url, ".json"), JsonSerializer.SerializeToUtf8Bytes(taken));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }   // there's a card without a picture then
    }

    /// <summary>A site's logo says nothing about the page.</summary>
    private static bool IsLogo(string address) => Uri.TryCreate(address, UriKind.Absolute, out var at) && at.Segments[^1].Contains("logo", StringComparison.OrdinalIgnoreCase);

    private static bool CanRead(byte[] data)
    {
        using var codec = SKCodec.Create(new SKMemoryStream(data));
        return codec is not null;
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
        using (var codec = SKCodec.Create(new SKMemoryStream(data)))
            if (codec is null || (long)codec.Info.Width * codec.Info.Height > ImageSize.MostPixels) return null;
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
        if (part is null && width == 0 && from.Width < Small) return Plate(image);
        if (part is [_, _, < Small, var tall] && part[2] < tall * 1.5)
        {
            using var small = new SKBitmap();
            if (image.ExtractSubset(small, from)) return Plate(small, small.GetPixel(1, 1));
        }
        var smaller = Math.Min(1, (double)Widest / from.Width);
        using var surface = SKSurface.Create(new SKImageInfo((int)Math.Max(1, from.Width * smaller), (int)Math.Max(1, from.Height * smaller)));
        surface.Canvas.Clear(SKColors.White);
        using var whole = SKImage.FromBitmap(image);
        surface.Canvas.DrawImage(whole, from, SKRect.Create(surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var cut = surface.Snapshot();
        using var encoded = cut.Encode(SKEncodedImageFormat.Jpeg, 88);
        return encoded.ToArray();
    }

    /// <summary>A small picture, such as an item's, in the middle of a darker shade of itself, so a card doesn't blow it up or cut it off.</summary>
    /// <param name="around">The page's color around it, when it's cut from one.</param>
    private static byte[] Plate(SKBitmap image, SKColor? around = null)
    {
        const int Wide = 480, High = 270;
        double red = 0, green = 0, blue = 0, weight = 1;
        for (var y = 0; y < image.Height; y += 2)
            for (var x = 0; x < image.Width; x += 2)
            {
                var color = image.GetPixel(x, y);
                (red, green, blue, weight) = (red + color.Red * color.Alpha, green + color.Green * color.Alpha, blue + color.Blue * color.Alpha, weight + color.Alpha);
            }
        byte Shade(double sum, double of) => (byte)(24 + sum / weight * of);
        using var surface = SKSurface.Create(new SKImageInfo(Wide, High));
        using var paint = new SKPaint();
        paint.Shader = SKShader.CreateRadialGradient(new SKPoint(Wide / 2f, High / 2f), Wide * .6f, [new SKColor(Shade(red, .45), Shade(green, .45), Shade(blue, .45)), new SKColor(Shade(red, .12), Shade(green, .12), Shade(blue, .12))], SKShaderTileMode.Clamp);
        if (around is { } flat) surface.Canvas.Clear(flat); else surface.Canvas.DrawPaint(paint);
        var scale = Math.Min(1.7f, Math.Min(High * .8f / image.Height, Wide * .8f / image.Width));
        var (w, h) = (image.Width * scale, image.Height * scale);
        using var whole = SKImage.FromBitmap(image);
        surface.Canvas.DrawImage(whole, SKRect.Create((Wide - w) / 2, (High - h) / 2, w, h), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var cut = surface.Snapshot();
        using var encoded = cut.Encode(SKEncodedImageFormat.Jpeg, 90);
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
