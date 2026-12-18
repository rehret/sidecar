namespace Sidecar.Core.Lists;

/// <summary>What the lists and the progress add up to. Works on what was read; changes go through ListEditor.</summary>
public sealed class Tracker
{
    private readonly Dictionary<EntryId, EntryProgress> progress = [];
    private readonly HashSet<string> usedUp = [];

    public Tracker(IReadOnlyList<GameList> lists, Progress state)
    {
        Lists = lists;
        State = state;
        foreach (var p in state.Entries) progress[new EntryId(p.List, p.Title)] = p;
        // One name is one thing across the game; if entries disagree about its kind, it counts as used up.
        foreach (var need in AllNeeds().Where(n => n.UsedUp)) usedUp.Add(Names.Key(need.Name));
    }

    public IReadOnlyList<GameList> Lists { get; }
    public Progress State { get; }

    private IEnumerable<Need> AllNeeds() => Lists.SelectMany(l => l.Entries).SelectMany(e => e.Needs);

    /// <summary>The amounts together, stopping at the largest number there is.</summary>
    private static int Sum(IEnumerable<Need> needs) => (int)Math.Min(int.MaxValue, needs.Sum(n => (long)n.Count));

    public int Have(string name) => State.Have.GetValueOrDefault(Names.Key(name));

    /// <summary>True or false for a name some entry already needs, null for a new one.</summary>
    public bool? IsUsedUp(string name) =>
        usedUp.Contains(Names.Key(name)) ? true : AllNeeds().Any(n => Names.Same(n.Name, name)) ? false : null;

    public EntryProgress? ProgressOf(GameList list, ListEntry entry) => progress.GetValueOrDefault(new EntryId(list.File, entry.Title));

    /// <summary>The entry's place in its list's stages; -1 when its stage isn't one of them anymore. The first when nothing is recorded.</summary>
    public int StageOf(GameList list, ListEntry entry)
    {
        if (ProgressOf(list, entry) is not { } p) return 0;
        if (p.Stage is null) return p.Done ? list.Stages.Count - 1 : 0;
        return list.Stages.ToList().FindIndex(s => Names.Same(s, p.Stage));
    }

    /// <summary>In the last stage, or ticked in a list without stages.</summary>
    public bool IsFinished(GameList list, ListEntry entry) =>
        ProgressOf(list, entry) is { } p && (list.Stages.Count == 0 ? p.Done : StageOf(list, entry) == list.Stages.Count - 1);

    public IEnumerable<(GameList List, ListEntry Entry)> Unfinished() =>
        Lists.SelectMany(l => l.Entries.Where(e => !IsFinished(l, e)).Select(e => (l, e)));

    /// <summary>What one entry needs, with a name written twice counted together.</summary>
    public IReadOnlyList<(string Name, int Count)> OwnNeeds(ListEntry entry) =>
        entry.Needs.GroupBy(n => Names.Key(n.Name)).Select(g => (g.First().Name, usedUp.Contains(g.Key) ? Sum(g) : g.Max(n => n.Count))).ToList();

    /// <summary>Has needs, and the player holds enough for all of them.</summary>
    public bool IsReady(ListEntry entry) => entry.Needs.Count > 0 && OwnNeeds(entry).All(n => Have(n.Name) >= n.Count);

    /// <summary>How far along an entry's needs are, from 0 to 1: the average over them, so 7 of 8 counts as 7/8. None without needs.</summary>
    public double? Share(ListEntry entry) =>
        OwnNeeds(entry) is { Count: > 0 } needs ? needs.Average(n => Math.Min(1.0, (double)Have(n.Name) / n.Count)) : null;

    /// <summary>The needs of every unfinished entry, or of one. Used-up amounts add up; for kept ones the highest counts.</summary>
    public IReadOnlyList<OpenNeed> Needs(EntryId? only = null)
    {
        var needed = Unfinished().Where(u => only is null || new EntryId(u.List.File, u.Entry.Title) == only)
            .SelectMany(u => u.Entry.Needs.Select(n => (Need: n, u.Entry)));
        return needed.GroupBy(n => Names.Key(n.Need.Name)).Select(g =>
        {
            var spent = usedUp.Contains(g.Key);
            var total = spent ? Sum(g.Select(n => n.Need)) : g.Max(n => n.Need.Count);
            return new OpenNeed(g.First().Need.Name, State.Have.GetValueOrDefault(g.Key), total,
                total > 1 || g.Any(n => n.Need.Amount is not null), spent,
                g.SelectMany(n => n.Need.Links).DistinctBy(l => l.Url).ToList(),
                g.Select(n => n.Entry.Title).Distinct().ToList());
        }).ToList();
    }

    /// <summary>Names that some entries keep and others use up. They count as used up until that's settled.</summary>
    public IReadOnlyList<string> Disagreements() =>
        AllNeeds().Where(n => !n.UsedUp && usedUp.Contains(Names.Key(n.Name))).Select(n => n.Name).DistinctBy(Names.Key).ToList();

    /// <summary>Things had that nothing in this playthrough needs, perhaps renamed outside Sidecar.</summary>
    public IReadOnlyList<string> UnneededHave()
    {
        if (Lists.Any(l => !l.Readable)) return [];   // they may be needed there
        var needed = AllNeeds().Select(n => Names.Key(n.Name)).ToHashSet();
        return State.Held.Where(n => !needed.Contains(Names.Key(n))).ToList();
    }

    /// <summary>Progress for lists that aren't there anymore.</summary>
    public IReadOnlyList<EntryProgress> Orphans() =>
        State.Entries.Where(p => !Lists.Any(l => string.Equals(l.File, p.List, StringComparison.OrdinalIgnoreCase))).ToList();

    /// <summary>Progress recorded for a list's entries that aren't in it anymore, perhaps renamed outside Sidecar.</summary>
    public IReadOnlyList<EntryProgress> Leftovers(GameList list) => !list.Readable ? [] :
        State.Entries.Where(p => string.Equals(p.List, list.File, StringComparison.OrdinalIgnoreCase)
            && !list.Entries.Any(e => Names.Same(e.Title, p.Title))).ToList();
}
