using System.Text;
using Sidecar.Core.IO;

namespace Sidecar.Core.Reference;

/// <summary>A table kept as CSV: its first row is the headings. Every row has as many cells as there are headings.</summary>
public sealed class CsvTable
{
    private static readonly Encoding Excel = new UTF8Encoding(true);   // the mark is how Excel knows it's UTF-8
    private static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private readonly char separator;
    private readonly TextFormat format;

    private CsvTable(IReadOnlyList<string> headings, IReadOnlyList<IReadOnlyList<string>> rows, char separator, TextFormat format) =>
        (Headings, Rows, this.separator, this.format) = (headings, rows, separator, format);

    public IReadOnlyList<string> Headings { get; }
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    public static CsvTable Parse(byte[] data)
    {
        var (text, format) = TextFile.Decode(data);
        // Excel's plain CSV is in the Western code page, which has € and curly quotes where Latin-1 has nothing to show.
        if (Equals(format.Encoding, Encoding.Latin1)) (text, format) = (Western.GetString(data), format with { Encoding = Western });
        var separator = SeparatorOf(text);
        return From(Split(text, separator), separator, format);
    }

    /// <summary>
    /// Cells copied from a spreadsheet or a web page: lines with the same number of tabs each, two or more lines.
    /// Null when it's anything else, such as text with a table somewhere in it.
    /// </summary>
    public static CsvTable? FromCopied(string text)
    {
        var records = Split(text.Trim('\r', '\n'), '\t');
        return records.Count < 2 || records[0].Count < 2 || records.Any(r => r.Count != records[0].Count) ? null
            : From(records.Select(r => r.Select(c => c.Trim()).ToList()).ToList(), ',', new TextFormat(Excel, "\r\n"));
    }

    private static CsvTable From(List<List<string>> records, char separator, TextFormat format)
    {
        var width = records.Count == 0 ? 0 : records.Max(r => r.Count);
        var even = records.Select(r => (IReadOnlyList<string>)[.. r, .. Enumerable.Repeat("", width - r.Count)]).ToList();
        return new CsvTable(even.FirstOrDefault() ?? [], even.Skip(1).ToList(), separator, format);
    }

    public CsvTable WithCell(int row, int column, string text) =>
        With(Rows.Select((r, i) => i == row ? r.Select((c, j) => j == column ? text : c).ToList() : r).ToList());

    /// <summary>Adds an empty row at the end.</summary>
    public CsvTable WithNewRow() => With([.. Rows, Headings.Select(_ => "").ToList()]);

    public CsvTable WithoutRow(int row) => With(Rows.Where((_, i) => i != row).ToList());

    private CsvTable With(IReadOnlyList<IReadOnlyList<string>> rows) => new(Headings, rows, separator, format);

    public byte[] ToBytes()
    {
        var text = new StringBuilder();
        foreach (var row in Rows.Prepend(Headings)) text.AppendJoin(separator, row.Select(Quoted)).Append(format.Newline);
        // The code page can't hold every character; UTF-8 can.
        var encoding = format.Encoding.GetString(format.Encoding.GetBytes(text.ToString())) == text.ToString() ? format.Encoding : Excel;
        return TextFile.Encode(text.ToString(), format with { Encoding = encoding });
    }

    private string Quoted(string cell, int column)
    {
        // A lone empty cell would read back as no row at all.
        var plain = cell.IndexOfAny([separator, '"', '\r', '\n']) < 0 && (cell.Length > 0 || Headings.Count > 1);
        return plain ? cell : $"\"{cell.Replace("\"", "\"\"")}\"";
    }

    /// <summary>Excel writes ";" where "," is the decimal sign. The separator is the one that gives the rows the headings' number of cells.</summary>
    private static char SeparatorOf(string text) => new[] { ',', ';', '\t' }
        .Select(s => (Separator: s, Records: Split(text, s)))
        .Where(t => t.Records.Count > 0 && t.Records[0].Count > 1)
        .OrderByDescending(t => t.Records.Count(r => r.Count == t.Records[0].Count) / (double)t.Records.Count)
        .ThenByDescending(t => t.Records[0].Count)
        .Select(t => t.Separator).FirstOrDefault(',');

    /// <summary>Rows of cells, without empty lines. A quote only opens a cell when its closing one ends it; else it's a character like any other.</summary>
    private static List<List<string>> Split(string text, char separator)
    {
        var records = new List<List<string>>();
        var record = new List<string>();
        for (var at = 0; at < text.Length;)
        {
            var quoted = text[at] == '"' ? QuotedCell(text, at, separator) : null;
            var end = quoted?.End ?? at;
            if (quoted is null) while (end < text.Length && text[end] != separator && text[end] is not '\r' and not '\n') end++;
            record.Add(quoted?.Cell ?? text[at..end]);
            if (end < text.Length && text[end] == separator)
            {
                at = end + 1;
                if (at == text.Length) record.Add("");   // ends in a separator, so with an empty cell
                continue;
            }
            if (record.Count > 1 || record[0].Length > 0 || quoted is not null) records.Add(record);
            record = [];
            at = end < text.Length && text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
        }
        if (record.Count > 0) records.Add(record);
        return records;
    }

    private static (string Cell, int End)? QuotedCell(string text, int start, char separator)
    {
        for (var i = start + 1; i < text.Length; i++)
        {
            if (text[i] != '"') continue;
            if (i + 1 < text.Length && text[i + 1] == '"') { i++; continue; }
            return i + 1 == text.Length || text[i + 1] == separator || text[i + 1] is '\r' or '\n' ? (text[(start + 1)..i].Replace("\"\"", "\""), i + 1) : null;
        }
        return null;
    }
}
