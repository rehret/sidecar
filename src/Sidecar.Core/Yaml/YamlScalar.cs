using System.Globalization;
using System.Text;

namespace Sidecar.Core.Yaml;

/// <summary>Renders values as YAML text, plain when that reads back as the same string, quoted otherwise.</summary>
public static class YamlScalar
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "true", "false", "yes", "no", "on", "off", "y", "n", "null", "~",
    };

    public static string Render(object? value) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        int or long => Convert.ToString(value, CultureInfo.InvariantCulture)!,
        string s => RenderString(s),
        IEnumerable<string> list => "[" + string.Join(", ", list.Select(DoubleQuoted)) + "]",
        _ => throw new ArgumentException($"Can't render {value.GetType().Name} as YAML."),
    };

    public static string RenderString(string s)
    {
        if (IsPlainSafe(s)) return s;
        if (s.Any(c => c == '\n' || c == '\r' || c == '\t' || char.IsControl(c))) return DoubleQuoted(s);
        return "'" + s.Replace("'", "''") + "'";
    }

    public static string DoubleQuoted(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s)
        {
            switch (c)
            {
                case '"': sb.Append("\\\""); break;
                case '\\': sb.Append("\\\\"); break;
                case '\n': sb.Append("\\n"); break;
                case '\r': sb.Append("\\r"); break;
                case '\t': sb.Append("\\t"); break;
                default:
                    if (char.IsControl(c)) sb.Append($"\\u{(int)c:x4}");
                    else sb.Append(c);
                    break;
            }
        }
        return sb.Append('"').ToString();
    }

    private static bool IsPlainSafe(string s)
    {
        if (s.Length == 0 || s != s.Trim()) return false;
        if ("-?:,[]{}#&*!|>'\"%@`".Contains(s[0])) return false;
        if (s.Contains(": ") || s.Contains(" #") || s.EndsWith(':')) return false;
        if (s.Any(c => char.IsControl(c))) return false;
        if (Reserved.Contains(s)) return false;
        if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) return false;
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) || s.StartsWith("0o", StringComparison.OrdinalIgnoreCase)) return false;
        if (s is ".inf" or "-.inf" or ".nan" or ".Inf" or ".NaN") return false;
        return true;
    }
}
