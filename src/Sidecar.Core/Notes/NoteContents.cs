using System.Text.RegularExpressions;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;

namespace Sidecar.Core.Notes;

/// <summary>The links and headings in a note. What's in code isn't either.</summary>
public sealed partial class NoteContents
{
    private readonly string[] lines;

    private NoteContents(string path, string text)
    {
        Path = path;
        lines = text.Split('\n');
        var (links, headings) = (new List<NoteLink>(), new List<NoteHeading>());
        string? fence = null;
        var start = 0;
        for (var i = 0; i < lines.Length; start += lines[i++].Length + 1)
        {
            var line = lines[i];
            if (Fence().Match(line) is { Success: true } mark && (fence is null || mark.Groups[1].Value.StartsWith(fence) && mark.Groups[2].Value.Trim().Length == 0))
            {
                fence = fence is null ? mark.Groups[1].Value : null;
                continue;
            }
            if (fence is not null) continue;
            if (Heading().Match(line) is { Success: true } heading) headings.Add(new NoteHeading(heading.Groups[1].Value, i));
            var code = Code().Matches(line);
            foreach (Match link in Link().Matches(line))
            {
                if (code.Any(c => c.Index <= link.Index && c.Index + c.Length >= link.Index + link.Length)) continue;
                var name = link.Groups[1].Value.Split('|')[0];
                if (name.Trim().Length > 0) links.Add(new NoteLink(name.Trim(), start + link.Groups[1].Index + name.Length - name.TrimStart().Length, i));
            }
        }
        (Links, Headings) = (links, headings);
    }

    public string Path { get; }
    public string Title => NoteFiles.Title(Path);
    public IReadOnlyList<NoteLink> Links { get; }
    public IReadOnlyList<NoteHeading> Headings { get; }

    /// <summary>What a line says, without its marks and brackets.</summary>
    public string LineAt(int line) => Link().Replace(LineMarks().Replace(lines[line], ""), m => m.Groups[1].Value.Split('|') is var parts && parts.Length > 1 && parts[^1].Trim().Length > 0 ? parts[^1].Trim() : parts[0].Trim()).Trim();

    /// <summary>The line of a heading, or null when it isn't there.</summary>
    public int? LineOf(string heading) => Headings.FirstOrDefault(h => Names.Same(NoteTargets.Safe(h.Text), NoteTargets.Safe(heading)))?.Line;

    public static NoteContents Of(string path, string text) => new(path, text);
    public static NoteContents Read(string path) => new(path, TextFile.Read(path).Text);

    [GeneratedRegex(@"^ {0,3}(`{3,}|~{3,})(.*)$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^ {0,3}#{1,6}\s+(.*?)(?:\s+#+)?\s*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"(?<!`)(`+)(?!`).+?(?<!`)\1(?!`)")]
    private static partial Regex Code();

    [GeneratedRegex(@"^\s*(?:>\s?)*(?:[-*+]\s+(?:\[[ xX]\]\s+)?|\d+[.)]\s+)?(?:#{1,6}\s+)?")]
    private static partial Regex LineMarks();

    [GeneratedRegex(@"\[\[([^\[\]\r\n]+)\]\]")]
    private static partial Regex Link();
}
