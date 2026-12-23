using System.Text.Json;
using Sidecar.Core.Config;
using Sidecar.Core.IO;

namespace Sidecar.App.Services;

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

    /// <summary>The PNG in what the script above answered.</summary>
    public static byte[]? ReadDrawnIcon(string? answer)
    {
        const string Start = "data:image/png;base64,";
        if (answer?.Trim('"') is not { } text || !text.StartsWith(Start) || text.Length > MostBytes) return null;
        var data = new byte[text.Length];
        return Convert.TryFromBase64String(text[Start.Length..], data, out var length) ? data[..length] : null;
    }

    private const int MostBytes = 1_000_000, Wanted = 32;
    private static readonly TimeSpan GoodFor = TimeSpan.FromDays(14);
    private readonly HttpClient web = new(handler ?? new HttpClientHandler { UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10), MaxResponseContentBufferSize = MostBytes };
    private readonly HashSet<string> asked = [];

    public static SiteIcons ForThisMachine { get; } = new(AppSettings.BrowserProfileFolder + " icons");

    public static string ReadSiteName(Uri page) => page.IdnHost.StartsWith("www.") ? page.IdnHost[4..] : page.IdnHost;

    private string PathOf(Uri page) => Path.Combine(folder, ReadSiteName(page) + (page.IsDefaultPort ? "" : "_" + page.Port));

    public string? FindIcon(Uri page) => File.Exists(PathOf(page)) ? PathOf(page) : null;

    /// <summary>Whether to ask for one now: there's none, or an old one. True once per run, so a site without one isn't asked on every page.</summary>
    public bool TryClaimFetch(Uri page) => (FindIcon(page) is not { } path || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > GoodFor) && asked.Add(PathOf(page));

    /// <summary>Gets the page's icon, trying the addresses it names and then the usual one. Null when none works.</summary>
    /// <param name="shows">Whether an image can be shown.</param>
    /// <param name="draw">Has the page draw an SVG.</param>
    public async Task<string?> FetchIcon(Uri page, string? named, Func<byte[], bool> shows, Func<Uri, Task<byte[]?>> draw)
    {
        foreach (var address in ListIconAddresses(named, page))
        {
            try
            {
                if ((IsSvg(address, "") ? await draw(address) : await Download(address)) is not { } data || ImageFile.ExtensionOf(data) is null || !shows(data)) continue;
                WholeFile.Write(PathOf(page), data);
                return PathOf(page);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    private async Task<byte[]?> Download(Uri address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");
        using var answer = await web.SendAsync(request);
        return answer.IsSuccessStatusCode ? await answer.Content.ReadAsByteArrayAsync() : null;
    }

    private static bool IsSvg(Uri address, string type) => type.Contains("svg") || address.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase);

    private static string[][] Rows(string? answer)
    {
        try
        {
            if (answer is ['"', ..]) answer = JsonSerializer.Deserialize<string>(answer);
            return string.IsNullOrEmpty(answer) ? [] : JsonSerializer.Deserialize<string[][]>(answer) ?? [];
        }
        catch (JsonException) { return []; }
    }

    /// <summary>The page that answered the script.</summary>
    public static Uri? ReadAnsweringPage(string? named) => Rows(named).FirstOrDefault() is [{ } address] && Uri.TryCreate(address, UriKind.Absolute, out var page) ? page : null;

    /// <summary>Best first: the smallest that's large enough, then the largest. An SVG is drawn at 64.</summary>
    public static IReadOnlyList<Uri> ListIconAddresses(string? named, Uri page)
    {
        static int Size(string sizes) => sizes.Split('x', ' ') is [var first, ..] && int.TryParse(first, out var size) ? size : 16;
        return Rows(named).Where(i => i is [not null, not null, not null] && GameLibrary.IsWebUrl(i[0]))
            .Select(i => (Address: new Uri(i[0]), Type: i[2], Size: Size(i[1])))
            .Select(i => (i.Address, Size: IsSvg(i.Address, i.Type) ? 64 : i.Size))
            .OrderBy(i => i.Size < Wanted).ThenBy(i => i.Size < Wanted ? -i.Size : i.Size)
            .Select(i => i.Address).Append(new Uri(page, "/favicon.ico")).Distinct().Take(4).ToList();
    }
}
