using System.Text.RegularExpressions;

namespace Sidecar.Core.Lists;

public static partial class Names
{
    /// <summary>How names are compared everywhere: ignoring case and extra spaces.</summary>
    public static string Key(string name) => Spaces().Replace(name.Trim(), " ").ToUpperInvariant();

    public static bool Same(string a, string b) => Key(a) == Key(b);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
