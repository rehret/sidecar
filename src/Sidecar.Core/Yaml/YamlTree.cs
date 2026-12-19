using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Sidecar.Core.Yaml;

/// <summary>
/// A YAML document as a tree of nodes with character offsets into the source text.
/// Built from parser events because YamlDotNet's representation model leaves a
/// collection's end equal to its start.
/// </summary>
internal sealed class YamlTree
{
    public YamlNodeInfo? Root { get; private init; }

    public static YamlTree Parse(string text) => YamlFile.Read(() => ParseText(text));

    private static YamlTree ParseText(string text)
    {
        var parser = new Parser(new StringReader(text));
        parser.Consume<StreamStart>();
        if (parser.Accept<StreamEnd>(out _)) return new YamlTree();
        parser.Consume<DocumentStart>();
        var root = ReadNode(parser, text);
        parser.Consume<DocumentEnd>();
        if (!parser.Accept<StreamEnd>(out _))
            throw new YamlPatchException("The file holds more than one YAML document.");
        return new YamlTree { Root = root };
    }

    /// <summary>A "|" or ">" block is reported as running into the next line; end it with its own last line instead.</summary>
    private static int ScalarEnd(Scalar s, string text)
    {
        var end = (int)s.End.Index;
        if (s.Style is ScalarStyle.Literal or ScalarStyle.Folded)
            while (end > s.Start.Index && text[end - 1] is ' ' or '\r' or '\n') end--;
        return end;
    }

    private static YamlNodeInfo ReadNode(IParser parser, string text)
    {
        var ev = parser.Current ?? throw new YamlPatchException("Unexpected end of YAML.");
        parser.MoveNext();
        switch (ev)
        {
            case Scalar s:
                return new YamlNodeInfo(YamlNodeKind.Scalar, (int)s.Start.Index, ScalarEnd(s, text), IsFlow: false)
                {
                    Value = s.Value,
                    IsPlainEmpty = s.Style == ScalarStyle.Plain && s.Value.Length == 0,
                };
            case SequenceStart ss:
            {
                var items = new List<YamlNodeInfo>();
                SequenceEnd? end;
                while (!parser.TryConsume<SequenceEnd>(out end))
                    items.Add(ReadNode(parser, text));
                var flow = ss.Style == SequenceStyle.Flow;
                // A flow sequence ends after its "]" (the end event sits on the bracket); a block one ends where its last item does.
                var endIndex = flow ? (int)end!.Start.Index + 1 : items.Count > 0 ? items.Max(i => i.End) : (int)ss.Start.Index;
                return new YamlNodeInfo(YamlNodeKind.Sequence, (int)ss.Start.Index, endIndex, flow) { Items = items };
            }
            case MappingStart ms:
            {
                var entries = new List<(YamlNodeInfo Key, YamlNodeInfo Value)>();
                MappingEnd? end;
                while (!parser.TryConsume<MappingEnd>(out end))
                {
                    var key = ReadNode(parser, text);
                    var value = ReadNode(parser, text);
                    entries.Add((key, value));
                }
                var flow = ms.Style == MappingStyle.Flow;
                var endIndex = flow ? (int)end!.Start.Index + 1 : entries.Count > 0 ? entries.Max(e => Math.Max(e.Key.End, e.Value.End)) : (int)ms.Start.Index;
                return new YamlNodeInfo(YamlNodeKind.Mapping, (int)ms.Start.Index, endIndex, flow) { Entries = entries };
            }
            case AnchorAlias:
                throw new YamlPatchException("Sidecar can't edit files that use YAML aliases (*name).");
            default:
                throw new YamlPatchException($"Unexpected YAML event {ev.GetType().Name}.");
        }
    }
}

internal enum YamlNodeKind { Scalar, Sequence, Mapping }

/// <summary>Start and End are character offsets; End is exclusive.</summary>
internal sealed record YamlNodeInfo(YamlNodeKind Kind, int Start, int End, bool IsFlow)
{
    public string? Value { get; init; }
    public bool IsPlainEmpty { get; init; }
    public IReadOnlyList<YamlNodeInfo> Items { get; init; } = [];
    public IReadOnlyList<(YamlNodeInfo Key, YamlNodeInfo Value)> Entries { get; init; } = [];

    public int FindKey(string key)
    {
        for (var i = 0; i < Entries.Count; i++)
            if (Entries[i].Key.Kind == YamlNodeKind.Scalar && Entries[i].Key.Value == key) return i;
        return -1;
    }
}

/// <summary>An edit Sidecar can't make without risking the user's text.</summary>
public sealed class YamlPatchException(string message) : Exception(message);
