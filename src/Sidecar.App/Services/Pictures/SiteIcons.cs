using System.Text.Json;
using Sidecar.Core.Config;
using Sidecar.Core.IO;

namespace Sidecar.App.Services.Pictures;

/// <summary>
/// The small icons sites have, kept on this computer. One is only asked for while the site itself is open in
/// Sidecar, from the address the page names, so no site hears from Sidecar that wasn't opened.
/// </summary>
public sealed class SiteIcons(string folder, HttpMessageHandler? handler = null)
{
    /// <summary>Run in a page: its address, then every icon it names, with its sizes and type.</summary>
    public const string Script = "JSON.stringify([[location.href],...[...document.querySelectorAll('link[rel~=\"icon\" i],link[rel=\"apple-touch-icon\" i]')].map(l=>[l.href,l.getAttribute('sizes')||'',l.type||''])])";

    /// <summary>Run in a page: has it draw one of its icons as a PNG, for the kinds only a browser can draw. Answers
    /// nothing until it's drawn, so it's run again; then the PNG as a data address, or "none".</summary>
    public static string DrawScript(Uri icon) => $$"""
        (() => {
          const key = Symbol.for('sidecar icon ' + {{JsonSerializer.Serialize(icon.AbsoluteUri)}});
          if (window[key] !== undefined) return window[key];
          window[key] = '';
          const image = new Image();
          image.onerror = () => window[key] = 'none';
          image.onload = () => {
            try {
              const canvas = document.createElement('canvas'), wide = image.width || 64, high = image.height || 64, scale = 64 / Math.max(wide, high);
              canvas.width = canvas.height = 64;
              canvas.getContext('2d').drawImage(image, (64 - wide * scale) / 2, (64 - high * scale) / 2, wide * scale, high * scale);
              window[key] = canvas.toDataURL('image/png');
            } catch { window[key] = 'none'; }
          };
          image.src = {{JsonSerializer.Serialize(icon.AbsoluteUri)}};
          return '';
        })()
        """;

    /// <summary>The PNG in what <see cref="DrawScript"/> answered, or null when it hasn't one.</summary>
    public static byte[]? ReadDrawnIcon(string? answer)
    {
        const string Start = "data:image/png;base64,";
        if (answer?.Trim('"') is not { } text) return null;
        if (!text.StartsWith(Start) || text.Length > LargestDownload) return null;
        var data = new byte[text.Length];
        return Convert.TryFromBase64String(text[Start.Length..], data, out var length) ? data[..length] : null;
    }

    private const int LargestDownload = 1_000_000, WantedSize = 32, SvgSize = 64;
    private static readonly TimeSpan FreshFor = TimeSpan.FromDays(14);
    private readonly HttpClient client = new(handler ?? new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = LargestDownload };
    private readonly HashSet<string> claimed = [];

    public static SiteIcons ForThisMachine { get; } = new(AppSettings.BrowserProfileFolder + " icons");

    /// <summary>The site's name: its host without "www.".</summary>
    public static string ReadSiteName(Uri page) => page.IdnHost.StartsWith("www.") ? page.IdnHost[4..] : page.IdnHost;

    /// <summary>Where the site's icon is kept: named by the site, and its port when that isn't the usual one.</summary>
    private string BuildPath(Uri page)
    {
        var port = page.IsDefaultPort ? "" : "_" + page.Port;
        return Path.Combine(folder, ReadSiteName(page) + port);
    }

    public string? FindIcon(Uri page)
    {
        var path = BuildPath(page);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Whether to ask for one now: there's none, or an old one. True once per run, so a site without one isn't asked on every page.</summary>
    public bool TryClaimFetch(Uri page)
    {
        var isFresh = FindIcon(page) is { } path && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) <= FreshFor;
        if (isFresh) return false;
        return claimed.Add(BuildPath(page));
    }

    /// <summary>Gets the page's icon, trying the addresses it names and then the usual one. Null when none works.</summary>
    /// <param name="named">What <see cref="Script"/> answered.</param>
    /// <param name="shows">Whether an image can be shown.</param>
    /// <param name="draw">Has the page draw an SVG.</param>
    public async Task<string?> FetchIcon(Uri page, string? named, Func<byte[], bool> shows, Func<Uri, Task<byte[]?>> draw)
    {
        foreach (var address in ListIconAddresses(named, page))
        {
            try
            {
                var data = IsSvg(address, "") ? await draw(address) : await DownloadIcon(address);
                if (data is null || ImageFile.ExtensionOf(data) is null || !shows(data)) continue;
                WholeFile.Write(BuildPath(page), data);
                return BuildPath(page);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private async Task<byte[]?> DownloadIcon(Uri address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        using var answer = await client.SendAsync(request);
        return answer.IsSuccessStatusCode ? await answer.Content.ReadAsByteArrayAsync() : null;
    }

    private static bool IsSvg(Uri address, string type) => type.Contains("svg") || address.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    /// <summary>The rows <see cref="Script"/> answered: the page's address, then each icon's address, sizes and type.</summary>
    private static string[][] ReadRows(string? answer)
    {
        try
        {
            // A web view can give the answer as a JSON string holding the JSON.
            if (answer is ['"', ..]) answer = JsonSerializer.Deserialize<string>(answer);
            return string.IsNullOrEmpty(answer) ? [] : JsonSerializer.Deserialize<string[][]>(answer) ?? [];
        }
        catch (JsonException) { return []; }
    }

    /// <summary>The page that answered the script.</summary>
    public static Uri? ReadAnsweringPage(string? named)
    {
        if (ReadRows(named).FirstOrDefault() is not [{ } address]) return null;
        return Uri.TryCreate(address, UriKind.Absolute, out var page) ? page : null;
    }

    /// <summary>One icon the page names.</summary>
    private sealed record NamedIcon(Uri Address, int Size);

    /// <summary>Best first: the smallest that's large enough, then the largest. An SVG counts as 64. The usual address comes last.</summary>
    public static IReadOnlyList<Uri> ListIconAddresses(string? named, Uri page)
    {
        var icons = new List<NamedIcon>();
        foreach (var row in ReadRows(named))
        {
            if (row is not [{ } address, { } sizes, { } type] || !GameLibrary.IsWebUrl(address)) continue;
            var uri = new Uri(address);
            icons.Add(new NamedIcon(uri, IsSvg(uri, type) ? SvgSize : ReadFirstSize(sizes)));
        }
        var bestFirst = icons
            .OrderBy(icon => icon.Size < WantedSize)
            .ThenBy(icon => icon.Size < WantedSize ? -icon.Size : icon.Size)
            .Select(icon => icon.Address);
        return bestFirst.Append(new Uri(page, "/favicon.ico")).Distinct().Take(4).ToList();
    }

    /// <summary>The first size in a list such as "32x32 64x64", or 16 when there's none.</summary>
    private static int ReadFirstSize(string sizes) => sizes.Split('x', ' ') is [var first, ..] && int.TryParse(first, out var size) ? size : 16;
}
