namespace Sidecar.Core.Reference;

/// <summary>An address that goes to a piece of text on a page, the way browsers write it.</summary>
public static class TextFragment
{
    private const string Mark = ":~:text=";
    private const int Longest = 120, Words = 5;

    public static string For(string url, string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return url;
        // A long text, or one over several lines, is named by how it starts and ends.
        var whole = words.Length <= 2 * Words || text.Length <= Longest && !text.Trim().Contains('\n');
        var found = whole ? Escape(words) : $"{Escape(words.Take(Words))},{Escape(words.TakeLast(Words))}";
        var at = url.IndexOf(":~:", StringComparison.Ordinal);
        if (at >= 0) url = url[..at];
        return url + (url.Contains('#') ? "" : "#") + Mark + found;
    }

    /// <summary>A dash at either end means something else there, and Uri doesn't keep one escaped.</summary>
    private static string Escape(IEnumerable<string> words) => Uri.EscapeDataString(string.Join(' ', words).Trim('-', ' '));
}
