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
              const canvas = document.createElement('canvas'), scale = Math.min(1, {{WidestPicture}} / image.naturalWidth);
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

    /// <summary>The picture in what <see cref="LoadScript"/> answered, or null when it hasn't one.</summary>
    public static byte[]? ReadLoadedPicture(string? answer)
    {
        if (answer?.Trim('"') is not { } text) return null;
        if (!text.StartsWith("data:image/") || text.Length > LargestDownload) return null;
        var data = new byte[text.Length];
        var base64 = text[(text.IndexOf(',') + 1)..];
        return Convert.TryFromBase64String(base64, data, out var length) ? data[..length] : null;
    }

    /// <summary>What <see cref="Script"/> answers about a page. The property names are the script's.</summary>
    /// <param name="Width">How wide the page's view is; the rectangles are in its units.</param>
    /// <param name="Declared">The picture it declares for previews.</param>
    /// <param name="Best">Left, top, width and height of the largest picture that stands out.</param>
    /// <param name="Part">Left, top, width and height of its heading and what follows.</param>
    private sealed record PageLayout(double Width, string? Declared, double[]? Best, double[]? Part = null);

    /// <summary>What's remembered of a page that a picture was taken of. Kept as JSON beside the picture, so the property names stay.</summary>
    /// <param name="Declared">The address of the picture it declares, if that was looked at.</param>
    /// <param name="Contents">A hash of that picture's contents.</param>
    /// <param name="Rules">Which way of choosing it was taken by.</param>
    private sealed record PictureRecord(string Site, string Page, string? Declared, string? Contents, int Rules = 0)
    {
        /// <summary>Whether another page of the same site declares the same picture, by its address or its contents.</summary>
        public bool SharesPictureWith(PictureRecord other)
        {
            if (other.Site != Site || other.Page == Page) return false;
            if (other.Declared == Declared) return true;
            return other.Contents is not null && other.Contents == Contents;
        }
    }

    /// <summary>One more each time what's chosen gets better. Pictures from before are taken again when their page is next open.</summary>
    private const int CurrentRules = 2;

    private const int WidestPicture = 960, SmallPictureWidth = 320, LargestDownload = 10_000_000;
    private readonly HttpClient client = new(handler ?? new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = LargestDownload };
    private readonly Dictionary<string, int> timesAskedAgain = [];

    public static PagePictures ForThisMachine { get; } = new(AppSettings.BrowserProfileFolder + " pictures");

    /// <summary>An address without the text it goes to, which isn't part of where the page is.</summary>
    public static string RemoveTextFragment(string url)
    {
        var address = Uri.TryCreate(url, UriKind.Absolute, out var page) ? page.AbsoluteUri : url;
        var at = address.IndexOf(":~:", StringComparison.Ordinal);
        var withoutFragment = at < 0 ? address : address[..at];
        return withoutFragment.TrimEnd('#');
    }

    /// <summary>Where a page's file of this kind is kept: named by a hash of its address.</summary>
    private string BuildPath(string url, string extension)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(RemoveTextFragment(url)));
        return Path.Combine(folder, Convert.ToHexString(hash)[..32] + extension);
    }

    public string? FindPicture(string url)
    {
        var path = BuildPath(url, ".jpg");
        return File.Exists(path) ? path : null;
    }

    /// <summary>Whether there's a better way to choose the page's picture since it was taken.</summary>
    public bool IsOutdated(string url)
    {
        try { return JsonSerializer.Deserialize<PictureRecord>(File.ReadAllBytes(BuildPath(url, ".json")))?.Rules < CurrentRules; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>How many times the page's picture was asked for again.</summary>
    public int CountAskedAgain(string url) => timesAskedAgain.GetValueOrDefault(RemoveTextFragment(url));

    /// <summary>Forgets the page's picture, so it's taken again.</summary>
    public void ForgetPicture(string url)
    {
        timesAskedAgain[RemoveTextFragment(url)] = CountAskedAgain(url) + 1;
        try { File.Delete(BuildPath(url, ".jpg")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }   // being read: the new one replaces it
    }

    /// <summary>
    /// Keeps a picture for a page: the one it declares for previews, else what stands out on it, else its heading and
    /// what follows. What a site says is the picture of a page beats a guess, unless it says so of every page.
    /// </summary>
    /// <param name="answered">What <see cref="Script"/> answered.</param>
    /// <param name="snapshot">The page as it's shown.</param>
    /// <param name="load">Has the page itself load a picture.</param>
    public async Task<bool> TakePicture(string url, string? answered, byte[] snapshot, Func<string, Task<byte[]?>>? load = null)
    {
        if (ReadLayout(answered) is not { } layout) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var address)) return false;
        try
        {
            var record = new PictureRecord(SiteIcons.ReadSiteName(address), address.GetLeftPart(UriPartial.Query), layout.Declared, null, CurrentRules);
            var seen = await Task.Run(() => CutSeenPicture(snapshot, layout));
            byte[]? declaredPicture = null;
            if (await FetchDeclaredPicture(layout.Declared, load) is { } fetched)
            {
                record = record with { Contents = Convert.ToHexString(SHA256.HashData(fetched)) };
                var sharing = FindRecordsSharing(record);
                // The shared picture says nothing about those pages either, so they get their snapshots back.
                foreach (var other in sharing) RestoreSnapshot(other);
                if (sharing.Count == 0) declaredPicture = await Task.Run(() => CutCardPicture(fetched, null, 0));
            }
            if ((declaredPicture ?? seen) is not { } kept) return false;
            WholeFile.Write(BuildPath(url, ".jpg"), kept);
            // Another page of the site can turn out to declare the same one, and then this takes its place.
            if (declaredPicture is not null && seen is not null) WholeFile.Write(BuildPath(url, ".page"), seen);
            else File.Delete(BuildPath(url, ".page"));
            WholeFile.Write(BuildPath(url, ".json"), JsonSerializer.SerializeToUtf8Bytes(record));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }   // there's a card without a picture then
    }

    /// <summary>What stands out on the page, else its heading and what follows, else the whole view.</summary>
    private static byte[]? CutSeenPicture(byte[] snapshot, PageLayout layout)
    {
        if (layout.Best is [_, _, _, _] best && CutCardPicture(snapshot, best, layout.Width) is { } standsOut) return standsOut;
        if (layout.Part is [_, _, _, _] part && CutCardPicture(snapshot, part, layout.Width) is { } heading) return heading;
        return CutCardPicture(snapshot, null, layout.Width);
    }

    /// <summary>The picture the page declares for previews, or null when it declares none worth having.</summary>
    private async Task<byte[]?> FetchDeclaredPicture(string? declared, Func<string, Task<byte[]?>>? load)
    {
        if (declared is null || !GameLibrary.IsWebUrl(declared) || IsLogo(declared)) return null;
        if (await DownloadPicture(declared) is { } data && ImageSize.ReadSize(data) is not null) return data;
        // Some sites only give their pictures to their own pages.
        return load is null ? null : await load(declared);
    }

    /// <summary>A site's logo says nothing about the page.</summary>
    private static bool IsLogo(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var at)) return false;
        return at.Segments[^1].Contains("logo", StringComparison.OrdinalIgnoreCase);
    }

    private static PageLayout? ReadLayout(string? answered)
    {
        try
        {
            // A web view can give the answer as a JSON string holding the JSON.
            if (answered is ['"', ..]) answered = JsonSerializer.Deserialize<string>(answered);
            return string.IsNullOrEmpty(answered) ? null : JsonSerializer.Deserialize<PageLayout>(answered);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The record files of other pages of the site that declare the same picture.</summary>
    private List<string> FindRecordsSharing(PictureRecord mine)
    {
        if (!Directory.Exists(folder)) return [];
        var sharing = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.json"))
        {
            PictureRecord? other = null;
            try { other = JsonSerializer.Deserialize<PictureRecord>(File.ReadAllBytes(file)); }
            catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { }
            if (other is not null && mine.SharesPictureWith(other)) sharing.Add(file);
        }
        return sharing;
    }

    /// <summary>Puts a page's snapshot, kept for this, in place of its picture.</summary>
    private static void RestoreSnapshot(string recordFile)
    {
        var snapshot = Path.ChangeExtension(recordFile, ".page");
        if (File.Exists(snapshot)) File.Move(snapshot, Path.ChangeExtension(recordFile, ".jpg"), overwrite: true);
    }

    private async Task<byte[]?> DownloadPicture(string address)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, address);
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
            using var answer = await client.SendAsync(request);
            return answer.IsSuccessStatusCode ? await answer.Content.ReadAsByteArrayAsync() : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return null; }
    }

    /// <summary>Part of a picture, or all of it, no larger than a card needs. Null when it can't be read or is all one color.</summary>
    /// <param name="part">Left, top, width and height, in the units of <paramref name="width"/>.</param>
    /// <param name="width">The width <paramref name="part"/> is measured against; 0 for a whole picture that was downloaded.</param>
    private static byte[]? CutCardPicture(byte[] data, double[]? part, double width)
    {
        if (ImageSize.ReadSize(data) is not { } size || size.Width * size.Height > ImageSize.MostPixels) return null;
        using var image = SKBitmap.Decode(data);
        if (image is null) return null;
        var whole = SKRectI.Create(image.Width, image.Height);
        var from = whole;
        if (part is not null)
        {
            var scale = image.Width / width;
            var scaled = SKRect.Create((float)(part[0] * scale), (float)(part[1] * scale), (float)(part[2] * scale), (float)(part[3] * scale));
            from = SKRectI.Round(scaled);
            if (!from.IntersectsWith(whole)) return null;
            from.Intersect(whole);
        }
        if (from.Width < 2 || from.Height < 2 || IsBlank(image, from)) return null;

        // A small downloaded picture, such as an item's, would be blown up on a card.
        var isSmallDownload = part is null && width == 0 && from.Width < SmallPictureWidth;
        if (isSmallDownload) return CreatePlate(image);
        // So would a small, squarish one cut from a page; it goes on the page's own color.
        var isSmallCut = part is [_, _, var partWidth, var partHeight] && partWidth < SmallPictureWidth && partWidth < partHeight * 1.5;
        if (isSmallCut)
        {
            using var small = new SKBitmap();
            if (image.ExtractSubset(small, from)) return CreatePlate(small, small.GetPixel(1, 1));
        }

        var shrink = Math.Min(1, (double)WidestPicture / from.Width);
        var cutSize = new SKImageInfo((int)Math.Max(1, from.Width * shrink), (int)Math.Max(1, from.Height * shrink));
        using var surface = SKSurface.Create(cutSize);
        surface.Canvas.Clear(SKColors.White);
        using var source = SKImage.FromBitmap(image);
        var target = SKRect.Create(surface.Canvas.DeviceClipBounds.Width, surface.Canvas.DeviceClipBounds.Height);
        surface.Canvas.DrawImage(source, from, target, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var cut = surface.Snapshot();
        using var encoded = cut.Encode(SKEncodedImageFormat.Jpeg, 88);
        return encoded.ToArray();
    }

    /// <summary>A small picture, such as an item's, in the middle of a darker shade of itself, so a card doesn't blow it up or cut it off.</summary>
    /// <param name="around">The page's color around it, when it's cut from one.</param>
    private static byte[] CreatePlate(SKBitmap image, SKColor? around = null)
    {
        const int PlateWidth = 480, PlateHeight = 270;
        // The picture's average color, weighted by how opaque each pixel is; every other pixel is enough.
        double red = 0, green = 0, blue = 0, weight = 1;
        for (var y = 0; y < image.Height; y += 2)
        {
            for (var x = 0; x < image.Width; x += 2)
            {
                var color = image.GetPixel(x, y);
                red += color.Red * color.Alpha;
                green += color.Green * color.Alpha;
                blue += color.Blue * color.Alpha;
                weight += color.Alpha;
            }
        }
        SKColor Shade(double darkness) => new((byte)(24 + red / weight * darkness), (byte)(24 + green / weight * darkness), (byte)(24 + blue / weight * darkness));

        using var surface = SKSurface.Create(new SKImageInfo(PlateWidth, PlateHeight));
        if (around is { } pageColor)
        {
            surface.Canvas.Clear(pageColor);
        }
        else
        {
            using var paint = new SKPaint();
            paint.Shader = SKShader.CreateRadialGradient(new SKPoint(PlateWidth / 2f, PlateHeight / 2f), PlateWidth * .6f, [Shade(.45), Shade(.12)], SKShaderTileMode.Clamp);
            surface.Canvas.DrawPaint(paint);
        }
        var scale = Math.Min(1.7f, Math.Min(PlateHeight * .8f / image.Height, PlateWidth * .8f / image.Width));
        var (width, height) = (image.Width * scale, image.Height * scale);
        using var source = SKImage.FromBitmap(image);
        surface.Canvas.DrawImage(source, SKRect.Create((PlateWidth - width) / 2, (PlateHeight - height) / 2, width, height), new SKSamplingOptions(SKCubicResampler.Mitchell));
        using var plate = surface.Snapshot();
        using var encoded = plate.Encode(SKEncodedImageFormat.Jpeg, 90);
        return encoded.ToArray();
    }

    /// <summary>Whether a part of a picture is all one color, judged on a grid of points.</summary>
    private static bool IsBlank(SKBitmap image, SKRectI part)
    {
        const int Steps = 24;
        var first = image.GetPixel(part.Left, part.Top);
        for (var y = 0; y < Steps; y++)
        {
            for (var x = 0; x < Steps; x++)
            {
                if (image.GetPixel(part.Left + part.Width * x / Steps, part.Top + part.Height * y / Steps) != first) return false;
            }
        }
        return true;
    }
}
