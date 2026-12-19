using System.Globalization;
using System.Text;

namespace Sidecar.Core.Config;

/// <summary>An address that finds the page for a name, such as a wiki's search.</summary>
public sealed class LookupConfig
{
    public const string Place = "{name}";

    /// <summary>Other places for a name, each written the way the site writes "some name" in its addresses.</summary>
    private static readonly (string Place, char Between, bool KeepsCase)[] Written =
        [("{some_name}", '_', false), ("{some-name}", '-', false), ("{Some_Name}", '_', true), ("{Some-Name}", '-', true)];

    /// <summary>The other places, to show.</summary>
    public const string Others = "{some_name}, {some-name}, {Some_Name} and {Some-Name}";

    internal const string Wanted = $"the address has to start with http:// or https://, with {Place} where the name goes, or one of " + Others + ".";

    public string Name { get; set; } = "";
    public string Url { get; set; } = "";

    /// <summary>Whether an address is at this site.</summary>
    public bool IsAt(string url) => Uri.TryCreate(url, UriKind.Absolute, out var at) && Uri.TryCreate(Sample(Url), UriKind.Absolute, out var here)
        && string.Equals(HostOf(at), HostOf(here), StringComparison.OrdinalIgnoreCase);

    private static string HostOf(Uri address) => address.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? address.Host[4..] : address.Host;

    public static bool IsUsable(string url) => PlacesIn(url) is [var at] && Sample(url) is var sample && GameLibrary.IsWebUrl(sample)
        && new Uri(sample).Host.Length > 0 && at >= url.IndexOf("://", StringComparison.Ordinal) + 3;

    private static List<int> PlacesIn(string url)
    {
        var found = new List<int>();
        foreach (var place in Written.Select(w => w.Place).Prepend(Place))
            for (var at = url.IndexOf(place, StringComparison.Ordinal); at >= 0; at = url.IndexOf(place, at + 1, StringComparison.Ordinal)) found.Add(at);
        return found;
    }

    /// <summary>An address with a name in it.</summary>
    public static string For(string url, string name)
    {
        url = url.Replace(Place, Uri.EscapeDataString(name));
        foreach (var (place, between, keepsCase) in Written)
            if (url.Contains(place, StringComparison.Ordinal)) url = url.Replace(place, Write(name, between, keepsCase));
        return url;
    }

    /// <summary>The address as one that can be read for its site.</summary>
    public static string Sample(string url) => For(url, "x");

    /// <summary>The ways a site can write a name, the likeliest first, each with the place that stands for it.</summary>
    internal static IEnumerable<(string Place, string Text, StringComparison Match)> Ways(string name) =>
        Written.Select(w => (w.Place, Write(name, w.Between, w.KeepsCase), w.KeepsCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));

    /// <summary>Whether a name is more than one word, which shows how a site joins them.</summary>
    internal static bool HasSeveralWords(string name) => name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length > 1;

    private static string Write(string name, char between, bool keepsCase)
    {
        if (keepsCase) return Uri.EscapeDataString(string.Join(between, name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)));
        var text = new StringBuilder();
        foreach (var c in name.Replace("&", " and ").Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetterOrDigit(c)) text.Append(char.ToLowerInvariant(c));
            // An apostrophe is inside a word, and accents go; anything else is between two.
            else if (c is not ('\'' or '’' or '.') && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && text.Length > 0 && text[^1] != between) text.Append(between);
        }
        return Uri.EscapeDataString(text.ToString().TrimEnd(between));
    }
}
