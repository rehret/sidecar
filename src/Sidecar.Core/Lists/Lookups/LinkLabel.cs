using System.Text.RegularExpressions;

namespace Sidecar.Core.Lists.Lookups;

/// <summary>Short names for links, whose titles are often a page's whole title.</summary>
public static partial class LinkLabel
{
    /// <summary>"Marathon Perimeter Map (POIs, Loot) | Site" for the game Marathon is "Perimeter Map".</summary>
    public static string Short(string label, string game)
    {
        if (Uri.TryCreate(label, UriKind.Absolute, out var url) && url.Host.Length > 0) return url.Host.StartsWith("www.") ? url.Host[4..] : url.Host;
        var parts = label.Split(" | ", StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var part = parts.FirstOrDefault(p => !p.Equals(game, StringComparison.OrdinalIgnoreCase)) ?? label;
        var text = TrailingBrackets().Replace(part, "");
        if (game.Length > 0 && text.Length > game.Length && text.StartsWith(game, StringComparison.OrdinalIgnoreCase) && !char.IsLetterOrDigit(text[game.Length]) && text[game.Length] is not ('\'' or '’'))
            text = text[game.Length..].TrimStart(' ', ':', '-', '–', '—').Trim();
        return text.Length < 3 ? part : text;
    }

    [GeneratedRegex(@"\s*\([^()]*\)\s*$")]
    private static partial Regex TrailingBrackets();
}
