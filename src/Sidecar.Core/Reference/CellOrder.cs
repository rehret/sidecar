using System.Globalization;
using System.Text.RegularExpressions;

namespace Sidecar.Core.Reference;

/// <summary>How a table's column sorts: numbers by size, also as "2.5%", "x1.4", "1,200 gold" or "10k", then words; empty cells always last.</summary>
public static partial class CellOrder
{
    public static IEnumerable<T> Sort<T>(IEnumerable<T> rows, Func<T, string> cell, bool descending)
    {
        var keyed = rows.Select(r => (Row: r, Text: cell(r).Trim(), Number: NumberIn(cell(r)))).ToList();
        var filled = keyed.Where(k => k.Text.Length > 0);
        var sorted = descending
            ? filled.OrderBy(k => k.Number is not null).ThenByDescending(k => k.Number).ThenByDescending(k => k.Text, StringComparer.CurrentCultureIgnoreCase)
            : filled.OrderBy(k => k.Number is null).ThenBy(k => k.Number).ThenBy(k => k.Text, StringComparer.CurrentCultureIgnoreCase);
        return sorted.Concat(keyed.Where(k => k.Text.Length == 0)).Select(k => k.Row);
    }

    public static double? NumberIn(string cell)
    {
        if (Amount().Match(cell.Trim()) is not { Success: true } match) return null;
        var digits = string.Concat(match.Groups["number"].Value.Where(c => !char.IsWhiteSpace(c)));
        // "1,200" is a thousand; "2,5" is two and a half.
        digits = Thousands().IsMatch(digits) ? digits.Replace(",", "") : digits.Replace(',', '.');
        if (!double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)) return null;
        var times = match.Groups["unit"].Value.ToLowerInvariant() switch { "k" => 1e3, "m" => 1e6, "b" => 1e9, _ => 1 };
        return (match.Groups["sign"].Value == "-" ? -number : number) * times;
    }

    [GeneratedRegex(@"^~?\s*(?<sign>[-+])?[$€£]?\s*[x×]?\s*(?<sign>[-+])?(?<number>\d{1,3}(\s\d{3})+(\.\d+)?|\d[\d,]*(\.\d+)?)\s*([%x×$€£]|(?<unit>\p{L}+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+(\.\d+)?$")]
    private static partial Regex Thousands();
}
