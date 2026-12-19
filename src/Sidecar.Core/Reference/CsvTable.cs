using System.Text;
using Sidecar.Core.IO;

namespace Sidecar.Core.Reference;

/// <summary>
/// A table kept as CSV: its first row is the headings. Every row has as many cells as there are headings.
/// What's written back keeps the file's empty lines and short rows.
/// </summary>
public sealed class CsvTable
{
    private static readonly Encoding Excel = new UTF8Encoding(true);   // the mark is how Excel knows it's UTF-8
    private static readonly Encoding Western = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    /// <param name="EmptyBefore">How many empty lines come before it.</param>
    /// <param name="Width">How many cells the file has for it.</param>
    private sealed record Line(IReadOnlyList<string> Cells, int EmptyBefore, int Width);

    private readonly char separator;
    private readonly TextFormat format;
    private readonly string start;   // a "sep=;" line, which tells Excel the separator
    private readonly IReadOnlyList<Line> lines;   // the headings too
    private readonly int emptyAtEnd;

    private CsvTable(IReadOnlyList<Line> lines, int emptyAtEnd, char separator, TextFormat format, string start = "")
    {
        (this.lines, this.emptyAtEnd, this.separator, this.format, this.start) = (lines, emptyAtEnd, separator, format, start);
        Headings = lines.Count > 0 ? lines[0].Cells : [];
        Rows = lines.Skip(1).Select(l => l.Cells).ToList();
    }

    public IReadOnlyList<string> Headings { get; }
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; }

    public static CsvTable Parse(byte[] data)
    {
        var (text, format) = TextFile.Decode(data);
        // Excel's plain CSV is in the Western code page, which has € and curly quotes where Latin-1 has nothing to show.
        if (Equals(format.Encoding, Encoding.Latin1)) (text, format) = (Western.GetString(data), format with { Encoding = Western });
        var start = text.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && text.Length > 5 && text[5] is '\r' or '\n' ? text[..(text.IndexOf('\n') + 1)] : "";
        text = text[start.Length..];
        var separator = start.Length > 0 ? start[4] : SeparatorOf(text);
        return From(Split(text, separator), separator, format, start);
    }

    /// <summary>
    /// Cells copied from a spreadsheet or a web page: lines with the same number of tabs each, two or more lines.
    /// Null when it's anything else, such as text with a table somewhere in it.
    /// </summary>
    public static CsvTable? FromCopied(string text)
    {
        var records = Split(text.Trim('\r', '\n'), '\t').Records;
        return records.Count < 2 || records[0].Count < 2 || records.Any(r => r.Count != records[0].Count) ? null
            : From((records.Select(r => r.Select(c => c.Trim()).ToList()).ToList(), new int[records.Count + 1]), ',', new TextFormat(Excel, "\r\n"));
    }

    private static CsvTable From((IReadOnlyList<List<string>> Records, IReadOnlyList<int> Empty) read, char separator, TextFormat format, string start = "")
    {
        var width = read.Records.Select(r => r.Count).DefaultIfEmpty(0).Max();
        return new CsvTable(read.Records.Select((r, i) => new Line([.. r, .. Enumerable.Repeat("", width - r.Count)], read.Empty[i], r.Count)).ToList(), read.Empty[^1], separator, format, start);
    }

    public CsvTable WithCell(int row, int column, string text) =>
        With(lines.Select((l, i) => i == row + 1 ? l with { Cells = l.Cells.Select((c, j) => j == column ? text : c).ToList() } : l).ToList());

    /// <summary>Adds an empty row at the end.</summary>
    public CsvTable WithNewRow() => With([.. lines, new Line(Headings.Select(_ => "").ToList(), 0, Headings.Count)]);

    public CsvTable WithoutRow(int row) => With(lines.Where((_, i) => i != row + 1).ToList());

    private CsvTable With(IReadOnlyList<Line> changed) => new(changed, emptyAtEnd, separator, format, start);

    public byte[] ToBytes()
    {
        var text = new StringBuilder(start);
        foreach (var line in lines)
        {
            for (var i = 0; i < line.EmptyBefore; i++) text.Append(format.Newline);
            var filled = line.Cells.Count;
            while (filled > Math.Max(1, line.Width) && line.Cells[filled - 1].Length == 0) filled--;
            text.AppendJoin(separator, line.Cells.Take(filled).Select(c => Quoted(c, filled == 1))).Append(format.Newline);
        }
        for (var i = 0; i < emptyAtEnd; i++) text.Append(format.Newline);
        // The code page can't hold every character; UTF-8 can.
        var encoding = format.Encoding.GetString(format.Encoding.GetBytes(text.ToString())) == text.ToString() ? format.Encoding : Excel;
        return TextFile.Encode(text.ToString(), format with { Encoding = encoding });
    }

    private string Quoted(string cell, bool isAlone)
    {
        // A lone empty cell would read back as no row at all.
        var plain = cell.IndexOfAny([separator, '"', '\r', '\n']) < 0 && (cell.Length > 0 || !isAlone);
        return plain ? cell : $"\"{cell.Replace("\"", "\"\"")}\"";
    }

    /// <summary>Excel writes ";" where "," is the decimal sign. The separator is the one that gives the rows the headings' number of cells.</summary>
    private static char SeparatorOf(string text) => new[] { ',', ';', '\t' }
        .Select(s => (Separator: s, Split(text, s).Records))
        .Where(t => t.Records.Count > 0 && t.Records[0].Count > 1)
        .OrderByDescending(t => t.Records.Count(r => r.Count == t.Records[0].Count) / (double)t.Records.Count)
        .ThenByDescending(t => t.Records[0].Count)
        .Select(t => t.Separator).FirstOrDefault(',');

    /// <summary>Rows of cells, and how many empty lines come before each and after the last. A quote only opens a cell when its closing one ends it; else it's a character like any other.</summary>
    private static (List<List<string>> Records, List<int> Empty) Split(string text, char separator)
    {
        var records = new List<List<string>>();
        var empty = new List<int> { 0 };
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
            if (record.Count > 1 || record[0].Length > 0 || quoted is not null)
            {
                records.Add(record);
                empty.Add(0);
            }
            else empty[^1]++;
            record = [];
            at = end < text.Length && text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;
        }
        if (record.Count > 0)
        {
            records.Add(record);
            empty.Add(0);
        }
        return (records, empty);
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
