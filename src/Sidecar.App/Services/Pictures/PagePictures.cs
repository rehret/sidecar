using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Sidecar.Core.Config;
using Sidecar.Core.IO;

namespace Sidecar.App.Services.Pictures;

/// <summary>
/// Pictures for web page cards, kept on this computer. One is only taken while the card's own page is open in
/// Sidecar, from what the page shows or names, so no site hears from Sidecar that wasn't opened.
/// </summary>
public sealed class PagePictures(string folder, HttpMessageHandler? handler = null)
{
    /// <summary>What <see cref="PageLayoutScript.Script"/> answers about a page. The property names are the script's.</summary>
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

    /// <summary>The most a picture download may be, in bytes.</summary>
    internal const int LargestDownload = 10_000_000;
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
    /// <param name="answered">What <see cref="PageLayoutScript.Script"/> answered.</param>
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
                if (sharing.Count == 0) declaredPicture = await Task.Run(() => CardPicture.Cut(fetched, null, 0));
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
        if (layout.Best is [_, _, _, _] best && CardPicture.Cut(snapshot, best, layout.Width) is { } standsOut) return standsOut;
        if (layout.Part is [_, _, _, _] part && CardPicture.Cut(snapshot, part, layout.Width) is { } heading) return heading;
        return CardPicture.Cut(snapshot, null, layout.Width);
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
}
