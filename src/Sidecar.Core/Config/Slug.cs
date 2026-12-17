using System.Text;

namespace Sidecar.Core.Config;

/// <summary>Turns a game name into its folder name: "Elden Ring" becomes "elden-ring".</summary>
public static class Slug
{
    public static string FromName(string name)
    {
        var sb = new StringBuilder();
        foreach (var c in name.Normalize(NormalizationForm.FormD))
        {
            if (char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            if (char.IsAsciiLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }
        var slug = sb.ToString().Trim('-');
        return slug.Length == 0 ? "game" : slug;
    }

    /// <summary>The slug, or the slug with -2, -3... appended when taken. ignore is a folder name that doesn't count as taken (the game being renamed).</summary>
    public static string Unique(string name, Func<string, bool> exists, string? ignore = null)
    {
        var slug = FromName(name);
        if (string.Equals(slug, ignore, StringComparison.OrdinalIgnoreCase) || !exists(slug)) return slug;
        for (var n = 2; ; n++)
        {
            var candidate = $"{slug}-{n}";
            if (string.Equals(candidate, ignore, StringComparison.OrdinalIgnoreCase) || !exists(candidate)) return candidate;
        }
    }
}
