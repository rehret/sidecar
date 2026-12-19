using System.Globalization;
using System.Text.RegularExpressions;

namespace Sidecar.Core.Reference;

/// <summary>How a table's column sorts: numbers by size, also as "2.5%", "x1.4" or "1,200 gold", then words; empty cells always last.</summary>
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
        var digits = match.Groups["number"].Value;
        // "1,200" is a thousand; "2,5" is two and a half.
        digits = Thousands().IsMatch(digits) ? digits.Replace(",", "") : digits.Replace(',', '.');
        return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
    }

    [GeneratedRegex(@"^[~$€£]?\s*[x×]?\s*(?<number>[-+]?\d[\d,]*(\.\d+)?)\s*([%x×$€£]|\p{L}+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

    [GeneratedRegex(@"^[-+]?\d{1,3}(,\d{3})+(\.\d+)?$")]
    private static partial Regex Thousands();
}
