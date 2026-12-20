using System.Text.RegularExpressions;
using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Sidecar.Core.IO;
using Sidecar.Core.Lists;

namespace Sidecar.Core.Notes;

/// <summary>The links and headings in a note. What's in code isn't either.</summary>
public sealed partial class NoteContents
{
    // Only which parts are code, and which lines are headings, has to come from it.
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder().UsePreciseSourceLocation().Build();

    private readonly string[] lines;

    private NoteContents(string path, string text)
    {
        Path = path;
        lines = text.Split('\n');
        var (links, headings) = (new List<NoteLink>(), new List<NoteHeading>());
        (Links, Headings) = (links, headings);
        MarkdownDocument parsed;
        try { parsed = Markdown.Parse(text, Pipeline); }
        catch (ArgumentException) { return; }   // nested deeper than the parser goes: not a text anyone wrote

        headings.AddRange(parsed.Descendants<HeadingBlock>().Where(h => h.Line < lines.Length).Select(h => new NoteHeading(h.IsSetext ? lines[h.Line].Trim() : ClosingMarks().Replace(LineMarks().Replace(lines[h.Line], ""), "").Trim(), h.Line)).Where(h => h.Text.Length > 0));
        var code = parsed.Descendants<CodeBlock>().Select(c => c.Span).Concat(parsed.Descendants<CodeInline>().Select(c => c.Span)).OrderBy(s => s.Start).ToList();
        var (line, start, next) = (0, 0, 0);
        foreach (Match link in Link().Matches(text))
        {
            while (next < code.Count && code[next].End < link.Index) next++;
            if (next < code.Count && code[next].Start <= link.Index) continue;
            while (start + lines[line].Length < link.Index) start += lines[line++].Length + 1;
            var name = link.Groups[1].Value.Split('|')[0];
            if (name.Trim().Length > 0) links.Add(new NoteLink(name.Trim(), link.Groups[1].Index + name.Length - name.TrimStart().Length, line));
        }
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

    [GeneratedRegex(@"\s#+\s*$")]
    private static partial Regex ClosingMarks();

    [GeneratedRegex(@"^\s*(?:>\s?)*(?:[-*+]\s+(?:\[[ xX]\]\s+)?|\d+[.)]\s+)?(?:#{1,6}\s+)?")]
    private static partial Regex LineMarks();

    [GeneratedRegex(@"\[\[([^\[\]\r\n]+)\]\]")]
    private static partial Regex Link();
}
