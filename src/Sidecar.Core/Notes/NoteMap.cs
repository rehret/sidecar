namespace Sidecar.Core.Notes;

/// <summary>How a game's notes are linked: what can be linked to, and which notes link to what.</summary>
public sealed class NoteMap
{
    public static readonly NoteMap Empty = new(new NoteTargets([]), []);

    private readonly Dictionary<NoteTarget, List<NoteMention>> mentions = [];
    private readonly Dictionary<string, NoteContents> notes;

    public NoteMap(NoteTargets targets, IReadOnlyList<NoteContents> notes)
    {
        Targets = targets;
        this.notes = notes.ToDictionary(n => n.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var note in notes)
            foreach (var (target, link) in note.Links.Select(l => (targets.Resolve(l.Text)?.Target, l)).Where(l => l.Target is not null).DistinctBy(l => l.Target))
            {
                if (target!.Kind == NoteTargetKind.Note && Same(target.Where, note.Path)) continue;   // to a place in itself
                if (!mentions.TryGetValue(target, out var found)) mentions[target] = found = [];
                found.Add(new NoteMention(note.Path, link.Line, note.LineAt(link.Line)));
            }
    }

    public NoteTargets Targets { get; }

    public NoteContents? Note(string path) => notes.GetValueOrDefault(path);

    /// <summary>The notes that link to any of these, each once.</summary>
    public IReadOnlyList<NoteMention> Mentions(params IEnumerable<NoteTarget> of) => of.SelectMany(t => mentions.GetValueOrDefault(t) ?? []).DistinctBy(m => m.Path, StringComparer.OrdinalIgnoreCase).ToList();

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
