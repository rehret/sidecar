using System.Text.RegularExpressions;

namespace Sidecar.Core.Extensions;

/// <summary>A Chrome Web Store page's address, such as https://chromewebstore.google.com/detail/ublock-origin-lite/ddkjiahejlhfcafbddmgiahcphecmpfh.</summary>
public static partial class StoreLink
{
    /// <summary>The extension's id in a store address, or a bare id. Null when there's none.</summary>
    public static string? ReadId(string text)
    {
        text = text.Trim();
        if (Id().IsMatch(text)) return text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var address)) return null;
        var isStore = address.Host.Equals("chromewebstore.google.com", StringComparison.OrdinalIgnoreCase)
            || address.Host.Equals("chrome.google.com", StringComparison.OrdinalIgnoreCase) && address.AbsolutePath.StartsWith("/webstore/", StringComparison.OrdinalIgnoreCase);
        if (!isStore) return null;
        return address.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(Id().IsMatch);
    }

    /// <summary>The extension's page in the store. The store adds the extension's name to the address itself.</summary>
    public static Uri AddressOf(string id) => new($"https://chromewebstore.google.com/detail/{id}");

    // Extension ids are 32 letters from a to p.
    [GeneratedRegex("^[a-p]{32}$")]
    private static partial Regex Id();
}
