using System.Text.RegularExpressions;

namespace Sidecar.Core.Lists;

public static partial class Names
{
    /// <summary>How names are compared everywhere: ignoring case and extra spaces.</summary>
    public static string Key(string name) => Spaces().Replace(name.Trim(), " ").ToUpperInvariant();

    /// <summary>One line of text: page titles can hold line breaks and stranger things.</summary>
    public static string Clean(string name) => Breaks().Replace(name, " ").Trim();

    public static bool Same(string a, string b) => Key(a) == Key(b);

    /// <summary>The order for anything that's picked from: by name.</summary>
    public static List<T> InOrder<T>(IEnumerable<T> things, Func<T, string> name) => things.OrderBy(name, StringComparer.CurrentCultureIgnoreCase).ToList();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\p{Cc}\p{Zl}\p{Zp}]+")]
    private static partial Regex Breaks();
}
