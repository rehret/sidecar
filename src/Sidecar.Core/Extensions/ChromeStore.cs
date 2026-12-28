using System.Security.Cryptography;
using System.Xml.Linq;

namespace Sidecar.Core.Extensions;

/// <summary>
/// The Chrome Web Store, through the address Chromium's updater uses. Google doesn't document it, so it can stop working.
/// </summary>
/// <param name="browserVersion">The browser's version, such as 159.0.4402.78. The store offers only what that version runs, and nothing below an extension's minimum.</param>
public sealed class ChromeStore(HttpClient http, string browserVersion) : IExtensionStore
{
    private const string Address = "https://clients2.google.com/service/update2/crx";

    public async Task<StoreRelease?> FindNewerAsync(string id, string? version)
    {
        var asked = $"{Address}?response=updatecheck&prodversion={browserVersion}&acceptformat=crx3&x={Uri.EscapeDataString($"id={id}&v={version ?? "0.0.0.0"}&uc")}";
        return ReadAnswer(await http.GetStringAsync(asked), id);
    }

    /// <summary>What the store answered: the release it offers, or null for "noupdate".</summary>
    /// <exception cref="InvalidDataException">The store doesn't know the extension, or the answer can't be read.</exception>
    public static StoreRelease? ReadAnswer(string answer, string id)
    {
        XElement root;
        try { root = XElement.Parse(answer); }
        catch (System.Xml.XmlException e) { throw new InvalidDataException($"The store's answer can't be read: {e.Message}"); }
        var app = root.Elements().FirstOrDefault(e => e.Name.LocalName == "app" && (string?)e.Attribute("appid") == id)
            ?? throw new InvalidDataException("The store didn't answer about this extension.");
        if ((string?)app.Attribute("status") is { } status && status != "ok")
            throw new InvalidDataException($"The store doesn't offer this extension ({status}).");
        var check = app.Elements().FirstOrDefault(e => e.Name.LocalName == "updatecheck")
            ?? throw new InvalidDataException("The store's answer has no version in it.");
        var checkStatus = (string?)check.Attribute("status");
        // For an extension not added yet, this is also the answer when this browser is older than it needs.
        if (checkStatus == "noupdate") return null;
        if (checkStatus != "ok") throw new InvalidDataException($"The store doesn't offer this extension ({checkStatus}).");
        var codebase = (string?)check.Attribute("codebase") ?? throw new InvalidDataException("The store's answer has no download address.");
        var offered = (string?)check.Attribute("version") ?? throw new InvalidDataException("The store's answer has no version.");
        return new StoreRelease(offered, codebase, (string?)check.Attribute("hash_sha256"));
    }

    public async Task<byte[]> DownloadAsync(StoreRelease release)
    {
        var package = await http.GetByteArrayAsync(release.Address);
        if (release.Sha256 is { } wanted && !Convert.ToHexString(SHA256.HashData(package)).Equals(wanted, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("The downloaded package isn't the one the store described.");
        return package;
    }
}
