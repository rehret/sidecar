using Sidecar.Core.IO;
using Sidecar.Core.Lists;
using Sidecar.Core.Lists.Goals;
using Sidecar.Core.Reference;

namespace Sidecar.Core.Notes;

/// <summary>Everything in a game that a note can link to, and what each link means.</summary>
public sealed class NoteTargets
{
    /// <summary>Before a name, these say what kind it is, for when a note or card has the same name.</summary>
    private static readonly (string Text, NoteTargetKind Kind)[] Prefixes = [("reference/", NoteTargetKind.Card), ("goals/", NoteTargetKind.Goal)];

    private readonly Dictionary<(NoteTargetKind, string), NoteTarget> byName = [];
    private readonly Dictionary<string, NoteMatch?> resolved = [];   // most links are there many times

    public NoteTargets(IEnumerable<NoteTarget> all)
    {
        All = all.OrderBy(t => t.Kind).ToList();
        foreach (var target in All) byName.TryAdd((target.Kind, Key(target.Name)), target);
    }

    public IReadOnlyList<NoteTarget> All { get; }

    public static NoteTargets Of(IEnumerable<string> notes, IEnumerable<ReferenceItem> cards, IEnumerable<GoalListDefinition> lists) =>
        new([.. notes.Select(Of), .. cards.Select(Of), .. lists.SelectMany(l => l.Goals.Select(e => Of(l, e)))]);

    public static NoteTarget Of(string note) => new(NoteTargetKind.Note, NoteFiles.Title(note), note);
    public static NoteTarget Of(ReferenceItem card) => new(NoteTargetKind.Card, card.Name, card.File ?? card.Url ?? "");
    public static NoteTarget Of(GoalListDefinition list, GoalDefinition goal) => new(NoteTargetKind.Goal, goal.Title, list.File);

    /// <summary>What a link's text means, or null when there's nothing by that name.</summary>
    public NoteMatch? Resolve(string text)
    {
        if (!resolved.TryGetValue(text, out var match)) resolved[text] = match = Find(text);
        return match;
    }

    private NoteMatch? Find(string text)
    {
        if (Named(text) is { } whole) return new NoteMatch(whole, null, text.Length);
        for (var at = text.LastIndexOf('#'); at > 0; at = text.LastIndexOf('#', at - 1))
            if (Named(text[..at]) is { } target) return new NoteMatch(target, text[(at + 1)..].Trim(), text[..at].TrimEnd().Length);
        return null;
    }

    private NoteTarget? Named(string name)
    {
        // A note is called what Windows allows, which can differ from what was typed.
        var found = Get(NoteTargetKind.Note, name) ?? Get(NoteTargetKind.Note, FileNames.FromTitle(name)) ?? Get(NoteTargetKind.Card, name) ?? Get(NoteTargetKind.Goal, name);
        if (found is not null) return found;
        foreach (var (prefix, kind) in Prefixes)
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return Get(kind, name[prefix.Length..]);
        return null;
    }

    public NoteTarget? Get(NoteTargetKind kind, string name) => byName.GetValueOrDefault((kind, Key(name)));

    /// <summary>What a link asks for by kind, such as "goals/Name", and the name. Null when it doesn't say.</summary>
    public static (NoteTargetKind Kind, string Name)? Asked(string text) =>
        Prefixes.Where(p => text.StartsWith(p.Text, StringComparison.OrdinalIgnoreCase)).Select(p => ((NoteTargetKind, string)?)(p.Kind, text[p.Text.Length..])).FirstOrDefault();

    /// <summary>What to write between the brackets to link to something.</summary>
    public string TextFor(NoteTarget target)
    {
        var name = Safe(target.Name);
        return Resolve(name) is { Heading: null } match && match.Target == target ? name : Prefixes.FirstOrDefault(p => p.Kind == target.Kind).Text + name;
    }

    private static string Key(string name) => Names.Key(Safe(name));

    /// <summary>A name without what would end the link.</summary>
    internal static string Safe(string name) => string.Join(' ', name.Split(['[', ']', '|', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries));
}
